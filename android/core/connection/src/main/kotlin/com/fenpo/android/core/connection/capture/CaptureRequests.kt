package com.fenpo.android.core.connection.capture

import android.content.Context
import android.net.Uri
import android.util.Log
import androidx.core.content.FileProvider
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.PcSession
import com.fenpo.android.core.connection.R
import com.fenpo.android.core.connection.transfer.SendResult
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.CaptureKind
import com.fenpo.protocol.v1.CaptureRequest
import com.fenpo.protocol.v1.CaptureState
import com.fenpo.protocol.v1.CaptureStatus
import com.fenpo.protocol.v1.Envelope
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeoutOrNull
import java.io.File
import java.time.LocalDateTime
import java.time.format.DateTimeFormatter
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration
import kotlin.time.Duration.Companion.minutes

/**
 * Something the PC's user wants the phone to take.
 *
 * @property id The PC's transfer id; the file goes under it.
 * @property opened The user opened the camera for it.
 */
data class PendingCapture(
    val id: String,
    val kind: CaptureKind,
    val opened: Boolean = false,
)

/**
 * Photos and documents the PC asks for (capture.proto). Holds the one request that waits, tells the
 * PC where it is and sends the file; the notification and the camera are in `feature:camera`.
 *
 * The PC repeats a request after each `Hello`, so a request is known by its id: one that waits gets
 * its state again, one that ended its end, and neither asks the user a second time.
 */
@Singleton
class CaptureRequests
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val transferManager: TransferManager,
    ) : PcFeature {
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
        private val lock = Mutex()
        private val _pending = MutableStateFlow<PendingCapture?>(null)

        /** The request that waits for the user or whose camera is open. */
        val pending: StateFlow<PendingCapture?> = _pending.asStateFlow()

        /** How requests ended, newest last; `null` for a file that is on its way or was sent. */
        private val ended = LinkedHashMap<String, CaptureState?>()
        private var limit: Job? = null
        private var sending: Pair<String, Job>? = null

        /** The connections that were open when the PC last heard of a request. */
        private var told: Set<PcSession> = emptySet()

        /** How long a request waits for the user, and a file for Wi-Fi; shorter in tests. */
        internal var openWithin: Duration = 10.minutes
        internal var wifiWithin: Duration = 1.minutes

        /** The address of a file to send; replaced in tests, where the provider does not know Windows paths. */
        internal var addressOf: (File) -> Uri = ::uriOf

        override suspend fun run() =
            coroutineScope {
                launch(Dispatchers.IO) { clearOldFolders() }
                launch { repeatAfterHello() }
                messenger.incoming.collect { envelope ->
                    when (val body = envelope.body) {
                        is Envelope.Body.CaptureRequest -> onRequest(body.value)
                        is Envelope.Body.CaptureCancel -> onCancel(body.value.transfer_id)
                        else -> Unit
                    }
                }
            }

        override suspend fun leavePc() =
            lock.withLock {
                sending?.second?.cancel()
                sending = null
                _pending.value?.let { finish(it.id, CaptureState.CAPTURE_STATE_CANCELLED) }
                Unit
            }

        /** The PC may have given up while the phone was away; it says so when it hears of the request. */
        private suspend fun repeatAfterHello() {
            combine(messenger.sessions, messenger.capabilities) { sessions, offered ->
                sessions.values
                    .takeIf { Capability.CAPABILITY_CAPTURE in offered }
                    .orEmpty()
                    .toSet()
            }.distinctUntilChanged().collect { open ->
                lock.withLock { if (open.any { it !in told }) _pending.value?.let { report(it.id, it.state) } }
            }
        }

        /** The PC asks, for the first time or again. */
        suspend fun onRequest(request: CaptureRequest) =
            lock.withLock {
                val id = request.transfer_id
                val waiting = _pending.value
                when {
                    id.isEmpty() -> {
                        Unit
                    }

                    waiting?.id == id -> {
                        report(id, waiting.state)
                    }

                    id in ended -> {
                        ended[id]?.let { report(id, it) }
                    }

                    request.kind != CaptureKind.CAPTURE_KIND_PHOTO &&
                        request.kind != CaptureKind.CAPTURE_KIND_DOCUMENT -> {
                        finish(id, CaptureState.CAPTURE_STATE_FAILED)
                    }

                    else -> {
                        waiting?.let { finish(it.id, CaptureState.CAPTURE_STATE_CANCELLED) }
                        clearFolders(except = id)
                        Log.i(TAG, "The PC asks for a ${request.kind}")
                        val pending = PendingCapture(id, request.kind)
                        limitWaiting(id)
                        report(id, pending.state)
                        _pending.value = pending
                    }
                }
            }

        private suspend fun onCancel(id: String) =
            lock.withLock {
                Log.i(TAG, "The PC does not want it any more")
                sending?.takeIf { it.first == id }?.let {
                    it.second.cancel()
                    sending = null
                }
                finish(id, null)
            }

        private fun limitWaiting(id: String) {
            limit?.cancel()
            limit =
                scope.launch {
                    delay(openWithin)
                    lock.withLock {
                        if (_pending.value?.let { it.id == id && !it.opened } == true) finish(id, null)
                    }
                }
        }

        /**
         * The camera opens for [capture]. A screen that Android restored may know a request this
         * process does not: it is taken up again.
         *
         * @return `false` when it is not wanted any more.
         */
        suspend fun open(capture: PendingCapture): Boolean =
            lock.withLock {
                val current = _pending.value
                if (capture.id in ended || (current != null && current.id != capture.id)) return false
                if (current?.opened != true) {
                    _pending.value = capture.copy(opened = true)
                    limit?.cancel()
                    report(capture.id, CaptureState.CAPTURE_STATE_OPEN)
                }
                true
            }

        /** The user does not want to take [id]. */
        suspend fun refuse(id: String) = end(id, CaptureState.CAPTURE_STATE_CANCELLED)

        /** There is no camera, or a permission is missing. */
        suspend fun fail(id: String) = end(id, CaptureState.CAPTURE_STATE_FAILED)

        private suspend fun end(
            id: String,
            state: CaptureState,
        ) = lock.withLock { if (id !in ended) finish(id, state) }

        /** A new file for [id]; the PC saves it under its name. It is deleted when the request ends. */
        fun newFile(
            id: String,
            name: String,
        ): File = File(folderOf(id).apply { mkdirs() }, name)

        /** The name the PC gets, with the time it was taken. */
        fun nameFor(
            kind: CaptureKind,
            at: LocalDateTime = LocalDateTime.now(),
        ): String {
            val time = at.format(DateTimeFormatter.ofPattern("yyyy-MM-dd HH.mm.ss"))
            return if (kind == CaptureKind.CAPTURE_KIND_DOCUMENT) {
                context.getString(R.string.capture_document_name, time) + ".pdf"
            } else {
                context.getString(R.string.capture_photo_name, time) + ".jpg"
            }
        }

        /** The address of a [newFile] for the camera app. */
        fun uriOf(file: File): Uri = FileProvider.getUriForFile(context, "${context.packageName}.files", file)

        /** Sends [file], which was taken for [id], once Wi-Fi is there. Goes on when the camera screen closes. */
        suspend fun send(
            id: String,
            file: File,
        ) = lock.withLock {
            if (id in ended) return@withLock
            ended[id] = null
            _pending.value = null
            val job =
                scope.launch {
                    val sent = withTimeoutOrNull(wifiWithin) { offer(id, addressOf(file)) } ?: false
                    lock.withLock {
                        if (!sent) finish(id, CaptureState.CAPTURE_STATE_FAILED)
                        // The transfer keeps the file open: it needs its name no longer.
                        folderOf(id).deleteRecursively()
                    }
                }
            sending = id to job
        }

        private suspend fun offer(
            id: String,
            uri: Uri,
        ): Boolean {
            while (true) {
                messenger.sessions.first { LinkPath.WIFI in it }
                when (val result = transferManager.send(listOf(uri), transferId = id)) {
                    SendResult.STARTED -> {
                        return true
                    }

                    SendResult.NOT_CONNECTED, SendResult.NEEDS_WIFI -> {
                        delay(RETRY)
                    }

                    SendResult.NOTHING_TO_SEND, SendResult.UNSUPPORTED -> {
                        Log.w(TAG, "Not sent: $result")
                        return false
                    }
                }
            }
        }

        /** Within [lock]. [state] is what the PC is told, `null` when it knows. */
        private suspend fun finish(
            id: String,
            state: CaptureState?,
        ) {
            ended[id] = state
            while (ended.size > REMEMBERED) ended.remove(ended.keys.first())
            if (_pending.value?.id == id) {
                limit?.cancel()
                _pending.value = null
            }
            if (sending?.first != id) folderOf(id).deleteRecursively()
            if (state != null) report(id, state)
        }

        private suspend fun report(
            id: String,
            state: CaptureState,
        ) {
            val open =
                messenger.sessions.value.values
                    .toSet()
            val sent =
                messenger.send(
                    Envelope.Body.CaptureStatus(CaptureStatus(transfer_id = id, state = state)),
                    Capability.CAPABILITY_CAPTURE,
                )
            told = if (sent) open else emptySet()
        }

        private val folder get() = File(context.cacheDir, FOLDER)

        /** Not the id itself: it comes from the PC. */
        private fun folderOf(id: String) = File(folder, UUID.nameUUIDFromBytes(id.toByteArray()).toString())

        /** Pages of a scan nobody came back to. A screen that Android restores later may still need newer ones. */
        private fun clearOldFolders() {
            val limit = System.currentTimeMillis() - KEPT_FOR
            folder.listFiles()?.filter { it.lastModified() < limit }?.forEach { it.deleteRecursively() }
        }

        private fun clearFolders(except: String) {
            val kept =
                listOfNotNull(folderOf(except), sending?.takeIf { it.second.isActive }?.let { folderOf(it.first) })
            folder.listFiles()?.filterNot { it in kept }?.forEach { it.deleteRecursively() }
        }

        private val PendingCapture.state
            get() = if (opened) CaptureState.CAPTURE_STATE_OPEN else CaptureState.CAPTURE_STATE_WAITING_FOR_TAP

        private companion object {
            const val TAG = "FenpoCapture"
            const val FOLDER = "capture"
            const val REMEMBERED = 20
            const val RETRY = 500L
            const val KEPT_FOR = 24 * 60 * 60 * 1000L
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class CaptureModule {
    @Binds
    @IntoSet
    abstract fun feature(requests: CaptureRequests): PcFeature
}
