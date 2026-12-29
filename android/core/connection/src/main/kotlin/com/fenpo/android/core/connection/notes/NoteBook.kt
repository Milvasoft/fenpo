package com.fenpo.android.core.connection.notes

import com.fenpo.protocol.v1.Note
import okio.ByteString.Companion.encodeUtf8
import java.time.Duration
import java.time.Instant
import java.time.temporal.ChronoUnit
import java.util.UUID

/**
 * The user's notes to themselves, the same on the phone and the PC (note.proto). The last change of a
 * note wins, on both sides by the same rule, so both end with the same list. Not safe for several threads.
 *
 * @param notes What was kept.
 * @param now The clock.
 * @param newId A new note's id.
 */
internal class NoteBook(
    notes: List<Note>,
    private val now: () -> Instant = Instant::now,
    private val newId: () -> String = { UUID.randomUUID().toString() },
) {
    private val notes = notes.associateByTo(LinkedHashMap(), Note::id)

    /** What the user sees, the last changed first. */
    val shown: List<Note> get() = lastFirst().filterNot(Note::deleted)

    /** Everything to keep, deleted notes too for as long as another device may still have them. */
    fun all(): List<Note> {
        val oldest = now() - DELETED_FOR
        notes.values.removeAll { it.deleted && it.edited().isBefore(oldest) }
        return lastFirst()
    }

    /** What a PC that just came should have. */
    fun forPc(): List<Note> = all().take(MOST_SENT)

    /**
     * Writes a note, or changes the one with [id]. An empty text deletes it.
     *
     * @return what to tell the PC, or `null` when nothing changed.
     */
    fun write(
        id: String?,
        text: String,
        device: String,
    ): Note? {
        val before = id?.let(notes::get)
        val clean = text.trim().cut(LONGEST_TEXT)
        if (if (before == null) clean.isEmpty() else before.text == clean && !before.deleted) return null
        val time = after(before)
        val note =
            before?.copy(text = clean, edited_at = time, deleted = clean.isEmpty())
                ?: Note(
                    id = newId(),
                    text = clean,
                    created_at = time,
                    edited_at = time,
                    written_on = device.cut(LONGEST_NAME),
                )
        notes[note.id] = note
        return note
    }

    /**
     * Takes the PC's notes.
     *
     * @return `true` when something changed here.
     */
    fun take(theirs: List<Note>): Boolean {
        var changed = false
        for (note in theirs.take(MOST_SENT)) {
            val edited = note.edited_at
            if (note.id.isEmpty() || note.id.length > LONGEST_ID || note.text.length > LONGEST_TEXT) continue
            if (edited == null || edited.isBefore(Instant.EPOCH) || edited.isAfter(LATEST)) continue
            val ours = notes[note.id]
            // One that was deleted long ago and is not known here has nothing left to delete.
            if (ours == null && (note.deleted || notes.size >= MOST_KEPT)) continue
            if (ours != null && !wins(note, ours)) continue
            notes[note.id] =
                note.copy(
                    text = if (note.deleted) "" else note.text,
                    created_at = note.created_at ?: edited,
                    written_on = note.written_on.filterNot(Char::isISOControl).cut(LONGEST_NAME),
                )
            changed = true
        }
        return changed
    }

    private fun wins(
        theirs: Note,
        ours: Note,
    ): Boolean =
        when {
            theirs.edited() != ours.edited() -> theirs.edited().isAfter(ours.edited())
            theirs.deleted != ours.deleted -> theirs.deleted
            else -> theirs.text.encodeUtf8() > ours.text.encodeUtf8()
        }

    /** Whole milliseconds as on the PC; a change always comes after the one before, whatever the clocks say. */
    private fun after(before: Note?): Instant {
        val time = now().truncatedTo(ChronoUnit.MILLIS)
        val last = before?.edited() ?: return time
        return if (last.isBefore(time)) time else last.plusMillis(1)
    }

    private fun lastFirst() = notes.values.sortedByDescending { it.edited() }

    private fun Note.edited(): Instant = edited_at ?: Instant.EPOCH

    companion object {
        const val LONGEST_TEXT = 4000
        const val MOST_SENT = 200
        private const val LONGEST_ID = 64
        private const val LONGEST_NAME = 60
        private const val MOST_KEPT = 5000
        private val DELETED_FOR = Duration.ofDays(30)
        private val LATEST = Instant.parse("9999-01-01T00:00:00Z")

        /** At most [length] characters, never half of a pair. */
        private fun String.cut(length: Int): String =
            when {
                this.length <= length -> this
                this[length - 1].isHighSurrogate() -> take(length - 1)
                else -> take(length)
            }

        /** Splits [notes] so that no message comes near the 1 MiB one may have. */
        fun messages(
            notes: List<Note>,
            most: Int = MOST_BYTES,
        ): List<List<Note>> {
            val messages = mutableListOf<MutableList<Note>>()
            var size = 0
            for (note in notes) {
                val more = Note.ADAPTER.encodedSize(note)
                if (messages.isEmpty() || size + more > most) {
                    messages += mutableListOf<Note>()
                    size = 0
                }
                messages.last() += note
                size += more
            }
            return messages
        }

        private const val MOST_BYTES = 512 * 1024
    }
}
