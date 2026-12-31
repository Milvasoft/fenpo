package com.fenpo.android.feature.settings

import android.os.Build
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.annotation.StringRes
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.Canvas
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.navigation3.runtime.NavKey
import com.fenpo.android.core.connection.host.GuestSendResult
import com.fenpo.android.core.data.host.HostGuest
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.google.zxing.BarcodeFormat
import com.google.zxing.EncodeHintType
import com.google.zxing.common.BitMatrix
import com.google.zxing.qrcode.QRCodeWriter
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable

/** Navigation key of Settings > Share this phone. */
@Serializable
data object SharePhoneKey : NavKey

/** What the rows and buttons of [SharePhoneScreen] do. */
class SharePhoneActions(
    val setOn: (Boolean) -> Unit = {},
    val setControl: (Boolean) -> Unit = {},
    val openControl: () -> Unit = {},
    val allowScreen: () -> Unit = {},
    val stopScreen: () -> Unit = {},
    val answer: (Boolean) -> Unit = {},
    val sendFiles: (HostGuest) -> Unit = {},
    val sendClipboard: (HostGuest) -> Unit = {},
    val remove: (HostGuest) -> Unit = {},
)

/**
 * Settings > Share this phone with its view model.
 *
 * @param onOpenControl Opens what Fenpo says about control before Android's accessibility settings.
 * @param onAllowScreen Asks Android's question about capturing the screen.
 */
@Composable
fun SharePhoneRoute(
    onBack: () -> Unit,
    onOpenControl: () -> Unit,
    onAllowScreen: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: SharePhoneViewModel = hiltViewModel(),
) {
    val state by viewModel.state.collectAsStateWithLifecycle()
    val code by viewModel.code.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    var filesFor by rememberSaveable { mutableStateOf<String?>(null) }

    fun say(result: GuestSendResult) {
        result.text()?.let { Toast.makeText(context, it, Toast.LENGTH_SHORT).show() }
    }
    val picker =
        rememberLauncherForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
            val guest =
                state
                    ?.guests
                    ?.firstOrNull { it.guest.certificateSha256 == filesFor }
                    ?.guest
            if (uris.isNotEmpty() && guest != null) {
                val result = viewModel.sendFiles(guest, uris)
                if (result != GuestSendResult.STARTED) say(result)
            }
        }
    LifecycleResumeEffect(viewModel) {
        viewModel.look(true)
        onPauseOrDispose { viewModel.look(false) }
    }
    SharePhoneScreen(
        state = state,
        code = code,
        onBack = onBack,
        actions =
            SharePhoneActions(
                setOn = viewModel::setOn,
                setControl = viewModel::setControl,
                openControl = onOpenControl,
                allowScreen = onAllowScreen,
                stopScreen = viewModel::stopScreen,
                answer = viewModel::answer,
                sendFiles = {
                    filesFor = it.certificateSha256
                    picker.launch(arrayOf("*/*"))
                },
                sendClipboard = { scope.launch { say(viewModel.sendClipboard(it)) } },
                remove = viewModel::remove,
            ),
        modifier = modifier,
    )
}

@StringRes
private fun GuestSendResult.text(): Int? =
    when (this) {
        GuestSendResult.STARTED -> R.string.share_phone_sent
        GuestSendResult.EMPTY -> R.string.share_phone_empty
        GuestSendResult.TOO_LARGE -> R.string.share_phone_too_large
        GuestSendResult.NOT_CONNECTED -> R.string.share_phone_away
        GuestSendResult.TURNED_OFF -> R.string.share_phone_clipboard_off
    }

/** This phone for the user's other phones (DECISIONS #100): the switches, the code that pairs one, and who is paired. */
@Composable
fun SharePhoneScreen(
    state: SharePhoneState?,
    code: String?,
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    actions: SharePhoneActions = SharePhoneActions(),
) {
    var removing by remember { mutableStateOf<HostGuest?>(null) }
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoSubTopBar(title = stringResource(R.string.share_phone_title), onBack = onBack)
        if (state == null) return@Column
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp, vertical = 8.dp)) {
            SwitchRow(
                title = stringResource(R.string.share_phone_switch),
                supporting = stringResource(R.string.share_phone_switch_text),
                checked = state.on,
                onChange = actions.setOn,
                leading = { IconTile(FenpoIcons.Phone) },
            )
            if (state.on) Permissions(state, actions)
        }
        if (state.guests.isNotEmpty()) {
            SectionLabel(stringResource(R.string.share_phone_guests))
            FenpoCard(modifier = Modifier.padding(horizontal = 16.dp)) {
                state.guests.forEachIndexed { index, shared ->
                    if (index > 0) RowDivider()
                    GuestRow(shared, actions, onRemove = { removing = shared.guest })
                }
            }
        }
        AnimatedVisibility(visible = state.on) {
            Column {
                SectionLabel(stringResource(R.string.share_phone_code))
                PairCard(code, Modifier.padding(horizontal = 16.dp))
                NoteBox(
                    text =
                        stringResource(
                            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.VANILLA_ICE_CREAM) {
                                R.string.share_phone_lock_note
                            } else {
                                R.string.share_phone_restart_note
                            },
                        ),
                    icon = FenpoIcons.Info,
                    modifier = Modifier.padding(16.dp),
                    emphasized = false,
                )
            }
        }
    }
    removing?.let { guest ->
        Question(
            title = stringResource(R.string.share_phone_remove_title, guest.name),
            text = stringResource(R.string.share_phone_remove_text),
            yes = stringResource(R.string.share_phone_remove_confirm),
            no = stringResource(R.string.share_phone_cancel),
            onAnswer = {
                removing = null
                if (it) actions.remove(guest)
            },
        )
    }
    state?.asking?.let { name ->
        Question(
            title = stringResource(R.string.share_phone_ask_title, name),
            text = stringResource(R.string.share_phone_ask_text),
            yes = stringResource(R.string.share_phone_allow),
            no = stringResource(R.string.share_phone_decline),
            onAnswer = actions.answer,
        )
    }
}

@Composable
private fun ColumnScope.Permissions(
    state: SharePhoneState,
    actions: SharePhoneActions,
) {
    RowDivider()
    if (state.screenReady) {
        FenpoListRow(
            title = stringResource(R.string.share_phone_screen_title),
            supporting = stringResource(R.string.share_phone_screen_ready),
            leading = { IconTile(FenpoIcons.Screens) },
            trailing = {
                TextButton(onClick = actions.stopScreen) { Text(stringResource(R.string.share_phone_stop)) }
            },
        )
    } else {
        FenpoListRow(
            title = stringResource(R.string.share_phone_screen),
            supporting = stringResource(R.string.share_phone_screen_text),
            leading = { IconTile(FenpoIcons.Screens) },
            modifier = Modifier.clickable(onClick = actions.allowScreen),
        )
    }
    RowDivider()
    SwitchRow(
        title = stringResource(R.string.share_phone_control),
        supporting = stringResource(R.string.share_phone_control_text),
        checked = state.control,
        onChange = actions.setControl,
        leading = { IconTile(FenpoIcons.Cursor) },
    )
    if (state.control && !state.service) {
        RowDivider()
        FenpoListRow(
            title = stringResource(R.string.share_phone_service),
            supporting = stringResource(R.string.share_phone_service_text),
            leading = { IconTile(FenpoIcons.Gear) },
            modifier = Modifier.clickable(onClick = actions.openControl),
        )
    }
}

@Composable
private fun GuestRow(
    shared: SharedWith,
    actions: SharePhoneActions,
    onRemove: () -> Unit,
) {
    val guest = shared.guest
    var open by remember { mutableStateOf(false) }

    fun choose(action: () -> Unit): () -> Unit =
        {
            open = false
            action()
        }
    FenpoListRow(
        title = guest.name,
        supporting =
            stringResource(
                if (shared.connected) R.string.share_phone_connected else R.string.share_phone_away,
            ),
        leading = { IconTile(FenpoIcons.Phone) },
        trailing = {
            Box {
                IconButton(onClick = { open = true }) {
                    Icon(
                        painterResource(FenpoIcons.Menu),
                        contentDescription = stringResource(R.string.share_phone_more, guest.name),
                        tint = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
                DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
                    DropdownMenuItem(
                        text = { Text(stringResource(R.string.share_phone_send_files, guest.name)) },
                        leadingIcon = { Icon(painterResource(FenpoIcons.Send), contentDescription = null) },
                        enabled = shared.connected,
                        onClick = choose { actions.sendFiles(guest) },
                    )
                    DropdownMenuItem(
                        text = { Text(stringResource(R.string.share_phone_send_clipboard, guest.name)) },
                        leadingIcon = { Icon(painterResource(FenpoIcons.Clipboard), contentDescription = null) },
                        enabled = shared.connected,
                        onClick = choose { actions.sendClipboard(guest) },
                    )
                    DropdownMenuItem(
                        text = { Text(stringResource(R.string.share_phone_remove, guest.name)) },
                        leadingIcon = { Icon(painterResource(FenpoIcons.Trash), contentDescription = null) },
                        onClick = choose(onRemove),
                    )
                }
            }
        },
    )
}

@Composable
private fun PairCard(
    code: String?,
    modifier: Modifier = Modifier,
) {
    FenpoCard(modifier = modifier.fillMaxWidth()) {
        Column(
            modifier = Modifier.fillMaxWidth().padding(20.dp),
            horizontalAlignment = Alignment.CenterHorizontally,
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            Text(
                text =
                    stringResource(
                        if (code ==
                            null
                        ) {
                            R.string.share_phone_no_network
                        } else {
                            R.string.share_phone_code_text
                        },
                    ),
                modifier = Modifier.fillMaxWidth(),
                style = MaterialTheme.typography.bodyMedium,
            )
            if (code != null) QrCode(code, Modifier.widthIn(max = 240.dp).fillMaxWidth())
        }
    }
}

/** [text] as a QR code, dark on light in both themes: many cameras read no other. */
@Composable
private fun QrCode(
    text: String,
    modifier: Modifier = Modifier,
) {
    val matrix =
        remember(text) {
            QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 0, 0, mapOf(EncodeHintType.MARGIN to 0))
        }
    val label = stringResource(R.string.share_phone_code_label)
    Canvas(
        modifier
            .aspectRatio(1f)
            .background(Color.White, RoundedCornerShape(20.dp))
            .padding(20.dp)
            .semantics {
                contentDescription = label
                role = Role.Image
            },
    ) {
        val side = size.width / matrix.width
        for (y in 0 until matrix.height) {
            var x = 0
            while (x < matrix.width) {
                val run = matrix.darkFrom(x, y)
                // Whole runs, and a touch taller: no light lines between the squares.
                if (run > 0) drawRect(Color.Black, Offset(x * side, y * side), Size(run * side, side + SEAM))
                x += maxOf(run, 1)
            }
        }
    }
}

/** How many squares are dark in row [y] from [x] on. */
private fun BitMatrix.darkFrom(
    x: Int,
    y: Int,
): Int {
    var end = x
    while (end < width && get(end, y)) end++
    return end - x
}

private const val SEAM = 0.5f

@Composable
private fun Question(
    title: String,
    text: String,
    yes: String,
    no: String,
    onAnswer: (Boolean) -> Unit,
) {
    AlertDialog(
        onDismissRequest = { onAnswer(false) },
        title = { Text(title) },
        text = { Text(text) },
        confirmButton = { TextButton(onClick = { onAnswer(true) }) { Text(yes) } },
        dismissButton = { TextButton(onClick = { onAnswer(false) }) { Text(no) } },
    )
}
