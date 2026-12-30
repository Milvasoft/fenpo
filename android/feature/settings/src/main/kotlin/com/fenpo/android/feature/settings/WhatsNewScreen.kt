package com.fenpo.android.feature.settings

import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.data.entitlements.InstallRecord
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import javax.inject.Inject

/** Navigation key of "What's new". */
@Serializable
data object WhatsNewKey : NavKey

@HiltViewModel
class WhatsNewViewModel
    @Inject
    constructor(
        private val installRecord: InstallRecord,
    ) : ViewModel() {
        fun markRead() {
            viewModelScope.launch { installRecord.markNewsRead() }
        }
    }

/** "What's new" with its view model; opening it takes the card off the home screen. */
@Composable
fun WhatsNewRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: WhatsNewViewModel = hiltViewModel(),
) {
    LaunchedEffect(viewModel) { viewModel.markRead() }
    WhatsNewScreen(onBack = onBack, modifier = modifier)
}

private val NEWS =
    listOf(
        Triple(FenpoIcons.Arrows, R.string.news_session, R.string.news_session_text),
        Triple(FenpoIcons.Globe, R.string.news_page, R.string.news_page_text),
        Triple(FenpoIcons.Photo, R.string.news_throw, R.string.news_throw_text),
        Triple(FenpoIcons.Camera, R.string.news_uhd, R.string.news_uhd_text),
        Triple(FenpoIcons.Game, R.string.news_pad, R.string.news_pad_text),
        Triple(FenpoIcons.Microphone, R.string.news_mic, R.string.news_mic_text),
        Triple(FenpoIcons.Screens, R.string.news_extra, R.string.news_extra_text),
        Triple(FenpoIcons.Pc, R.string.news_screen, R.string.news_screen_text),
        Triple(FenpoIcons.Speaker, R.string.news_sound, R.string.news_sound_text),
        Triple(FenpoIcons.Cursor, R.string.news_mouse, R.string.news_mouse_text),
        Triple(FenpoIcons.Note, R.string.news_notes, R.string.news_notes_text),
        Triple(FenpoIcons.Wifi, R.string.news_ways, R.string.news_ways_text),
        Triple(FenpoIcons.Plus, R.string.news_pcs, R.string.news_pcs_text),
        Triple(FenpoIcons.Photo, R.string.news_backup, R.string.news_backup_text),
        Triple(FenpoIcons.Folder, R.string.news_folders, R.string.news_folders_text),
        Triple(FenpoIcons.House, R.string.news_widget, R.string.news_widget_text),
        Triple(FenpoIcons.Palette, R.string.news_commands, R.string.news_commands_text),
        Triple(FenpoIcons.Pause, R.string.news_pause, R.string.news_pause_text),
        Triple(FenpoIcons.Gauge, R.string.news_load, R.string.news_load_text),
        Triple(FenpoIcons.Sun, R.string.news_levels, R.string.news_levels_text),
        Triple(FenpoIcons.Bell, R.string.news_rules, R.string.news_rules_text),
        Triple(FenpoIcons.Clipboard, R.string.news_clipboard, R.string.news_clipboard_text),
        Triple(FenpoIcons.Keyboard, R.string.news_air, R.string.news_air_text),
        Triple(FenpoIcons.Bluetooth, R.string.news_connection, R.string.news_connection_text),
    )

/** What the last update brought and where it is. New texts here raise InstallRecord's NEWS_EDITION. */
@Composable
fun WhatsNewScreen(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.news_title), onBack = onBack)
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp)) {
            NEWS.forEachIndexed { index, (icon, title, text) ->
                if (index > 0) RowDivider()
                FenpoListRow(
                    title = stringResource(title),
                    supporting = stringResource(text),
                    leading = { IconTile(icon) },
                )
            }
        }
        Text(
            text = stringResource(R.string.news_pc_note),
            modifier = Modifier.padding(16.dp),
            style = MaterialTheme.typography.bodySmall,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}
