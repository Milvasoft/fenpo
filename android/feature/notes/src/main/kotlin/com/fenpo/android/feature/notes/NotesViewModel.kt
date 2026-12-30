package com.fenpo.android.feature.notes

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.notes.NotesSync
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Note
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import java.time.Instant
import javax.inject.Inject
import kotlin.time.Duration.Companion.seconds

/** A note in the list. */
data class NoteItem(
    val id: String,
    val text: String,
    val edited: Instant,
    val writtenOn: String,
)

/**
 * What the notes screen shows.
 *
 * @property items `null` until they are read.
 * @property deleted The note that was just deleted and can come back.
 * @property pcTooOld A PC is connected whose Fenpo has no notes.
 */
data class NotesUiState(
    val items: List<NoteItem>? = null,
    val deleted: NoteItem? = null,
    val pcTooOld: Boolean = false,
)

@HiltViewModel
class NotesViewModel
    @Inject
    constructor(
        private val notes: NotesSync,
        messenger: PcMessenger,
        connectionStatus: ConnectionStatus,
    ) : ViewModel() {
        private val deleted = MutableStateFlow<NoteItem?>(null)

        val state: StateFlow<NotesUiState> =
            combine(
                notes.items,
                deleted,
                messenger.capabilities,
                connectionStatus.snapshot,
            ) { items, gone, offered, connection ->
                NotesUiState(
                    items = items.map { it.toItem() },
                    deleted = gone,
                    pcTooOld = connection.connected && offered.isNotEmpty() && Capability.CAPABILITY_NOTES !in offered,
                )
            }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), NotesUiState())

        fun write(
            id: String?,
            text: String,
        ) {
            viewModelScope.launch { notes.write(id, text) }
        }

        fun delete(note: NoteItem) {
            viewModelScope.launch {
                notes.delete(note.id)
                deleted.value = note
                delay(UNDO)
                deleted.compareAndSet(note, null)
            }
        }

        fun undo() {
            val note = deleted.value ?: return
            deleted.value = null
            write(note.id, note.text)
        }

        private fun Note.toItem() = NoteItem(id, text, edited_at ?: Instant.EPOCH, written_on)

        private companion object {
            val UNDO = 8.seconds
        }
    }
