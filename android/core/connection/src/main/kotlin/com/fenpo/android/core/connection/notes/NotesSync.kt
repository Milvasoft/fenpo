package com.fenpo.android.core.connection.notes

import android.content.Context
import android.util.AtomicFile
import android.util.Log
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.data.device.LocalDeviceRepository
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Note
import com.fenpo.protocol.v1.Notes
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.onStart
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import java.io.File
import java.io.FileNotFoundException
import java.io.FileOutputStream
import java.io.IOException
import javax.inject.Inject
import javax.inject.Singleton

/**
 * Keeps the notes on this phone and exchanges them with the PC over Wi-Fi (note.proto): all of them when
 * it comes, then each change. They lie in the app's own storage, which no other app reads and which is not
 * backed up. Their text is never logged.
 */
@Singleton
class NotesSync
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val localDevice: LocalDeviceRepository,
    ) : PcFeature {
        private val lock = Mutex()
        private val file by lazy { AtomicFile(File(context.filesDir, "notes.pb")) }
        private var book: NoteBook? = null
        private val shown = MutableStateFlow<List<Note>?>(null)

        /** The notes, the last changed first; read from storage by the first who asks. */
        val items: Flow<List<Note>> = shown.onStart { if (shown.value == null) use { } }.filterNotNull()

        override suspend fun run() =
            coroutineScope {
                launch {
                    messenger.wifiSessions(Capability.CAPABILITY_NOTES).collect {
                        val notes = use { it.forPc() }
                        NoteBook.messages(notes).forEach { tell(it) }
                    }
                }
                messenger.incoming.collect { envelope ->
                    val notes = (envelope.body as? Envelope.Body.Notes)?.value ?: return@collect
                    val changed = change { it.take(notes.notes) }
                    Log.i(TAG, "The PC's notes: ${notes.notes.size}, ${if (changed) "taken" else "nothing new"}")
                }
            }

        /** Writes a note or changes the one with [id]; an empty text deletes it. */
        suspend fun write(
            id: String?,
            text: String,
        ) {
            val device = localDevice.localDevice().name
            var note: Note? = null
            change { book ->
                note = book.write(id, text, device)
                note != null
            }
            note?.let { tell(listOf(it)) }
        }

        /** Deletes a note on both sides; [write] with its id brings it back. */
        suspend fun delete(id: String) = write(id, "")

        /** A PC that is away gets everything once it comes. */
        private suspend fun tell(notes: List<Note>) {
            if (!messenger.wifiOpen) return
            messenger.send(Envelope.Body.Notes(Notes(notes = notes)), Capability.CAPABILITY_NOTES)
        }

        private suspend fun change(action: (NoteBook) -> Boolean): Boolean =
            use { book ->
                action(book).also { changed ->
                    if (changed) {
                        shown.value = book.shown
                        save(book.all())
                    }
                }
            }

        private suspend fun <T> use(action: (NoteBook) -> T): T =
            withContext(Dispatchers.IO) {
                lock.withLock {
                    val open =
                        book ?: NoteBook(read()).also {
                            book = it
                            shown.value = it.shown
                        }
                    action(open)
                }
            }

        private fun read(): List<Note> =
            try {
                Notes.ADAPTER.decode(file.readFully()).notes
            } catch (_: FileNotFoundException) {
                emptyList()
            } catch (e: IOException) {
                // Kept aside, so that the next note does not overwrite what may still be saved.
                Log.w(TAG, "The notes cannot be read: ${e.javaClass.simpleName}")
                file.baseFile.renameTo(File(context.filesDir, "notes-unreadable.pb"))
                emptyList()
            }

        private fun save(notes: List<Note>) {
            var stream: FileOutputStream? = null
            try {
                stream = file.startWrite()
                Notes.ADAPTER.encode(stream, Notes(notes = notes))
                file.finishWrite(stream)
            } catch (e: IOException) {
                Log.w(TAG, "The notes were not kept: ${e.message}")
                file.failWrite(stream)
            }
        }

        private companion object {
            const val TAG = "FenpoNotes"
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class NotesModule {
    @Binds
    @IntoSet
    abstract fun feature(notes: NotesSync): PcFeature
}
