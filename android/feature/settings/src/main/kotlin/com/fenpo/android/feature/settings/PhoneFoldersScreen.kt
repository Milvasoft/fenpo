package com.fenpo.android.feature.settings

import android.content.ActivityNotFoundException
import android.net.Uri
import android.util.Log
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.animation.animateContentSize
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Button
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.phonefolders.PhoneFolders
import com.fenpo.android.core.connection.phonefolders.PickedFolder
import com.fenpo.android.core.data.phonefolders.PhoneFoldersRepository
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.protocol.v1.Capability
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import javax.inject.Inject

/** Navigation key of Settings > Folders on your PC. */
@Serializable
data object PhoneFoldersKey : NavKey

/**
 * What Settings > Folders on your PC shows.
 *
 * @property changes The PC may also add, rename and delete.
 * @property pcTooOld The PC is connected, and its Fenpo cannot show folders.
 */
data class PhoneFoldersUiState(
    val folders: List<PickedFolder> = emptyList(),
    val changes: Boolean = false,
    val pcTooOld: Boolean = false,
)

@HiltViewModel
class PhoneFoldersViewModel
    @Inject
    constructor(
        private val repository: PhoneFoldersRepository,
        private val phoneFolders: PhoneFolders,
        messenger: PcMessenger,
        connectionStatus: ConnectionStatus,
    ) : ViewModel() {
        val state: StateFlow<PhoneFoldersUiState> =
            combine(
                phoneFolders.picked,
                repository.settings,
                messenger.capabilities,
                connectionStatus.snapshot,
            ) { folders, settings, capabilities, connection ->
                PhoneFoldersUiState(
                    folders = folders,
                    changes = settings.changes,
                    pcTooOld = connection.connected && Capability.CAPABILITY_PHONE_FOLDERS !in capabilities,
                )
            }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), PhoneFoldersUiState())

        fun add(folder: Uri) {
            viewModelScope.launch {
                try {
                    phoneFolders.add(folder)
                } catch (e: SecurityException) {
                    // A storage app that gives access only once; the folder stays out of the list.
                    Log.w("FenpoSettings", "The folder cannot be kept: ${e.javaClass.simpleName}")
                }
            }
        }

        fun remove(folder: String) {
            viewModelScope.launch { phoneFolders.remove(folder) }
        }

        fun setChanges(allowed: Boolean) {
            viewModelScope.launch { repository.setChanges(allowed) }
        }
    }

/** Settings > Folders on your PC with its view model; "Add folder" opens Android's own folder picker. */
@Composable
fun PhoneFoldersRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: PhoneFoldersViewModel = hiltViewModel(),
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val pick =
        rememberLauncherForActivityResult(ActivityResultContracts.OpenDocumentTree()) { folder ->
            if (folder != null) viewModel.add(folder)
        }
    PhoneFoldersScreen(
        state = state,
        onBack = onBack,
        onAdd = {
            try {
                pick.launch(null)
            } catch (e: ActivityNotFoundException) {
                Log.w("FenpoSettings", "No folder picker on this phone", e)
            }
        },
        onRemove = viewModel::remove,
        onChanges = viewModel::setChanges,
        modifier = modifier,
    )
}

/**
 * The folders the PC sees, and whether it may change what is in them. The design does not draw it; it
 * uses the app's sub-screen bar, rows and buttons.
 */
@Composable
fun PhoneFoldersScreen(
    state: PhoneFoldersUiState,
    onBack: () -> Unit,
    onAdd: () -> Unit,
    onRemove: (String) -> Unit,
    onChanges: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.phone_folders_title), onBack = onBack)
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp).animateContentSize()) {
            if (state.folders.isEmpty()) {
                Text(
                    text = stringResource(R.string.phone_folders_empty),
                    modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 16.dp),
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            state.folders.forEach { folder ->
                key(folder.uri) {
                    FolderRow(folder, onRemove)
                    RowDivider()
                }
            }
            Button(onClick = onAdd, modifier = Modifier.padding(horizontal = 16.dp, vertical = 12.dp)) {
                Text(stringResource(R.string.phone_folders_add))
            }
        }
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp, vertical = 4.dp)) {
            SwitchRow(
                title = stringResource(R.string.phone_folders_changes),
                supporting = stringResource(R.string.phone_folders_changes_summary),
                checked = state.changes,
                onChange = onChanges,
            )
        }
        if (state.pcTooOld) {
            NoteBox(
                text = stringResource(R.string.phone_folders_pc_too_old),
                icon = FenpoIcons.Info,
                modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 12.dp),
            )
        }
        NoteBox(
            text = stringResource(R.string.phone_folders_note),
            icon = FenpoIcons.Info,
            modifier = Modifier.padding(16.dp),
            emphasized = false,
        )
    }
}

@Composable
private fun FolderRow(
    folder: PickedFolder,
    onRemove: (String) -> Unit,
) {
    val name = folder.name ?: stringResource(R.string.phone_folders_gone)
    val remove = stringResource(R.string.phone_folders_remove_named, name)
    FenpoListRow(
        title = name,
        supporting = if (folder.name == null) stringResource(R.string.phone_folders_gone_summary) else null,
        leading = { IconTile(FenpoIcons.Folder) },
        trailing = {
            TextButton(
                onClick = { onRemove(folder.uri) },
                modifier = Modifier.semantics { contentDescription = remove },
            ) { Text(stringResource(R.string.phone_folders_remove)) }
        },
    )
}
