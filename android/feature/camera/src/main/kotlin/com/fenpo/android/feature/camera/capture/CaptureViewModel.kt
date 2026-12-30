package com.fenpo.android.feature.camera.capture

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Matrix
import android.media.ExifInterface
import android.net.Uri
import android.util.Log
import androidx.compose.ui.geometry.Offset
import androidx.lifecycle.SavedStateHandle
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.capture.CaptureRequests
import com.fenpo.android.core.connection.capture.PendingCapture
import com.fenpo.android.feature.camera.R
import com.fenpo.protocol.v1.CaptureKind
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineDispatcher
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.receiveAsFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.File
import java.io.IOException
import java.util.UUID
import javax.inject.Inject
import kotlin.coroutines.coroutineContext
import kotlin.math.max

/** One picture of a sheet with its corners. */
data class ScannedPage(
    val file: String,
    val quad: Quad,
)

/** What the capture screen shows. */
data class CaptureUiState(
    val pages: List<ScannedPage> = emptyList(),
    val selected: Int = 0,
    val picture: Bitmap? = null,
    val whiten: Boolean = true,
    val working: Boolean = false,
) {
    val page: ScannedPage? get() = pages.getOrNull(selected)
}

/** Why the capture screen closes. */
enum class CaptureEnd { SENT, REFUSED, NOT_WANTED, FAILED }

/**
 * Takes one photo, or the pages of a document, for the PC. Everything needed to go on is in
 * [saved]: Android often ends an app while the camera app is in front of it.
 */
@HiltViewModel
class CaptureViewModel
    @Inject
    constructor(
        private val requests: CaptureRequests,
        private val saved: SavedStateHandle,
    ) : ViewModel() {
        internal var background: CoroutineDispatcher = Dispatchers.Default

        /** The address of a file for the camera app; replaced in tests, like the one in [CaptureRequests]. */
        internal var addressOf: (File) -> Uri = requests::uriOf

        /** The request this screen is for; `null` when it was opened without one. */
        val capture: PendingCapture? =
            saved.get<String>(EXTRA_ID)?.takeIf { it.isNotEmpty() }?.let {
                PendingCapture(it, CaptureKind.fromValue(saved[EXTRA_KIND] ?: 0) ?: CaptureKind.CAPTURE_KIND_PHOTO)
            }
        val isDocument = capture?.kind == CaptureKind.CAPTURE_KIND_DOCUMENT

        private val _ui =
            MutableStateFlow(
                CaptureUiState(
                    pages = saved.get<ArrayList<String>>(PAGES).orEmpty().mapNotNull(::read),
                    selected = saved[SELECTED] ?: 0,
                    whiten = saved[WHITEN] ?: true,
                ),
            )
        val ui: StateFlow<CaptureUiState> = _ui.asStateFlow()

        private val _end = MutableStateFlow<CaptureEnd?>(null)

        /** Set once, when there is nothing left to do here. */
        val end: StateFlow<CaptureEnd?> = _end.asStateFlow()

        /** The camera app has this file open; it survives the end of the process like the pages. */
        private var target: String?
            get() = saved[TARGET]
            set(value) = saved.set(TARGET, value)

        private var replaces: Int
            get() = saved[REPLACES] ?: NEW_PAGE
            set(value) = saved.set(REPLACES, value)

        /** Whether the next picture takes the place of the page that shows. */
        var replacing: Boolean
            get() = saved[REPLACING] ?: false
            set(value) = saved.set(REPLACING, value)

        /** Android asks the user for the camera; a second question at the same time would count as "no". */
        var askingPermission: Boolean
            get() = saved[ASKING] ?: false
            set(value) = saved.set(ASKING, value)

        /** The camera app is in front, or was when Android ended Fenpo; or it opens after the question. */
        val isTaking: Boolean get() = target != null || askingPermission

        /** There is something to go on with, so the camera need not open by itself. */
        val isBusy: Boolean get() = isTaking || _ui.value.working || _ui.value.pages.isNotEmpty()

        private val _messages = Channel<Int>(Channel.BUFFERED)

        /** Texts to show for a moment. */
        val messages: Flow<Int> = _messages.receiveAsFlow()

        private var loading: Job? = null

        init {
            if (_ui.value.pages.isNotEmpty()) show(_ui.value.selected)
        }

        /** Says that the camera opens, and closes the screen when the PC does not want it any more. */
        suspend fun begin(): Boolean {
            val wanted = capture != null && requests.open(capture)
            if (!wanted) {
                close(CaptureEnd.NOT_WANTED)
                return false
            }
            viewModelScope.launch {
                requests.pending.first { it?.id != capture.id }
                close(CaptureEnd.NOT_WANTED)
            }
            return true
        }

        /** Where the camera app puts the next picture. */
        fun nextPicture(): Uri {
            val capture = checkNotNull(capture)
            val name =
                if (isDocument) "page-${UUID.randomUUID()}.jpg" else requests.nameFor(CaptureKind.CAPTURE_KIND_PHOTO)
            val file = requests.newFile(capture.id, name)
            file.createNewFile()
            target = name
            replaces = if (replacing) _ui.value.selected else NEW_PAGE
            return addressOf(file)
        }

        /** The camera app closed. */
        fun onPicture(taken: Boolean) {
            val capture = capture ?: return
            val name = target ?: return
            target = null
            val file = requests.newFile(capture.id, name)
            // Some camera apps say "taken" and leave the file empty.
            if (!taken || file.length() == 0L) {
                file.delete()
                if (_ui.value.pages.isEmpty()) refuse()
                return
            }
            if (isDocument) addPage(file) else send(file)
        }

        /** The user closed the screen, or the camera before the first picture. */
        fun refuse() = closing(CaptureEnd.REFUSED) { requests.refuse(it) }

        /** The camera cannot be used now. */
        fun onNoCamera() {
            target = null
            if (_ui.value.pages.isEmpty()) fail()
        }

        private fun fail() = closing(CaptureEnd.FAILED) { requests.fail(it) }

        fun select(index: Int) {
            if (index == _ui.value.selected || index !in _ui.value.pages.indices) return
            show(index)
        }

        fun moveCorner(
            index: Int,
            to: Offset,
        ) {
            _ui.update { state ->
                val page = state.page ?: return@update state
                state.copy(
                    pages =
                        state.pages.toMutableList().also {
                            it[state.selected] = page.copy(quad = page.quad.moved(index, to))
                        },
                )
            }
            save()
        }

        fun setWhiten(on: Boolean) {
            _ui.update { it.copy(whiten = on) }
            save()
        }

        /** Makes the PDF and sends it. */
        fun sendDocument() {
            val capture = capture ?: return
            if (_ui.value.working || _ui.value.pages.isEmpty()) return
            _ui.update { it.copy(working = true) }
            viewModelScope.launch {
                val state = _ui.value
                val file = requests.newFile(capture.id, requests.nameFor(CaptureKind.CAPTURE_KIND_DOCUMENT))
                try {
                    withContext(background) { write(state, file) }
                    send(file)
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    Log.w(TAG, "The document was not made: ${e.message}")
                    file.delete()
                    // The pages are still there: storage may have been full.
                    _ui.update { it.copy(working = false) }
                    _messages.trySend(R.string.capture_not_made)
                }
            }
        }

        private fun send(file: File) = closing(CaptureEnd.SENT) { requests.send(it, file) }

        private fun closing(
            end: CaptureEnd,
            tell: suspend (String) -> Unit,
        ) {
            // The request ends below, which is not the PC changing its mind.
            if (!close(end)) return
            viewModelScope.launch(NonCancellable) { capture?.let { tell(it.id) } }
        }

        private fun close(end: CaptureEnd): Boolean = _end.compareAndSet(null, end)

        private fun addPage(file: File) {
            val index = replaces
            viewModelScope.launch {
                _ui.update { it.copy(working = true) }
                val picture = withContext(background) { decode(file, SHOWN_SIDE) }
                if (picture == null) {
                    file.delete()
                    _ui.update { it.copy(working = false) }
                    _messages.trySend(R.string.capture_not_made)
                    if (_ui.value.pages.isEmpty()) fail()
                    return@launch
                }
                val quad = withContext(background) { Paper.find(picture) } ?: Quad.Whole
                val page = ScannedPage(file.name, quad)
                val old = _ui.value.pages.getOrNull(index)
                _ui.update { state ->
                    val pages = state.pages.toMutableList()
                    if (old == null) pages += page else pages[index] = page
                    val selected = if (old == null) pages.lastIndex else index
                    state.copy(pages = pages, selected = selected, picture = picture, working = false)
                }
                save()
                old?.let { requests.newFile(checkNotNull(capture).id, it.file).delete() }
            }
        }

        private fun show(index: Int) {
            _ui.update { it.copy(selected = index, picture = null) }
            save()
            loading?.cancel()
            loading =
                viewModelScope.launch {
                    val page = _ui.value.page ?: return@launch
                    val file = requests.newFile(checkNotNull(capture).id, page.file)
                    val picture = withContext(background) { decode(file, SHOWN_SIDE) }
                    _ui.update { if (it.page?.file == page.file) it.copy(picture = picture) else it }
                }
        }

        private suspend fun write(
            state: CaptureUiState,
            target: File,
        ) {
            PdfPages(target.outputStream().buffered()).use { pdf ->
                for (page in state.pages) {
                    coroutineContext.ensureActive()
                    val picture =
                        decode(requests.newFile(checkNotNull(capture).id, page.file), PAGE_SIDE)
                            ?: throw IOException("A page is gone")
                    val sheet = Paper.flatten(picture, page.quad)
                    picture.recycle()
                    if (state.whiten) Paper.whiten(sheet)
                    val jpeg = ByteArrayOutputStream()
                    sheet.compress(Bitmap.CompressFormat.JPEG, QUALITY, jpeg)
                    pdf.add(jpeg.toByteArray(), sheet.width, sheet.height)
                    sheet.recycle()
                }
            }
        }

        private fun save() {
            val state = _ui.value
            saved[PAGES] = ArrayList(state.pages.map(::write))
            saved[SELECTED] = state.selected
            saved[WHITEN] = state.whiten
        }

        companion object {
            internal const val EXTRA_ID = "id"
            internal const val EXTRA_KIND = "kind"
            private const val TAG = "FenpoCapture"
            private const val TARGET = "target"
            private const val REPLACES = "replaces"
            private const val REPLACING = "replacing"
            private const val ASKING = "asking"
            private const val PAGES = "pages"
            private const val SELECTED = "selected"
            private const val WHITEN = "whiten"
            private const val NEW_PAGE = -1
            private const val SHOWN_SIDE = 1600

            /** About 300 dots per inch on A4 when the sheet fills the picture. */
            private const val PAGE_SIDE = 3500
            private const val QUALITY = 80

            private fun write(page: ScannedPage) =
                (listOf(page.file) + page.quad.corners.flatMap { listOf(it.x, it.y) }).joinToString("|")

            private fun read(text: String): ScannedPage? {
                val parts = text.split("|")
                val numbers = parts.drop(1).mapNotNull { it.toFloatOrNull() }
                if (numbers.size != Quad.CORNERS * 2) return null
                return ScannedPage(parts[0], Quad(numbers.chunked(2) { Offset(it[0], it[1]) }))
            }

            /** The picture the right way up, at most about [side] pixels long; `null` when it cannot be read. */
            internal fun decode(
                file: File,
                side: Int,
            ): Bitmap? {
                val options = BitmapFactory.Options().apply { inJustDecodeBounds = true }
                BitmapFactory.decodeFile(file.path, options)
                val long = max(options.outWidth, options.outHeight)
                if (long <= 0) return null
                options.inJustDecodeBounds = false
                options.inSampleSize = 1
                while (long / (options.inSampleSize * 2) >= side) options.inSampleSize *= 2
                // Decoding shrinks by powers of two only; the density does the rest.
                val rest = long / options.inSampleSize
                if (rest > side) {
                    options.inScaled = true
                    options.inDensity = rest
                    options.inTargetDensity = side
                }
                val picture = BitmapFactory.decodeFile(file.path, options) ?: return null
                val matrix = Matrix()
                when (
                    runCatching { ExifInterface(file.path) }
                        .getOrNull()
                        ?.getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)
                ) {
                    ExifInterface.ORIENTATION_ROTATE_90 -> matrix.postRotate(90f)

                    ExifInterface.ORIENTATION_ROTATE_180 -> matrix.postRotate(180f)

                    ExifInterface.ORIENTATION_ROTATE_270 -> matrix.postRotate(270f)

                    // Front cameras store the picture as a mirror shows it.
                    ExifInterface.ORIENTATION_FLIP_HORIZONTAL -> matrix.postScale(-1f, 1f)

                    ExifInterface.ORIENTATION_FLIP_VERTICAL -> matrix.postScale(1f, -1f)

                    ExifInterface.ORIENTATION_TRANSPOSE -> matrix.apply { postRotate(90f) }.postScale(-1f, 1f)

                    ExifInterface.ORIENTATION_TRANSVERSE -> matrix.apply { postRotate(270f) }.postScale(-1f, 1f)

                    else -> return picture
                }
                return Bitmap.createBitmap(picture, 0, 0, picture.width, picture.height, matrix, true)
            }
        }
    }
