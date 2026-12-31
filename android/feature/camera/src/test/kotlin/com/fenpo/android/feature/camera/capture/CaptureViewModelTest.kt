package com.fenpo.android.feature.camera.capture

import android.app.Application
import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Color
import android.media.ExifInterface
import android.net.Uri
import androidx.compose.ui.geometry.Offset
import androidx.lifecycle.SavedStateHandle
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.capture.CaptureRequests
import com.fenpo.android.core.connection.capture.PendingCapture
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.transfer.TransferHistory
import com.fenpo.android.core.data.transfer.TransferRecord
import com.fenpo.android.feature.camera.R
import com.fenpo.protocol.v1.CaptureKind
import com.fenpo.protocol.v1.CaptureRequest
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.resetMain
import kotlinx.coroutines.test.setMain
import kotlinx.coroutines.withTimeout
import org.junit.After
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.GraphicsMode
import java.io.File
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.seconds

/**
 * From the PC's request to the finished file, with a camera app that is played by the test. No PC is
 * connected, so files wait in their folder.
 */
@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class CaptureViewModelTest {
    private val context = ApplicationProvider.getApplicationContext<Application>()
    private val messenger = PcMessenger()
    private val history =
        object : TransferHistory {
            override val records = MutableStateFlow<List<TransferRecord>>(emptyList())

            override suspend fun add(record: TransferRecord) = Unit
        }
    private val requests = CaptureRequests(context, messenger, TransferManager(context, messenger, history))
    private val folder get() = File(context.cacheDir, "capture").listFiles()!!.single()
    private val sheet =
        Quad(listOf(Offset(0.2f, 0.12f), Offset(0.83f, 0.17f), Offset(0.9f, 0.88f), Offset(0.12f, 0.84f)))
    private val photo = CaptureKind.CAPTURE_KIND_PHOTO
    private val document = CaptureKind.CAPTURE_KIND_DOCUMENT

    @Before
    fun main() = Dispatchers.setMain(UnconfinedTestDispatcher())

    @After
    fun noMain() = Dispatchers.resetMain()

    private suspend fun until(condition: () -> Boolean) = withTimeout(20.seconds) { while (!condition()) delay(10) }

    private suspend fun ask(
        kind: CaptureKind,
        id: String = "a",
    ) = requests.onRequest(CaptureRequest(kind = kind, transfer_id = id))

    private fun extras(kind: CaptureKind) =
        SavedStateHandle(mapOf(CaptureViewModel.EXTRA_ID to "a", CaptureViewModel.EXTRA_KIND to kind.value))

    /**
     * Also works through its pictures on the test's thread. The main dispatcher here goes on in whatever thread
     * the background work ended in, so the model would still be busy there when the test sees its new state.
     */
    private fun model(saved: SavedStateHandle) =
        CaptureViewModel(requests, saved).apply {
            addressOf = Uri::fromFile
            background = Dispatchers.Main
        }

    private suspend fun asked(kind: CaptureKind): CaptureViewModel {
        ask(kind)
        return model(extras(kind)).also { assertTrue(it.begin()) }
    }

    /** The camera app: puts [picture] where Fenpo wants it. */
    private fun CaptureViewModel.take(
        picture: Bitmap?,
        replacing: Boolean = false,
    ) {
        this.replacing = replacing
        val file = File(checkNotNull(nextPicture().path))
        picture?.let { file.outputStream().use { out -> it.compress(Bitmap.CompressFormat.JPEG, 90, out) } }
        onPicture(picture != null)
    }

    @Test
    fun aPhotoGoesAtOnce() =
        runBlocking {
            val model = asked(photo)
            model.take(Samples.table(sheet))
            assertEquals(CaptureEnd.SENT, model.end.value)
            assertNull(requests.pending.value)
            val name = folder.listFiles()!!.single().name
            assertTrue(name.matches(Regex("""Photo \d{4}-\d\d-\d\d \d\d\.\d\d\.\d\d\.jpg""")), name)
        }

    @Test
    fun closingTheCameraRefuses() =
        runBlocking {
            val model = asked(photo)
            model.take(null)
            assertEquals(CaptureEnd.REFUSED, model.end.value)
            assertNull(requests.pending.value)
            assertFalse(model(extras(photo)).begin(), "An old notification")
        }

    @Test
    fun aDocumentGetsItsPagesAndSurvivesARestart() =
        runBlocking {
            ask(document)
            val saved = extras(document)
            val first = model(saved)
            first.begin()
            first.take(Samples.table(sheet))
            until { first.ui.value.pages.size == 1 && !first.ui.value.working }
            val found =
                first.ui.value.page!!
                    .quad
            assertTrue((found.corners[2] - sheet.corners[2]).getDistance() < 0.03f, "$found")
            first.moveCorner(0, Offset(0.21f, 0.13f))
            first.setWhiten(false)

            // Android ends Fenpo while the camera app takes the second page.
            val second = File(first.nextPicture().path!!)
            val model = model(SavedStateHandle(saved.keys().associateWith { saved.get<Any>(it) }))
            assertTrue(model.isTaking && model.isBusy)
            assertEquals(
                Offset(0.21f, 0.13f),
                model.ui.value.page!!
                    .quad.corners[0],
            )
            assertFalse(model.ui.value.whiten)
            assertTrue(model.begin())
            second.outputStream().use { Samples.table(sheet).compress(Bitmap.CompressFormat.JPEG, 90, it) }
            model.onPicture(true)
            until { model.ui.value.pages.size == 2 && !model.ui.value.working }
            assertEquals(1, model.ui.value.selected)

            model.take(null)
            assertEquals(2, model.ui.value.pages.size, "One page less is no reason to stop")
            assertNull(model.end.value)

            val old =
                model.ui.value.pages[1]
                    .file
            model.take(Samples.table(sheet), replacing = true)
            until {
                model.ui.value.page
                    ?.file != old && !model.ui.value.working
            }
            assertEquals(2, model.ui.value.pages.size)
            // Windows deletes no file that is open.
            if (File.separatorChar == '/') assertFalse(File(folder, old).exists())

            model.setWhiten(true)
            model.sendDocument()
            until { model.end.value == CaptureEnd.SENT }
            val file = folder.listFiles()!!.single { it.name.endsWith(".pdf") }
            assertTrue(file.name.startsWith("Document ") && file.length() > 10_000, "$file")
            assertTrue("/Count 2" in file.readText(Charsets.ISO_8859_1))
        }

    @Test
    fun aPictureThatCannotBeReadCostsNoOtherPage() =
        runBlocking {
            fun CaptureViewModel.broken() {
                File(nextPicture().path!!).writeText("not a picture")
                onPicture(true)
            }
            val model = asked(document)
            assertFalse(model.isBusy)
            model.take(Samples.table(sheet))
            until { model.ui.value.pages.size == 1 && !model.ui.value.working }
            model.broken()
            assertEquals(R.string.capture_not_made, model.messages.first())
            until { !model.ui.value.working }
            assertEquals(1, model.ui.value.pages.size)
            model.onNoCamera()
            assertNull(model.end.value)

            File(
                folder,
                model.ui.value.pages[0]
                    .file,
            ).writeText("broken since")
            model.sendDocument()
            assertEquals(R.string.capture_not_made, model.messages.first())
            assertNull(model.end.value, "They can try again")
            assertFalse(model.ui.value.working)

            model.refuse()
            ask(document, "b")
            val other =
                model(SavedStateHandle(mapOf(CaptureViewModel.EXTRA_ID to "b", CaptureViewModel.EXTRA_KIND to 2)))
            other.begin()
            other.broken()
            until { other.end.value == CaptureEnd.FAILED }
        }

    @Test
    fun theQuestionForTheCameraIsAskedOnce() =
        runBlocking {
            ask(photo)
            val saved = extras(photo)
            val model = model(saved)
            assertFalse(model.isBusy)
            model.askingPermission = true
            assertTrue(model(saved).isBusy, "The phone was turned")
            model.askingPermission = false
            model.onNoCamera()
            assertEquals(CaptureEnd.FAILED, model.end.value)
        }

    @Test
    fun thePcGivesUpWhileTheCameraIsOpen() =
        runBlocking {
            val model = asked(document)
            requests.refuse("a")
            until { model.end.value == CaptureEnd.NOT_WANTED }
        }

    @Test
    fun turnedPicturesAreReadUpright() {
        val file = File(context.cacheDir, "turned.jpg")
        val wide = Bitmap.createBitmap(4000, 3000, Bitmap.Config.ARGB_8888)
        file.outputStream().use { wide.compress(Bitmap.CompressFormat.JPEG, 80, it) }
        ExifInterface(file.path).apply {
            setAttribute(ExifInterface.TAG_ORIENTATION, "${ExifInterface.ORIENTATION_ROTATE_90}")
            saveAttributes()
        }
        val corner = Bitmap.createBitmap(400, 300, Bitmap.Config.ARGB_8888)
        for (x in 0 until 100) for (y in 0 until 100) corner.setPixel(x, y, Color.RED)
        // Where the stored top left corner belongs: right or bottom.
        val places =
            mapOf(
                ExifInterface.ORIENTATION_FLIP_HORIZONTAL to (true to false),
                ExifInterface.ORIENTATION_ROTATE_180 to (true to true),
                ExifInterface.ORIENTATION_FLIP_VERTICAL to (false to true),
                ExifInterface.ORIENTATION_TRANSPOSE to (false to false),
                ExifInterface.ORIENTATION_ROTATE_90 to (true to false),
                ExifInterface.ORIENTATION_TRANSVERSE to (true to true),
                ExifInterface.ORIENTATION_ROTATE_270 to (false to true),
            )
        places.forEach { (orientation, place) ->
            val turned = File(context.cacheDir, "turned$orientation.jpg")
            turned.outputStream().use { corner.compress(Bitmap.CompressFormat.JPEG, 90, it) }
            ExifInterface(turned.path).apply {
                setAttribute(ExifInterface.TAG_ORIENTATION, "$orientation")
                saveAttributes()
            }
            val upright = assertNotNull(CaptureViewModel.decode(turned, 1600))
            assertEquals(orientation >= ExifInterface.ORIENTATION_TRANSPOSE, upright.height > upright.width)
            val pixel =
                upright.getPixel(
                    if (place.first) upright.width - 20 else 20,
                    if (place.second) upright.height - 20 else 20,
                )
            assertTrue(Color.red(pixel) > 200, "Orientation $orientation")
        }
        val picture = assertNotNull(CaptureViewModel.decode(file, 1600))
        assertTrue(picture.height in 1590..1610 && picture.width in 1190..1210, "${picture.width}×${picture.height}")
        assertNull(CaptureViewModel.decode(File(context.cacheDir, "none.jpg"), 1600))
    }

    private fun withNotifier(
        inFront: Boolean,
        block: suspend () -> Unit,
    ) = runBlocking {
        val notifier = CaptureNotifier(context, requests).also { it.inFront = { inFront } }
        val run = launch(Dispatchers.Default) { notifier.run() }
        block()
        run.cancel()
    }

    @Test
    fun asksWithANotificationThatGoesWithTheRequest() {
        val manager = shadowOf(context.getSystemService(NotificationManager::class.java))
        manager.setNotificationsEnabled(true)
        withNotifier(inFront = false) {
            ask(document)
            until { manager.size() == 1 }
            val shown = manager.allNotifications.single()
            assertEquals("Your PC asks for a document", shown.extras.getString("android.title"))
            assertEquals("a", shadowOf(shown.contentIntent).savedIntent.getStringExtra(CaptureViewModel.EXTRA_ID))
            requests.open(PendingCapture("a", document))
            until { manager.size() == 0 }
            assertEquals("a", shadowOf(shown.deleteIntent).savedIntent.getStringExtra(CaptureViewModel.EXTRA_ID))
        }
    }

    @Test
    fun aChannelThatIsOffFails() {
        val manager = context.getSystemService(NotificationManager::class.java)
        shadowOf(manager).setNotificationsEnabled(true)
        manager.createNotificationChannel(
            NotificationChannel(CaptureNotifier.CHANNEL_ID, "x", NotificationManager.IMPORTANCE_NONE),
        )
        withNotifier(inFront = false) {
            ask(photo)
            until { requests.pending.value == null }
            assertEquals(0, shadowOf(manager).size())
        }
    }

    @Test
    fun withoutNotificationsNobodyCanBeAsked() {
        shadowOf(context.getSystemService(NotificationManager::class.java)).setNotificationsEnabled(false)
        withNotifier(inFront = false) {
            ask(photo)
            until { requests.pending.value == null }
            assertFalse(requests.open(PendingCapture("a", photo)), "It failed")
        }
    }

    @Test
    fun theCameraOpensAtOnceWhileFenpoIsOnTheScreen() {
        withNotifier(inFront = true) {
            ask(photo)
            var started: Intent? = null
            until { shadowOf(context).nextStartedActivity?.also { started = it } != null }
            assertEquals(CaptureActivity::class.java.name, started?.component?.className)
        }
    }
}
