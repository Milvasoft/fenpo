package com.fenpo.android.feature.notes

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.testing.captureScreenVariants
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.GraphicsMode
import java.time.Instant

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class NotesScreenshotTest {
    private val notes =
        listOf(
            NoteItem("1", "Süt, ekmek, kedi maması", Instant.EPOCH, "BUGRA-PC"),
            NoteItem("2", "https://fenpo.example/plan\nCuma 14.00 toplantı, projeksiyonu al", Instant.EPOCH, "Pixel 8"),
        )

    private fun capture(
        name: String,
        state: NotesUiState,
        editing: NoteItem? = null,
    ) = captureScreenVariants(name) {
        NotesScreen(
            state = state,
            onBack = {},
            onWrite = { _, _ -> },
            onDelete = {},
            onUndo = {},
            onCopy = {},
            time = { "14:05" },
            editing = editing,
        )
    }

    @Test
    fun notes() = capture("notes", NotesUiState(items = notes, deleted = notes[0]))

    @Test
    fun noNotes() = capture("notes_empty", NotesUiState(items = emptyList(), pcTooOld = true))

    @Test
    fun changing() = capture("notes_change", NotesUiState(items = notes), editing = notes[1])
}
