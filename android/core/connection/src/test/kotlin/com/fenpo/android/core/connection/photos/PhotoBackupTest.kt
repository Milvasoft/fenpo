package com.fenpo.android.core.connection.photos

import android.content.Context
import android.net.Uri
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.PcSession
import com.fenpo.android.core.connection.transfer.Ending
import com.fenpo.android.core.connection.transfer.OutgoingFile
import com.fenpo.android.core.data.photobackup.PhotoBackupProgress
import com.fenpo.android.core.data.photobackup.PhotoBackupRepository
import com.fenpo.android.core.data.photobackup.PhotoBackupSettings
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.time.Instant
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import kotlin.time.Duration
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.seconds

@RunWith(AndroidJUnit4::class)
class PhotoBackupTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val messenger = PcMessenger()
    private val library = Library()
    private val repository = Stored()
    private val state = PhotoBackupState()
    private val sent = CopyOnWriteArrayList<String>()
    private var answer: (String) -> Ending = { Ending.COMPLETED }

    private fun backup() =
        PhotoBackup(
            messenger,
            repository,
            library,
            { file ->
                sent += file.info.name
                answer(file.info.name)
            },
            state,
        ).apply {
            retryPause = 5.milliseconds
            settle = Duration.ZERO
        }

    private suspend fun connect(vararg capabilities: Capability) {
        val session = PcSession(LinkPath.WIFI, ConnectionStatus(), transport = { _, _ -> 1L }, onAddresses = {})
        val hello = Hello(capabilities = capabilities.toList())
        session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(hello)))
        messenger.onSession(LinkPath.WIFI, session)
    }

    private fun test(block: suspend (Job) -> Unit) =
        runBlocking {
            repository.settings.value = PhotoBackupSettings(enabled = true)
            val job = launch(Dispatchers.Default) { backup().run() }
            block(job)
            job.cancel()
        }

    private suspend fun status(expected: PhotoBackupStatus) =
        withTimeout(10.seconds) { state.status.first { it == expected } }

    private suspend fun until(condition: () -> Boolean) = withTimeout(10.seconds) { while (!condition()) delay(5) }

    @Test
    fun sendsEveryNewPhotoOnceAlsoAfterARestart() =
        test { first ->
            library.add(1, 2)
            status(PhotoBackupStatus.WaitingForPc)
            assertTrue(sent.isEmpty())
            connect(Capability.CAPABILITY_PHOTO_BACKUP)
            until { sent.size == 2 }
            status(PhotoBackupStatus.UpToDate)
            library.add(3)
            until { sent.size == 3 }
            status(PhotoBackupStatus.UpToDate)
            first.cancel()
            first.join()

            runBlocking {
                val second = launch(Dispatchers.Default) { backup().run() }
                status(PhotoBackupStatus.UpToDate)
                second.cancel()
            }
            assertEquals(listOf("1", "2", "3"), sent)
        }

    @Test
    fun anEditedPhotoDoesNotGoAgain() =
        test {
            library.add(1)
            connect(Capability.CAPABILITY_PHOTO_BACKUP)
            until { sent.size == 1 }
            library.touch(1)
            library.add(2)
            until { sent.size == 2 }
            assertEquals(listOf("1", "2"), sent)
        }

    @Test
    fun aPcWithoutBackupGetsNothing() =
        test {
            library.add(1)
            connect(Capability.CAPABILITY_FILE_TRANSFER)
            delay(100)
            assertEquals(PhotoBackupStatus.WaitingForPc, state.status.value)
            assertTrue(sent.isEmpty())
        }

    @Test
    fun aRefusalWaitsForTheNextConnection() =
        test {
            answer = { Ending.DECLINED }
            library.add(1)
            connect(Capability.CAPABILITY_PHOTO_BACKUP)
            status(PhotoBackupStatus.RefusedByPc)
            library.add(2)
            delay(50)
            assertEquals(listOf("1"), sent)
            answer = { Ending.ALREADY_THERE }
            connect(Capability.CAPABILITY_PHOTO_BACKUP)
            until { sent.size == 3 }
            status(PhotoBackupStatus.UpToDate)
            assertEquals(listOf("1", "1", "2"), sent)
        }

    @Test
    fun aPhotoThatAlwaysFailsDoesNotBlockTheOthers() =
        test {
            answer = { if (it == "1") Ending.FAILED else Ending.COMPLETED }
            library.add(1, 2)
            connect(Capability.CAPABILITY_PHOTO_BACKUP)
            until { "2" in sent }
            assertEquals(listOf("1", "1", "1", "2"), sent)
        }

    @Test
    fun theLibraryWasRebuilt() =
        test {
            library.add(1)
            connect(Capability.CAPABILITY_PHOTO_BACKUP)
            until { sent.size == 1 }
            status(PhotoBackupStatus.UpToDate)
            library.rebuild()
            library.add(7)
            until { "7" in sent }
            assertEquals("v2", repository.progress.value.version)
        }

    @Test
    fun looksOnlyAtNewPhotosUnlessVideosAreWantedToo() {
        val settings = PhotoBackupSettings(enabled = true, since = Instant.ofEpochSecond(1000))
        val (photos, args) = MediaStoreNewPhotos.selection(settings, PhotoBackupProgress(generation = 7))
        assertTrue("media_type IN (1)" in photos)
        assertEquals(listOf("7", "1000"), args.toList())
        val (both, _) = MediaStoreNewPhotos.selection(settings.copy(videos = true), PhotoBackupProgress())
        assertTrue("media_type IN (1, 3)" in both)
        assertFalse("Download" in both)
    }

    private inner class Library : NewPhotos {
        private val all = MutableStateFlow<List<NewPhoto>>(emptyList())
        private var generation = 0L
        private var version = "v1"
        override val changes = MutableSharedFlow<Unit>(extraBufferCapacity = 8)

        fun add(vararg ids: Long) {
            all.update { list -> list + ids.map { NewPhoto(it, ++generation, false, Instant.EPOCH) } }
            changes.tryEmit(Unit)
        }

        fun touch(id: Long) {
            all.update { list -> list.map { if (it.id == id) it.copy(generation = ++generation) else it } }
        }

        fun rebuild() {
            generation = 0
            version = "v2"
            all.value = emptyList()
        }

        override fun version() = version

        override fun after(
            settings: PhotoBackupSettings,
            progress: PhotoBackupProgress,
        ) = all.value.filter { it.generation > progress.generation }.sortedBy { it.generation }

        override fun open(photo: NewPhoto): OutgoingFile? {
            val file = File(context.cacheDir, photo.id.toString()).apply { writeText("photo") }
            return OutgoingFile.open(context, Uri.fromFile(file))
        }
    }

    internal class Stored : PhotoBackupRepository {
        override val settings = MutableStateFlow(PhotoBackupSettings())
        override val progress = MutableStateFlow(PhotoBackupProgress())

        override suspend fun setEnabled(enabled: Boolean) = settings.update { it.copy(enabled = enabled) }

        override suspend fun setVideos(enabled: Boolean) = settings.update { it.copy(videos = enabled) }

        override suspend fun saveProgress(progress: PhotoBackupProgress) {
            this.progress.value = progress
        }
    }
}
