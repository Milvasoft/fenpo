package com.fenpo.android.feature.notes

import android.content.Intent
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.res.stringResource
import androidx.lifecycle.lifecycleScope
import com.fenpo.android.core.connection.notes.NotesSync
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.data.settings.ThemeMode
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import javax.inject.Inject

/**
 * "Save as a note" in the share sheet: shows the text to look over and change, and keeps it only when the
 * user says so, because any app can start this.
 */
@AndroidEntryPoint
class SaveNoteActivity : ComponentActivity() {
    @Inject lateinit var notes: NotesSync

    @Inject lateinit var settingsRepository: SettingsRepository

    private var saved = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val text =
            intent
                .takeIf { it.action == Intent.ACTION_SEND }
                ?.getCharSequenceExtra(Intent.EXTRA_TEXT)
                ?.toString()
                ?.trim()
                ?.take(LONGEST_NOTE)
        if (text.isNullOrEmpty()) {
            finishWith(R.string.notes_nothing)
            return
        }
        setContent {
            val mode by remember { settingsRepository.settings.map { it.themeMode } }.collectAsState(ThemeMode.SYSTEM)
            val dark =
                when (mode) {
                    ThemeMode.LIGHT -> false
                    ThemeMode.DARK -> true
                    ThemeMode.SYSTEM -> isSystemInDarkTheme()
                }
            FenpoTheme(darkTheme = dark) {
                NoteDialog(
                    title = stringResource(R.string.notes_share),
                    text = text,
                    onDismiss = ::finish,
                    onSave = ::save,
                )
            }
        }
    }

    private fun save(text: String) {
        if (saved) return
        saved = true
        lifecycleScope.launch {
            notes.write(null, text)
            finishWith(R.string.notes_saved)
        }
    }

    private fun finishWith(message: Int) {
        Toast.makeText(applicationContext, message, Toast.LENGTH_SHORT).show()
        finish()
    }
}
