package com.fenpo.android.core.connection.notes

import com.fenpo.protocol.v1.Note
import org.junit.Test
import java.time.Duration
import java.time.Instant
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class NoteBookTest {
    private var time = Instant.parse("2026-12-30T10:00:00.123456Z")
    private var ids = 0
    private val book = NoteBook(emptyList(), { time }, { "id${++ids}" })

    private fun note(
        text: String,
        edited: Instant,
        id: String = "id1",
        deleted: Boolean = false,
    ) = Note(id = id, text = text, created_at = edited, edited_at = edited, deleted = deleted, written_on = "PC")

    @Test
    fun writesChangesAndDeletes() {
        assertNull(book.write(null, "  \n", "Phone"))
        val first = assertNotNull(book.write(null, " milk ", "Phone"))
        assertEquals("milk", first.text)
        assertEquals(Instant.parse("2026-12-30T10:00:00.123Z"), first.edited_at)
        assertNull(book.write("id1", "milk", "Phone"), "Nothing changed")

        time += Duration.ofSeconds(5)
        book.write(null, "bread", "Phone")
        assertEquals(listOf("bread", "milk"), book.shown.map(Note::text))

        val gone = assertNotNull(book.write("id1", "", "Phone"))
        assertTrue(gone.deleted && gone.text.isEmpty())
        assertEquals(listOf("bread"), book.shown.map(Note::text))
        assertEquals(2, book.forPc().size)

        val back = assertNotNull(book.write("id1", "milk", "Phone"))
        assertFalse(back.deleted)
        assertEquals("Phone", back.written_on)
    }

    @Test
    fun aChangeHereComesAfterTheOneBeforeWhateverTheClockSays() {
        val ahead = time + Duration.ofDays(2)
        book.take(listOf(note("theirs", ahead)))
        assertEquals(ahead.plusMillis(1), book.write("id1", "ours", "Phone")?.edited_at)
    }

    @Test
    fun theLastChangeWins() {
        assertTrue(book.take(listOf(note("a", time))))
        assertFalse(book.take(listOf(note("b", time.minusMillis(1)))))
        assertTrue(book.take(listOf(note("c", time.plusMillis(1)))))
        assertEquals("c", book.shown.single().text)
        assertFalse(book.take(listOf(note("c", time.plusMillis(1)))), "The same again")
    }

    @Test
    fun atTheSameTimeBothSidesDecideTheSame() {
        book.take(listOf(note("é", time)))
        // By bytes, not by letters or UTF-16 units.
        assertFalse(book.take(listOf(note("z", time))))
        assertTrue(book.take(listOf(note("\uFF5E", time))))
        assertTrue(book.take(listOf(note("\uD83D\uDE00", time))), "4 bytes beat 3")
        assertTrue(book.take(listOf(note("", time, deleted = true))))
        assertFalse(book.take(listOf(note("\uD83D\uDE00", time))))
        assertTrue(book.shown.isEmpty())
    }

    @Test
    fun deletedNotesAreForgottenAfterAMonth() {
        book.write(null, "milk", "Phone")
        book.write("id1", "", "Phone")
        assertEquals(1, book.all().size)
        time += Duration.ofDays(31)
        assertTrue(book.all().isEmpty())
        assertFalse(book.take(listOf(note("", time, id = "never seen", deleted = true))))
    }

    @Test
    fun nonsenseFromThePcIsIgnored() {
        val bad =
            listOf(
                note("x", time, id = ""),
                note("x", time, id = "i".repeat(65)),
                note("x".repeat(4001), time),
                note("x", time).copy(edited_at = null),
                note("x", Instant.parse("+100000-01-01T00:00:00Z")),
                note("x", Instant.EPOCH.minusSeconds(1)),
            )
        assertFalse(book.take(bad))
        book.take(List(300) { note("x", time, id = "n$it") })
        assertEquals(200, book.shown.size)
    }

    @Test
    fun aLongTextIsCutBetweenCharacters() {
        val text = "a".repeat(3999) + "\uD83D\uDE00"
        assertEquals("a".repeat(3999), book.write(null, text, "Phone")?.text)
    }

    @Test
    fun moreThanTheMessageHoldsStaysInTheList() {
        repeat(250) {
            time += Duration.ofSeconds(1)
            book.write(null, "n$it", "Phone")
        }
        assertEquals(250, book.shown.size)
        assertEquals(200, book.forPc().size)
        assertEquals("n249", book.forPc().first().text)
    }

    @Test
    fun bigListsGoInSeveralMessages() {
        val notes = List(5) { note("x".repeat(100), time, id = "n$it") }
        val messages = NoteBook.messages(notes, most = 300)
        assertEquals(listOf(2, 2, 1), messages.map { it.size })
        assertEquals(notes, messages.flatten())
        assertTrue(NoteBook.messages(emptyList()).isEmpty())
        assertEquals(1, NoteBook.messages(notes.take(1), most = 1).size)
    }
}
