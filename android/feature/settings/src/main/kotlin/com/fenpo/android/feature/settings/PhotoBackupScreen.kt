package com.fenpo.android.feature.settings

import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.photos.PhotoBackupState
import com.fenpo.android.core.connection.photos.PhotoBackupStatus
import com.fenpo.android.core.data.permissions.PhotoLibraryAccess
import com.fenpo.android.core.data.permissions.PhotoPermissions
import com.fenpo.android.core.data.photobackup.PhotoBackupRepository
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.format.relativeTime
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.protocol.v1.Capability
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import java.time.Instant
import javax.inject.Inject

/** Navigation key of Settings > Photo backup. */
@Serializable
data object PhotoBackupKey : NavKey

/**
 * What Settings > Photo backup shows.
 *
 * @property lastAt When the PC last got a photo, or `null`.
 * @property pcTooOld The PC is connected, and its Fenpo has no photo backup.
 */
data class PhotoBackupUiState(
    val enabled: Boolean = false,
    val videos: Boolean = false,
    val status: PhotoBackupStatus = PhotoBackupStatus.Off,
    val lastAt: Instant? = null,
    val pcTooOld: Boolean = false,
    val now: Instant = Instant.EPOCH,
)

@HiltViewModel
class PhotoBackupViewModel
    @Inject
    constructor(
        private val repository: PhotoBackupRepository,
        backup: PhotoBackupState,
        messenger: PcMessenger,
        connectionStatus: ConnectionStatus,
    ) : ViewModel() {
        val state: StateFlow<PhotoBackupUiState> =
            combine(
                repository.settings,
                repository.progress,
                backup.status,
                messenger.capabilities,
                connectionStatus.snapshot,
            ) { settings, progress, status, capabilities, connection ->
                PhotoBackupUiState(
                    enabled = settings.enabled,
                    videos = settings.videos,
                    status = status,
                    lastAt = progress.lastAt,
                    pcTooOld = connection.connected && Capability.CAPABILITY_PHOTO_BACKUP !in capabilities,
                    now = Instant.now(),
                )
            }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), PhotoBackupUiState())

        fun setEnabled(enabled: Boolean) {
            viewModelScope.launch { repository.setEnabled(enabled) }
        }

        fun setVideos(enabled: Boolean) {
            viewModelScope.launch { repository.setVideos(enabled) }
        }
    }

/** Settings > Photo backup with its view model; asks for the photo permission when it goes on. */
@Composable
fun PhotoBackupRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: PhotoBackupViewModel = hiltViewModel(),
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    var access by remember { mutableStateOf(PhotoPermissions.access(context)) }
    LifecycleResumeEffect(Unit) {
        access = PhotoPermissions.access(context)
        onPauseOrDispose {}
    }
    val ask =
        rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
            access = PhotoPermissions.access(context)
            if (access != PhotoLibraryAccess.DENIED) viewModel.setEnabled(true)
        }
    PhotoBackupScreen(
        state = state,
        access = access,
        onBack = onBack,
        onEnable = { enabled ->
            // With only some photos allowed Android asks again, so the user can allow all of them here.
            if (enabled && access != PhotoLibraryAccess.FULL) {
                ask.launch(PhotoPermissions.request)
            } else {
                viewModel.setEnabled(enabled)
            }
        },
        onVideos = viewModel::setVideos,
        modifier = modifier,
    )
}

/**
 * Photo backup: the switch, whether videos go too, and what it does now. The design does not draw
 * it; it uses the app's sub-screen bar and switch rows.
 */
@Composable
fun PhotoBackupScreen(
    state: PhotoBackupUiState,
    access: PhotoLibraryAccess,
    onBack: () -> Unit,
    onEnable: (Boolean) -> Unit,
    onVideos: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
) {
    val on = state.enabled && access != PhotoLibraryAccess.DENIED
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.photo_backup_title), onBack = onBack)
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp)) {
            SwitchRow(
                title = stringResource(R.string.photo_backup_switch),
                supporting = stringResource(R.string.photo_backup_switch_summary),
                checked = on,
                onChange = onEnable,
            )
            RowDivider()
            SwitchRow(
                title = stringResource(R.string.photo_backup_videos),
                supporting = stringResource(R.string.photo_backup_videos_summary),
                checked = state.videos,
                onChange = onVideos,
            )
        }
        AnimatedVisibility(visible = on) {
            Column {
                Text(
                    text = statusText(state),
                    modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 12.dp),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.primary,
                )
                if (access == PhotoLibraryAccess.LIMITED) {
                    NoteBox(
                        text = stringResource(R.string.photo_backup_limited),
                        icon = FenpoIcons.Info,
                        modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 12.dp),
                    )
                }
            }
        }
        NoteBox(
            text = stringResource(R.string.photo_backup_note),
            icon = FenpoIcons.Info,
            modifier = Modifier.padding(16.dp),
            emphasized = false,
        )
    }
}

@Composable
private fun statusText(state: PhotoBackupUiState): String =
    when (val status = state.status) {
        is PhotoBackupStatus.Sending -> {
            pluralStringResource(R.plurals.photo_backup_sending, status.left, status.left)
        }

        is PhotoBackupStatus.NotSaved -> {
            pluralStringResource(R.plurals.photo_backup_not_saved, status.count, status.count)
        }

        PhotoBackupStatus.WaitingForWifi -> {
            stringResource(R.string.photo_backup_wait_wifi)
        }

        PhotoBackupStatus.RefusedByPc -> {
            stringResource(R.string.photo_backup_refused)
        }

        PhotoBackupStatus.UpToDate -> {
            state.lastAt?.let { stringResource(R.string.photo_backup_last, relativeTime(it, state.now)) }
                ?: stringResource(R.string.photo_backup_nothing_new)
        }

        PhotoBackupStatus.WaitingForPc, PhotoBackupStatus.Off -> {
            stringResource(if (state.pcTooOld) R.string.photo_backup_pc_too_old else R.string.photo_backup_waiting)
        }
    }
