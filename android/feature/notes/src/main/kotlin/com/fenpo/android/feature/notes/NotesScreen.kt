package com.fenpo.android.feature.notes

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.text.format.DateUtils
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.KeyboardCapitalization
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import kotlinx.serialization.Serializable
import java.time.Instant

/** Navigation key of the notes. */
@Serializable
data object NotesKey : NavKey

/** The longest note both devices keep. */
internal const val LONGEST_NOTE = 4000

/** Notes with their view model. */
@Composable
fun NotesRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: NotesViewModel = hiltViewModel(),
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    NotesScreen(
        state = state,
        onBack = onBack,
        onWrite = viewModel::write,
        onDelete = viewModel::delete,
        onUndo = viewModel::undo,
        onCopy = { copy(context, it.text) },
        time = { edited(context, it) },
        modifier = modifier,
    )
}

/** Android itself says that something was copied. */
private fun copy(
    context: Context,
    text: String,
) = context.getSystemService(ClipboardManager::class.java).setPrimaryClip(ClipData.newPlainText(null, text))

private fun edited(
    context: Context,
    at: Instant,
): String {
    val time = at.toEpochMilli()
    val flags = if (DateUtils.isToday(time)) DateUtils.FORMAT_SHOW_TIME else DateUtils.FORMAT_SHOW_DATE
    return DateUtils.formatDateTime(context, time, flags or DateUtils.FORMAT_ABBREV_MONTH)
}

/**
 * Notes to yourself, the same list as on the PC. The design does not draw it; it uses the app's sub-screen
 * bar, cards and fields. Tapping a note changes it.
 *
 * @param time Writes when a note was changed last.
 * @param editing A note whose dialog is open at first; used by screenshot tests.
 */
@Composable
fun NotesScreen(
    state: NotesUiState,
    onBack: () -> Unit,
    onWrite: (String?, String) -> Unit,
    onDelete: (NoteItem) -> Unit,
    onUndo: () -> Unit,
    onCopy: (NoteItem) -> Unit,
    time: (Instant) -> String,
    modifier: Modifier = Modifier,
    editing: NoteItem? = null,
) {
    var changing by remember { mutableStateOf(editing) }
    Column(modifier = modifier.fillMaxSize().imePadding()) {
        FenpoSubTopBar(title = stringResource(R.string.notes_title), onBack = onBack)
        LazyColumn(
            modifier = Modifier.weight(1f).padding(horizontal = 16.dp),
            verticalArrangement = Arrangement.spacedBy(12.dp),
        ) {
            item(key = "new") { NewNote { onWrite(null, it) } }
            if (state.pcTooOld) {
                item(key = "old") {
                    NoteBox(stringResource(R.string.notes_pc_too_old), FenpoIcons.Info, emphasized = false)
                }
            }
            if (state.items?.isEmpty() == true) {
                item(key = "empty") {
                    NoteBox(stringResource(R.string.notes_empty), FenpoIcons.Note, emphasized = false)
                }
            }
            items(state.items.orEmpty(), key = NoteItem::id) { note ->
                NoteCard(
                    note = note,
                    time = time(note.edited),
                    onClick = { changing = note },
                    onCopy = { onCopy(note) },
                    onDelete = { onDelete(note) },
                    modifier = Modifier.animateItem(),
                )
            }
            item(key = "end") { Column(Modifier.padding(bottom = 16.dp)) { } }
        }
        AnimatedVisibility(visible = state.deleted != null) {
            FenpoCard(modifier = Modifier.padding(16.dp)) {
                Row(
                    modifier = Modifier.fillMaxWidth().padding(start = 16.dp, end = 8.dp, top = 4.dp, bottom = 4.dp),
                    verticalAlignment = Alignment.CenterVertically,
                ) {
                    Text(
                        text = stringResource(R.string.notes_deleted),
                        style = MaterialTheme.typography.bodyMedium,
                        modifier = Modifier.weight(1f),
                    )
                    TextButton(onClick = onUndo) { Text(stringResource(R.string.notes_undo)) }
                }
            }
        }
    }
    changing?.let { note ->
        NoteDialog(
            title = stringResource(R.string.notes_edit_title),
            text = note.text,
            onDismiss = { changing = null },
            onSave = {
                changing = null
                onWrite(note.id, it)
            },
        )
    }
}

@Composable
private fun NewNote(onSave: (String) -> Unit) {
    var text by rememberSaveable { mutableStateOf("") }
    FenpoCard {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Text(
                text = stringResource(R.string.notes_lead),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            NoteField(text, { text = it })
            Button(
                onClick = {
                    onSave(text)
                    text = ""
                },
                enabled = text.isNotBlank(),
                modifier = Modifier.align(Alignment.End),
            ) { Text(stringResource(R.string.notes_save)) }
        }
    }
}

@Composable
private fun NoteField(
    text: String,
    onChange: (String) -> Unit,
    modifier: Modifier = Modifier,
) {
    OutlinedTextField(
        value = text,
        onValueChange = { onChange(it.take(LONGEST_NOTE)) },
        placeholder = { Text(stringResource(R.string.notes_box)) },
        keyboardOptions = KeyboardOptions(capitalization = KeyboardCapitalization.Sentences),
        modifier = modifier.fillMaxWidth().heightIn(max = 280.dp),
    )
}

@Composable
private fun NoteCard(
    note: NoteItem,
    time: String,
    onClick: () -> Unit,
    onCopy: () -> Unit,
    onDelete: () -> Unit,
    modifier: Modifier = Modifier,
) {
    FenpoCard(modifier = modifier) {
        Column(modifier = Modifier.clickable(onClick = onClick).padding(start = 16.dp, end = 4.dp, top = 16.dp)) {
            Text(
                text = note.text,
                style = MaterialTheme.typography.bodyLarge,
                maxLines = 12,
                overflow = TextOverflow.Ellipsis,
                modifier = Modifier.padding(end = 12.dp),
            )
            Row(verticalAlignment = Alignment.CenterVertically) {
                Text(
                    text = listOf(time, note.writtenOn).filter { it.isNotBlank() }.joinToString(" · "),
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                    modifier = Modifier.weight(1f),
                )
                IconButton(onClick = onCopy) {
                    Icon(painterResource(FenpoIcons.Clipboard), stringResource(R.string.notes_copy))
                }
                IconButton(onClick = onDelete) {
                    Icon(painterResource(FenpoIcons.Trash), stringResource(R.string.notes_delete))
                }
            }
        }
    }
}

/** Writes [text] anew, for a note in the list or one another app shares. */
@Composable
internal fun NoteDialog(
    title: String,
    text: String,
    onDismiss: () -> Unit,
    onSave: (String) -> Unit,
) {
    var value by rememberSaveable { mutableStateOf(text) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = { NoteField(value, { value = it }) },
        confirmButton = {
            TextButton(onClick = { onSave(value) }, enabled = value.isNotBlank()) {
                Text(stringResource(R.string.notes_save))
            }
        },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.notes_cancel)) } },
    )
}
