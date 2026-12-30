package com.fenpo.android.feature.settings

import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.data.device.PhoneControl
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import javax.inject.Inject

/** Navigation key of Settings > Continue on the PC. */
@Serializable
data object OpenPageKey : NavKey

/**
 * @property allowed The user lets the PC ask for the open page.
 * @property service The accessibility service that reads the address is on.
 */
data class OpenPageState(
    val allowed: Boolean,
    val service: Boolean,
)

@HiltViewModel
class OpenPageViewModel
    @Inject
    constructor(
        private val settings: SettingsRepository,
        phoneControl: PhoneControl,
    ) : ViewModel() {
        /** `null` until read. */
        val state: StateFlow<OpenPageState?> =
            combine(settings.settings, phoneControl.available) { settings, service ->
                OpenPageState(settings.openPage, service)
            }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), null)

        fun setAllowed(allowed: Boolean) {
            viewModelScope.launch { settings.setOpenPage(allowed) }
        }
    }

/** Settings > Continue on the PC with its view model. */
@Composable
fun OpenPageRoute(
    onBack: () -> Unit,
    onOpenPcControl: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: OpenPageViewModel = hiltViewModel(),
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    OpenPageScreen(state, onBack, viewModel::setAllowed, onOpenPcControl, modifier)
}

/** Whether the PC may open the page that is open on this phone, what that takes, and what Fenpo reads for it. */
@Composable
fun OpenPageScreen(
    state: OpenPageState?,
    onBack: () -> Unit,
    onAllow: (Boolean) -> Unit,
    onOpenPcControl: () -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.open_page_title), onBack = onBack)
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp)) {
            if (state != null) {
                SwitchRow(
                    title = stringResource(R.string.open_page_switch),
                    supporting = stringResource(R.string.open_page_switch_text),
                    checked = state.allowed,
                    onChange = onAllow,
                    leading = { IconTile(FenpoIcons.Globe) },
                )
                if (state.allowed && !state.service) {
                    RowDivider()
                    FenpoListRow(
                        title = stringResource(R.string.open_page_service),
                        supporting = stringResource(R.string.open_page_service_text),
                        leading = { IconTile(FenpoIcons.Pc) },
                        modifier = Modifier.clickable(onClick = onOpenPcControl),
                    )
                }
            }
        }
        SectionLabel(stringResource(R.string.open_page_how))
        FenpoCard(modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp)) {
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                Text(stringResource(R.string.open_page_what), style = MaterialTheme.typography.bodyMedium)
                Text(
                    stringResource(R.string.open_page_browsers),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
        NoteBox(
            text = stringResource(R.string.open_page_private),
            icon = FenpoIcons.Lock,
            modifier = Modifier.padding(16.dp),
            emphasized = false,
        )
    }
}
