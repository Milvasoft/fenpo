package com.fenpo.android.feature.home

import android.widget.Toast
import androidx.annotation.StringRes
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.ViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.commands.PcCommands
import com.fenpo.android.core.designsystem.component.ColorTile
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.PcCommand
import com.fenpo.protocol.v1.PcCommandOutcome
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject

/** What PC > Commands shows. */
sealed interface PcCommandsUiState {
    data object NotConnected : PcCommandsUiState

    /** Fenpo on the PC is older than this feature. */
    data object PcTooOld : PcCommandsUiState

    /** @property commands Empty when none are defined on the PC. */
    data class Ready(
        val commands: List<PcCommand>,
    ) : PcCommandsUiState
}

@HiltViewModel
class PcCommandsViewModel
    @Inject
    constructor(
        private val pcCommands: PcCommands,
        messenger: PcMessenger,
        connectionStatus: ConnectionStatus,
    ) : ViewModel() {
        val state: StateFlow<PcCommandsUiState> =
            combine(
                pcCommands.commands,
                messenger.capabilities,
                connectionStatus.snapshot,
            ) { commands, capabilities, connection ->
                when {
                    Capability.CAPABILITY_PC_COMMANDS in capabilities -> PcCommandsUiState.Ready(commands)
                    connection.connected -> PcCommandsUiState.PcTooOld
                    else -> PcCommandsUiState.NotConnected
                }
            }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), PcCommandsUiState.NotConnected)

        suspend fun run(command: PcCommand): PcCommandOutcome? = pcCommands.run(command.id)
    }

/** PC > Commands with its view model. */
@Composable
fun PcCommandsRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: PcCommandsViewModel = hiltViewModel(),
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val resources = LocalResources.current
    val scope = rememberCoroutineScope()
    PcCommandsScreen(
        state = state,
        onBack = onBack,
        onRun = { command ->
            scope.launch {
                val message = resources.getString(viewModel.run(command).message(), command.name)
                Toast.makeText(context, message, Toast.LENGTH_SHORT).show()
            }
        },
        modifier = modifier,
    )
}

@StringRes
private fun PcCommandOutcome?.message(): Int =
    when (this) {
        PcCommandOutcome.PC_COMMAND_OUTCOME_STARTED -> R.string.commands_started

        PcCommandOutcome.PC_COMMAND_OUTCOME_UNKNOWN -> R.string.commands_unknown

        PcCommandOutcome.PC_COMMAND_OUTCOME_LOCKED -> R.string.commands_locked

        PcCommandOutcome.PC_COMMAND_OUTCOME_FAILED,
        PcCommandOutcome.PC_COMMAND_OUTCOME_UNSPECIFIED,
        -> R.string.commands_failed

        null -> R.string.commands_no_answer
    }

/**
 * The commands defined on the PC; a tap runs one, after a question if the PC's user wants that. The
 * design does not draw it; it uses the app's sub-screen bar, card and rows.
 *
 * @param asked A command whose question is open at first; used by screenshot tests.
 */
@Composable
fun PcCommandsScreen(
    state: PcCommandsUiState,
    onBack: () -> Unit,
    onRun: (PcCommand) -> Unit,
    modifier: Modifier = Modifier,
    asked: PcCommand? = null,
) {
    var confirming by remember { mutableStateOf(asked) }
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.commands_title), onBack = onBack)
        when (state) {
            PcCommandsUiState.NotConnected -> {
                Note(R.string.commands_not_connected)
            }

            PcCommandsUiState.PcTooOld -> {
                Note(R.string.commands_pc_too_old)
            }

            is PcCommandsUiState.Ready -> {
                if (state.commands.isEmpty()) {
                    Note(R.string.commands_empty)
                } else {
                    Commands(state.commands) { if (it.confirm) confirming = it else onRun(it) }
                }
            }
        }
    }
    confirming?.let { command ->
        AlertDialog(
            onDismissRequest = { confirming = null },
            title = { Text(stringResource(R.string.commands_confirm_title, command.name)) },
            text = { Text(stringResource(R.string.commands_confirm_text)) },
            confirmButton = {
                TextButton(
                    onClick = {
                        confirming = null
                        onRun(command)
                    },
                ) { Text(stringResource(R.string.commands_run)) }
            },
            dismissButton = {
                TextButton(onClick = { confirming = null }) { Text(stringResource(R.string.commands_cancel)) }
            },
        )
    }
}

/** The PC's commands as a board, in the order they have there. */
@Composable
private fun Commands(
    commands: List<PcCommand>,
    onClick: (PcCommand) -> Unit,
) {
    BoxWithConstraints(modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp)) {
        val columns = ((maxWidth + GAP) / (NARROWEST + GAP)).toInt().coerceAtLeast(1)
        Column(verticalArrangement = Arrangement.spacedBy(GAP)) {
            commands.chunked(columns).forEach { row ->
                Row(
                    modifier = Modifier.height(IntrinsicSize.Max),
                    horizontalArrangement = Arrangement.spacedBy(GAP),
                ) {
                    row.forEach { command ->
                        ColorTile(
                            icon = command.iconRes(),
                            label = command.name,
                            tone = command.tone(),
                            onClick = { onClick(command) },
                            modifier = Modifier.weight(1f).fillMaxHeight(),
                            detail = if (command.confirm) stringResource(R.string.commands_asks) else null,
                        )
                    }
                    repeat(columns - row.size) { Spacer(Modifier.weight(1f)) }
                }
            }
        }
    }
}

private val GAP = 12.dp

/** Three next to each other on a phone. */
private val NARROWEST = 104.dp

@Composable
private fun Note(
    @StringRes text: Int,
) {
    NoteBox(
        text = stringResource(text),
        icon = FenpoIcons.Info,
        modifier = Modifier.padding(16.dp),
        emphasized = false,
    )
}
