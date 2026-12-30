package com.fenpo.android.feature.settings

import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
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
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import javax.inject.Inject

/** Navigation key of Settings > Ways to connect. */
@Serializable
data object ConnectionWaysKey : NavKey

@HiltViewModel
class ConnectionWaysViewModel
    @Inject
    constructor(
        private val settings: SettingsRepository,
    ) : ViewModel() {
        /** Whether Fenpo may use the user's VPN; `null` until read. */
        val overVpn: StateFlow<Boolean?> =
            settings.settings
                .map { it.connectOverVpn }
                .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), null)

        fun setOverVpn(allowed: Boolean) {
            viewModelScope.launch { settings.setConnectOverVpn(allowed) }
        }
    }

/** Settings > Ways to connect with its view model. */
@Composable
fun ConnectionWaysRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: ConnectionWaysViewModel = hiltViewModel(),
) {
    val overVpn by viewModel.overVpn.collectAsStateWithLifecycle()
    ConnectionWaysScreen(overVpn = overVpn, onBack = onBack, onOverVpn = viewModel::setOverVpn, modifier = modifier)
}

/** How the phone can reach the PC: at home, from outside with a VPN, and without a router. */
@Composable
fun ConnectionWaysScreen(
    overVpn: Boolean?,
    onBack: () -> Unit,
    onOverVpn: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.ways_title), onBack = onBack)
        SectionLabel(stringResource(R.string.ways_home))
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp)) {
            Way(FenpoIcons.Wifi, R.string.ways_wifi, R.string.ways_wifi_text)
            RowDivider()
            Way(FenpoIcons.Bluetooth, R.string.ways_bluetooth, R.string.ways_bluetooth_text)
        }
        SectionLabel(stringResource(R.string.ways_away))
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp)) {
            if (overVpn != null) {
                SwitchRow(
                    title = stringResource(R.string.ways_vpn),
                    supporting = stringResource(R.string.ways_vpn_summary),
                    checked = overVpn,
                    onChange = onOverVpn,
                    leading = { IconTile(FenpoIcons.Lock) },
                )
            }
        }
        Text(
            text = stringResource(R.string.ways_vpn_text),
            modifier = Modifier.padding(start = 32.dp, end = 32.dp, top = 10.dp),
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
        SectionLabel(stringResource(R.string.ways_no_router))
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp)) {
            Way(FenpoIcons.Usb, R.string.ways_usb, R.string.ways_usb_text)
            RowDivider()
            Way(FenpoIcons.Hotspot, R.string.ways_hotspot, R.string.ways_hotspot_text)
        }
        NoteBox(
            text = stringResource(R.string.ways_data_note),
            icon = FenpoIcons.Info,
            modifier = Modifier.padding(16.dp),
            emphasized = false,
        )
    }
}

/** One way to connect with what to do for it; longer than a list row's one line. */
@Composable
private fun Way(
    @DrawableRes icon: Int,
    @StringRes title: Int,
    @StringRes text: Int,
) {
    Row(
        modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 14.dp),
        horizontalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        IconTile(icon)
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Text(stringResource(title), style = MaterialTheme.typography.bodyLarge)
            Text(
                text = stringResource(text),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}
