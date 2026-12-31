package com.fenpo.android.feature.pairing

import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.provider.Settings
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.IntentSenderRequest
import androidx.activity.result.contract.ActivityResultContracts
import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.animation.animateColorAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.CircularProgressIndicator
import androidx.compose.material3.Icon
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalInspectionMode
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.fenpo.android.core.data.permissions.AppPermission
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.designsystem.theme.FenpoTheme

/**
 * Steps screen with its view model. The "Nearby devices" permission (Bluetooth, and the local
 * network on Android 17, docs/ANDROID.md §3) is asked first; pairing starts once it is answered,
 * whatever the answer is. The companion device step then shows the system dialog from here.
 */
@Composable
fun PairingStepsRoute(
    code: String,
    onBack: () -> Unit,
    onRescan: () -> Unit,
    onOpenPermissions: () -> Unit,
    onDone: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val viewModel =
        hiltViewModel<PairingViewModel, PairingViewModel.Factory>(key = code) { factory -> factory.create(code) }
    val state by viewModel.state.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val nearby = AppPermission.NEARBY_DEVICES.runtimePermissions
    val start = {
        viewModel.start(
            bluetoothAllowed = context.isGranted(AppPermission.BLUETOOTH_PERMISSIONS),
            localNetworkAllowed = context.isGranted(nearby - AppPermission.BLUETOOTH_PERMISSIONS.toSet()),
        )
    }
    val launcher = rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { start() }
    LaunchedEffect(Unit) {
        if (context.isGranted(nearby)) start() else launcher.launch(nearby.toTypedArray())
    }
    val companionDialog =
        rememberLauncherForActivityResult(ActivityResultContracts.StartIntentSenderForResult()) { result ->
            viewModel.onCompanionDialogResult(result.resultCode, result.data)
        }
    LaunchedEffect(state.device) {
        if (state.device == StepStatus.ACTIVE) {
            val activity = context.findActivity() ?: return@LaunchedEffect
            viewModel.linkBluetooth(
                activity,
            ) { sender -> companionDialog.launch(IntentSenderRequest.Builder(sender).build()) }
        }
    }
    var leaving by remember { mutableStateOf(false) }
    BackHandler(enabled = state.running) { leaving = true }
    // The step may end while the question is open; then there is nothing to lose.
    if (leaving && state.running) {
        LeavePairingDialog(
            wifiDone = state.wifi == StepStatus.DONE,
            onStay = { leaving = false },
            onLeave = onBack,
        )
    }
    PairingStepsScreen(
        state = state,
        onBack = { if (state.running) leaving = true else onBack() },
        actions =
            PairingStepsActions(
                rescan = onRescan,
                // The permission may have been given in Settings since.
                tryAgain = start,
                pairAgain = viewModel::pairAgain,
                retryLink = viewModel::retryLink,
                skipBluetooth = viewModel::skipBluetooth,
                openWifiSettings = { context.open(Intent(Settings.ACTION_WIFI_SETTINGS)) },
                openAppSettings = {
                    context.open(
                        Intent(
                            Settings.ACTION_APPLICATION_DETAILS_SETTINGS,
                            Uri.fromParts("package", context.packageName, null),
                        ),
                    )
                },
                openPermissions = onOpenPermissions,
                done = onDone,
                cancel = onBack,
            ),
        modifier = modifier,
    )
}

/** What the buttons under the steps do. */
class PairingStepsActions(
    val rescan: () -> Unit = {},
    val tryAgain: () -> Unit = {},
    val pairAgain: () -> Unit = {},
    val retryLink: () -> Unit = {},
    val skipBluetooth: () -> Unit = {},
    val openWifiSettings: () -> Unit = {},
    val openAppSettings: () -> Unit = {},
    val openPermissions: () -> Unit = {},
    val done: () -> Unit = {},
    val cancel: () -> Unit = {},
)

/**
 * "Almost done" (design: "Bilgisayarı tanıtma"). The system's companion device and Bluetooth
 * pairing dialogs appear on top of this screen. Below the steps it says what is awaited and on
 * which device, or why a step failed, and every state has a button that leads out of it.
 */
@Composable
fun PairingStepsScreen(
    state: PairingStepsState,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    actions: PairingStepsActions = PairingStepsActions(),
) {
    Column(modifier = modifier.fillMaxSize()) {
        FenpoSubTopBar(
            title =
                stringResource(
                    if (state.permissions ==
                        StepStatus.DONE
                    ) {
                        R.string.steps_title_done
                    } else {
                        R.string.steps_title
                    },
                ),
            onBack = onBack,
        )
        Column(
            modifier =
                Modifier
                    .weight(1f)
                    .verticalScroll(rememberScrollState())
                    .padding(horizontal = 16.dp, vertical = 4.dp),
        ) {
            FenpoCard { Steps(state) }
        }
        Column(modifier = Modifier.fillMaxWidth().padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            when {
                state.problem != null -> ProblemPanel(state.problem, state.pcName, actions, onBack)
                state.linkError != null -> LinkErrorPanel(state.linkError, actions)
                state.alreadyConnected -> AlreadyConnectedPanel(state.pcName, actions)
                state.paired -> PairedPanel(state, actions)
                else -> WaitingPanel(state, actions)
            }
        }
    }
}

@Composable
private fun ColumnScope.Steps(state: PairingStepsState) {
    Step(
        icon = FenpoIcons.Wifi,
        title = stringResource(R.string.step_wifi),
        status = state.wifi,
        doneText = stringResource(R.string.step_wifi_done, state.pcName),
        activeText =
            if (state.secondsToAnswer == null) {
                stringResource(R.string.step_looking, state.pcName)
            } else {
                stringResource(R.string.step_waiting)
            },
        failedText = state.problem?.let { stringResource(it.title()) },
        busy = state.wifi == StepStatus.ACTIVE,
        timeLeft = state.secondsToAnswer?.let { it / PairingStepsState.ANSWER_SECONDS.toFloat() },
    )
    if (state.wifiOnly != WifiOnly.PHONE) {
        Step(
            icon = FenpoIcons.Pc,
            title = stringResource(R.string.step_device),
            status = state.device,
            activeText = stringResource(R.string.step_looking, state.pcName),
            busy = state.device == StepStatus.ACTIVE,
            failedText = stringResource((state.linkError ?: LinkError.NOT_ASSOCIATED).title()),
        )
        Step(
            icon = FenpoIcons.Bluetooth,
            title = stringResource(R.string.step_bluetooth),
            status = state.bluetooth,
            activeText = stringResource(R.string.step_bluetooth_active),
            failedText = stringResource(LinkError.BLUETOOTH_FAILED.title()),
            busy = state.bluetooth == StepStatus.ACTIVE,
        )
    }
    Step(
        icon = FenpoIcons.Bell,
        title = stringResource(R.string.step_permissions),
        status = state.permissions,
        activeText = stringResource(R.string.step_permissions_next),
    )
}

/** What is awaited, on which device, and the way out of the wait. */
@Composable
private fun ColumnScope.WaitingPanel(
    state: PairingStepsState,
    actions: PairingStepsActions,
) {
    val seconds = state.secondsToAnswer
    val bar = Modifier.fillMaxWidth().padding(bottom = 4.dp)
    if (LocalInspectionMode.current) {
        LinearProgressIndicator(progress = { STILL }, modifier = bar)
    } else {
        LinearProgressIndicator(modifier = bar)
    }
    when {
        state.wifi != StepStatus.DONE && seconds == null -> {
            PanelText(stringResource(R.string.wait_looking))
            SecondaryButton(R.string.pairing_cancel, actions.cancel)
        }

        state.wifi != StepStatus.DONE -> {
            Text(
                text = stringResource(R.string.wait_answer_title, state.pcName),
                style = MaterialTheme.typography.titleMedium,
            )
            PanelText(
                if (seconds != null && seconds > 0) {
                    pluralStringResource(R.plurals.wait_answer_seconds, seconds, seconds)
                } else {
                    stringResource(R.string.wait_answer_over)
                },
            )
            SecondaryButton(R.string.pairing_cancel, actions.cancel)
        }

        state.bluetooth == StepStatus.ACTIVE -> {
            PanelText(stringResource(R.string.wait_bond))
            PanelText(stringResource(R.string.wait_minute))
            SecondaryButton(R.string.pairing_skip, actions.skipBluetooth)
        }

        else -> {
            PanelText(stringResource(R.string.wait_choose, state.pcName))
            PanelText(stringResource(R.string.wait_minute))
            SecondaryButton(R.string.pairing_skip, actions.skipBluetooth)
        }
    }
}

@Composable
private fun ColumnScope.ProblemPanel(
    problem: PairingProblem,
    pcName: String,
    actions: PairingStepsActions,
    onClose: () -> Unit,
) {
    PanelText(problem.fixText(pcName))
    when (problem.fix) {
        PairingFix.TRY_AGAIN -> {
            PrimaryButton(R.string.pairing_retry, actions.tryAgain)
            SecondaryButton(R.string.pairing_rescan, actions.rescan)
        }

        PairingFix.NEW_CODE -> {
            PrimaryButton(R.string.pairing_rescan, actions.rescan)
            SecondaryButton(R.string.pairing_close, onClose)
        }

        PairingFix.WIFI_SETTINGS -> {
            PrimaryButton(R.string.pairing_open_wifi, actions.openWifiSettings)
            SecondaryButton(R.string.pairing_retry, actions.tryAgain)
        }

        PairingFix.APP_SETTINGS -> {
            PrimaryButton(R.string.scanner_open_settings, actions.openAppSettings)
            SecondaryButton(R.string.pairing_retry, actions.tryAgain)
        }
    }
}

@Composable
private fun ColumnScope.LinkErrorPanel(
    error: LinkError,
    actions: PairingStepsActions,
) {
    PanelText(
        stringResource(
            when (error) {
                LinkError.BLUETOOTH_OFF -> R.string.link_fix_bluetooth_off
                LinkError.NOT_ASSOCIATED -> R.string.link_fix_not_associated
                LinkError.BLUETOOTH_FAILED -> R.string.link_fix_bluetooth
            },
        ),
    )
    PrimaryButton(R.string.pairing_retry, actions.retryLink)
    SecondaryButton(R.string.pairing_skip, actions.skipBluetooth)
}

@Composable
private fun ColumnScope.AlreadyConnectedPanel(
    pcName: String,
    actions: PairingStepsActions,
) {
    PanelText(stringResource(R.string.already_connected, pcName))
    PrimaryButton(R.string.pairing_done, actions.done)
    SecondaryButton(R.string.pairing_again, actions.pairAgain)
}

@Composable
private fun ColumnScope.PairedPanel(
    state: PairingStepsState,
    actions: PairingStepsActions,
) {
    when (state.wifiOnly) {
        WifiOnly.NEARBY_DEVICES_OFF -> PanelText(stringResource(R.string.paired_nearby_off))
        WifiOnly.SKIPPED -> PanelText(stringResource(R.string.paired_skipped))
        WifiOnly.PHONE -> PanelText(stringResource(R.string.paired_phone, state.pcName))
        null -> Unit
    }
    if (state.permissions == StepStatus.DONE) {
        PrimaryButton(R.string.pairing_done, actions.done)
    } else {
        PrimaryButton(R.string.pairing_open_permissions, actions.openPermissions)
        SecondaryButton(R.string.pairing_later, actions.done)
    }
}

/** Where an endless indicator stands in a picture; one that turns never lets a test settle. */
private const val STILL = 0.4f

/** Asked before a running step is cut short. */
@Composable
internal fun LeavePairingDialog(
    wifiDone: Boolean,
    onStay: () -> Unit,
    onLeave: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onStay,
        title = { Text(stringResource(R.string.leave_title)) },
        text = { Text(stringResource(if (wifiDone) R.string.leave_text_linked else R.string.leave_text)) },
        confirmButton = { TextButton(onClick = onStay) { Text(stringResource(R.string.leave_stay)) } },
        dismissButton = { TextButton(onClick = onLeave) { Text(stringResource(R.string.leave_go)) } },
    )
}

@Composable
private fun PanelText(text: String) {
    Text(
        text = text,
        style = MaterialTheme.typography.bodyMedium,
        color = MaterialTheme.colorScheme.onSurfaceVariant,
        modifier = Modifier.padding(bottom = 8.dp),
    )
}

@Composable
internal fun PrimaryButton(
    @StringRes label: Int,
    onClick: () -> Unit,
) {
    Button(onClick = onClick, modifier = Modifier.fillMaxWidth().height(56.dp)) {
        Text(stringResource(label), style = MaterialTheme.typography.titleMedium)
    }
}

@Composable
private fun SecondaryButton(
    @StringRes label: Int,
    onClick: () -> Unit,
) {
    TextButton(onClick = onClick, modifier = Modifier.fillMaxWidth()) { Text(stringResource(label)) }
}

@Composable
private fun Step(
    @DrawableRes icon: Int,
    title: String,
    status: StepStatus,
    doneText: String = stringResource(R.string.step_done),
    activeText: String = stringResource(R.string.step_waiting),
    failedText: String? = null,
    busy: Boolean = false,
    timeLeft: Float? = null,
) {
    val colors = MaterialTheme.colorScheme
    val extended = FenpoTheme.extendedColors
    val (containerNow, contentNow) =
        when (status) {
            StepStatus.DONE -> extended.successContainer to extended.onSuccessContainer
            StepStatus.ACTIVE -> colors.primaryContainer to colors.onPrimaryContainer
            StepStatus.QUEUED, StepStatus.SKIPPED -> colors.surfaceContainerHighest to colors.onSurfaceVariant
            StepStatus.FAILED -> colors.errorContainer to colors.onErrorContainer
        }
    val container by animateColorAsState(containerNow, label = "step")
    val content by animateColorAsState(contentNow, label = "step icon")
    Row(
        modifier = Modifier.padding(horizontal = 16.dp, vertical = 12.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        Surface(modifier = Modifier.size(40.dp), shape = CircleShape, color = container, contentColor = content) {
            Icon(
                painter = painterResource(if (status == StepStatus.DONE) FenpoIcons.Check else icon),
                contentDescription = null,
                modifier = Modifier.padding(8.dp),
            )
        }
        Column(modifier = Modifier.weight(1f)) {
            Text(text = title, style = MaterialTheme.typography.bodyLarge)
            Text(
                text =
                    when (status) {
                        StepStatus.DONE -> doneText
                        StepStatus.ACTIVE -> activeText
                        StepStatus.QUEUED -> stringResource(R.string.step_queued)
                        StepStatus.SKIPPED -> stringResource(R.string.step_skipped)
                        StepStatus.FAILED -> failedText ?: stringResource(R.string.step_failed)
                    },
                style = MaterialTheme.typography.bodyMedium,
                color = if (status == StepStatus.FAILED) colors.error else colors.onSurfaceVariant,
            )
        }
        if (busy) {
            val size = Modifier.size(20.dp)
            val shown = timeLeft ?: STILL.takeIf { LocalInspectionMode.current }
            if (shown == null) {
                CircularProgressIndicator(modifier = size, strokeWidth = 2.dp)
            } else {
                CircularProgressIndicator(progress = { shown }, modifier = size, strokeWidth = 2.dp)
            }
        }
    }
}

@StringRes
private fun PairingProblem.title(): Int =
    when (this) {
        PairingProblem.NO_WIFI -> R.string.pairing_error_no_wifi
        PairingProblem.LOCAL_NETWORK_OFF -> R.string.pairing_error_local_network
        PairingProblem.UNREACHABLE -> R.string.pairing_error_unreachable
        PairingProblem.CERTIFICATE_MISMATCH -> R.string.pairing_error_certificate
        PairingProblem.HANDSHAKE_FAILED -> R.string.pairing_error_handshake
        PairingProblem.TOKEN_EXPIRED -> R.string.pairing_error_token_expired
        PairingProblem.TOKEN_INVALID -> R.string.pairing_error_token_invalid
        PairingProblem.REJECTED -> R.string.pairing_error_rejected
        PairingProblem.NO_ANSWER -> R.string.pairing_error_no_answer
        PairingProblem.OTHER_KEY -> R.string.pairing_error_other_key
        PairingProblem.PROTOCOL_MISMATCH -> R.string.pairing_error_protocol
        PairingProblem.TIMED_OUT -> R.string.pairing_error_timeout
        PairingProblem.UNEXPECTED -> R.string.pairing_error_unexpected
    }

@Composable
private fun PairingProblem.fixText(pcName: String): String =
    when (this) {
        PairingProblem.NO_WIFI -> stringResource(R.string.pairing_fix_no_wifi)
        PairingProblem.LOCAL_NETWORK_OFF -> stringResource(R.string.pairing_fix_local_network)
        PairingProblem.UNREACHABLE -> stringResource(R.string.pairing_fix_unreachable)
        PairingProblem.CERTIFICATE_MISMATCH -> stringResource(R.string.pairing_fix_certificate)
        PairingProblem.HANDSHAKE_FAILED -> stringResource(R.string.pairing_fix_handshake)
        PairingProblem.TOKEN_EXPIRED, PairingProblem.TOKEN_INVALID -> stringResource(R.string.pairing_fix_new_code)
        PairingProblem.REJECTED -> stringResource(R.string.pairing_fix_rejected)
        PairingProblem.NO_ANSWER -> stringResource(R.string.pairing_fix_no_answer, pcName)
        PairingProblem.OTHER_KEY -> stringResource(R.string.pairing_fix_other_key)
        PairingProblem.PROTOCOL_MISMATCH -> stringResource(R.string.pairing_fix_update)
        PairingProblem.TIMED_OUT -> stringResource(R.string.pairing_fix_timeout)
        PairingProblem.UNEXPECTED -> stringResource(R.string.pairing_fix_unexpected)
    }

@StringRes
private fun LinkError.title(): Int =
    when (this) {
        LinkError.BLUETOOTH_OFF -> R.string.link_error_bluetooth_off
        LinkError.NOT_ASSOCIATED -> R.string.link_error_not_associated
        LinkError.BLUETOOTH_FAILED -> R.string.link_error_bluetooth
    }

private fun Context.isGranted(permissions: List<String>): Boolean =
    permissions.all { ContextCompat.checkSelfPermission(this, it) == PackageManager.PERMISSION_GRANTED }

private fun Context.open(settings: Intent) {
    runCatching { startActivity(settings.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
}
