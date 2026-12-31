package com.fenpo.android.feature.home

import androidx.annotation.StringRes
import androidx.compose.animation.animateColorAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Button
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedButton
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.rotate
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.connection.ConnectionProblem
import com.fenpo.android.core.connection.LinkKind
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.LinkChip
import com.fenpo.android.core.designsystem.component.PcChoice
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.designsystem.theme.FenpoTheme

/** The paired PC: connection state, name, operating system, active connection paths and what is wrong. */
@Composable
internal fun PcCard(
    pc: PcCardState,
    modifier: Modifier = Modifier,
    onPair: () -> Unit = {},
    onOpenPermissions: () -> Unit = {},
    onConnect: () -> Unit = {},
    onWake: () -> Unit = {},
    pcs: List<PcChoice> = emptyList(),
    onUsePc: (PcChoice) -> Unit = {},
    onFinishPairing: () -> Unit = {},
) {
    val glow = MaterialTheme.colorScheme.primary.copy(alpha = 0.22f)
    FenpoCard(modifier = modifier.fillMaxWidth()) {
        Column(
            modifier =
                Modifier
                    .fillMaxWidth()
                    .drawBehind {
                        val radius = 120.dp.toPx()
                        drawCircle(
                            brush =
                                Brush.radialGradient(
                                    listOf(glow, Color.Transparent),
                                    Offset(size.width - 60.dp.toPx(), 40.dp.toPx()),
                                    radius,
                                ),
                            radius = radius,
                            center = Offset(size.width - 60.dp.toPx(), 40.dp.toPx()),
                        )
                    }.padding(20.dp),
        ) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                if (pc.phone) PhoneIllustration() else LaptopIllustration()
                Column {
                    ConnectionState(connected = pc.connected)
                    if (pcs.size > 1) {
                        PcNameMenu(pc.name, pcs, onUsePc, onPair)
                    } else {
                        Text(text = pc.name, style = MaterialTheme.typography.titleLarge)
                    }
                    Text(
                        text =
                            when {
                                pc.osLabel != null && pc.phone -> pc.osLabel
                                pc.osLabel != null -> stringResource(R.string.pc_os_at_desk, pc.osLabel)
                                pc.paused -> stringResource(R.string.paused_state)
                                pc.searching -> stringResource(R.string.pc_searching)
                                pc.phone -> stringResource(R.string.phone_waiting)
                                else -> stringResource(R.string.pc_waiting_for_connection)
                            },
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                    )
                }
            }
            if (pc.bluetooth || pc.wifi) {
                Row(modifier = Modifier.padding(top = 16.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    if (!pc.phone) {
                        LinkChip(
                            label = stringResource(R.string.link_bluetooth),
                            icon = FenpoIcons.Bluetooth,
                            active = pc.bluetooth,
                        )
                    }
                    WifiChip(pc)
                }
            }
            if (pc.problem != null) Problem(pc.problem, pc, onPair, onOpenPermissions)
            if (pc.pairingUnfinished && pc.connected && pc.problem == null) Unfinished(onFinishPairing)
            if (!pc.connected && pc.problem !in NEEDS_PAIRING) Away(pc, onConnect, onWake)
        }
    }
}

/** The name as a button: the paired PCs, the one in use with a tick, and "Add a PC". */
@Composable
private fun PcNameMenu(
    name: String,
    pcs: List<PcChoice>,
    onUse: (PcChoice) -> Unit,
    onAdd: () -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    Box {
        Row(
            modifier =
                Modifier
                    .clip(MaterialTheme.shapes.small)
                    .clickable(onClickLabel = stringResource(R.string.pc_menu_open), role = Role.DropdownList) {
                        open = true
                    }.padding(vertical = 4.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(4.dp),
        ) {
            Text(
                text = name,
                modifier = Modifier.weight(1f, fill = false),
                style = MaterialTheme.typography.titleLarge,
            )
            Icon(
                painterResource(FenpoIcons.Chevron),
                contentDescription = null,
                modifier = Modifier.size(20.dp).rotate(DOWN),
                tint = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
        DropdownMenu(
            expanded = open,
            onDismissRequest = { open = false },
        ) { PcMenuItems(pcs, { open = false }, onUse, onAdd) }
    }
}

@Composable
internal fun ColumnScope.PcMenuItems(
    pcs: List<PcChoice>,
    onClose: () -> Unit,
    onUse: (PcChoice) -> Unit,
    onAdd: () -> Unit,
) {
    pcs.forEach { pc ->
        DropdownMenuItem(
            text = { Text(pc.name) },
            leadingIcon = {
                if (pc.inUse) Icon(painterResource(FenpoIcons.Check), contentDescription = null)
            },
            modifier = Modifier.semantics { selected = pc.inUse },
            onClick = {
                onClose()
                onUse(pc)
            },
        )
    }
    HorizontalDivider()
    DropdownMenuItem(
        text = { Text(stringResource(R.string.home_add_pc)) },
        leadingIcon = { Icon(painterResource(FenpoIcons.Plus), contentDescription = null) },
        onClick = {
            onClose()
            onAdd()
        },
    )
}

/** Turns the chevron, which points right. */
private const val DOWN = 90f

/** The path over a network, called what the user calls it. */
@Composable
private fun WifiChip(pc: PcCardState) {
    val (label, icon) =
        when (pc.wifiKind.takeIf { pc.wifi }) {
            LinkKind.VPN -> R.string.link_vpn to FenpoIcons.Lock
            LinkKind.USB -> R.string.link_usb to FenpoIcons.Usb
            LinkKind.HOTSPOT -> R.string.link_hotspot to FenpoIcons.Hotspot
            LinkKind.WIFI, null -> R.string.link_wifi to FenpoIcons.Wifi
        }
    LinkChip(label = stringResource(label), icon = icon, active = pc.wifi)
}

/** What to tell after the wake signal was [sent] or could not be. */
@StringRes
internal fun wakeMessage(sent: Boolean): Int = if (sent) R.string.away_wake_sent else R.string.away_wake_failed

/** The usual reasons for a PC that is just not there, "Connect now" and the way to wake it. */
@Composable
private fun Away(
    pc: PcCardState,
    onConnect: () -> Unit,
    onWake: () -> Unit,
) {
    Column(modifier = Modifier.padding(top = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        if (pc.problem == null) {
            Text(
                text =
                    stringResource(
                        when {
                            pc.paused -> R.string.paused_reason
                            pc.phone -> R.string.phone_away
                            pc.phoneOnWifi -> R.string.away_reason
                            else -> R.string.away_no_wifi
                        },
                    ),
                style = MaterialTheme.typography.bodyMedium,
            )
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            FilledTonalButton(onClick = onConnect) { Text(stringResource(R.string.away_connect)) }
            if (pc.canWake) OutlinedButton(onClick = onWake) { Text(stringResource(R.string.away_wake)) }
        }
    }
}

/** Pairing was left after its Wi‑Fi step; Bluetooth can be added at any time. */
@Composable
private fun Unfinished(onFinish: () -> Unit) {
    Column(modifier = Modifier.padding(top = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(text = stringResource(R.string.pair_unfinished), style = MaterialTheme.typography.bodyMedium)
        FilledTonalButton(onClick = onFinish) { Text(stringResource(R.string.pair_finish)) }
    }
}

/** Trying again cannot help with these; [Problem] offers what does. */
private val NEEDS_PAIRING = setOf(ConnectionProblem.NOT_PAIRED)

/** Why the PC, or one path to it, is not there, and the way out. */
@Composable
private fun Problem(
    problem: ConnectionProblem,
    pc: PcCardState,
    onPair: () -> Unit,
    onOpenPermissions: () -> Unit,
) {
    val text =
        when (problem) {
            ConnectionProblem.NOT_PAIRED -> {
                stringResource(R.string.problem_not_paired, pc.name)
            }

            ConnectionProblem.NEARBY_DEVICES_OFF -> {
                stringResource(R.string.problem_nearby_devices)
            }

            ConnectionProblem.BOND_LOST -> {
                stringResource(R.string.problem_bond_lost, pc.name)
            }

            ConnectionProblem.NO_ANSWER -> {
                stringResource(if (pc.phone) R.string.phone_no_answer else R.string.problem_no_answer, pc.name)
            }
        }
    Column(modifier = Modifier.padding(top = 16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        Text(text = text, style = MaterialTheme.typography.bodyMedium)
        when (problem) {
            ConnectionProblem.NOT_PAIRED, ConnectionProblem.BOND_LOST -> {
                Button(onClick = onPair) { Text(stringResource(R.string.problem_pair_again)) }
            }

            ConnectionProblem.NEARBY_DEVICES_OFF -> {
                Button(onClick = onOpenPermissions) { Text(stringResource(R.string.problem_open_permissions)) }
            }

            ConnectionProblem.NO_ANSWER -> {
                Unit
            }
        }
    }
}

/** Shown instead of [PcCard] before the first pairing: what Fenpo does and how to begin. */
@Composable
internal fun NotPairedCard(
    onPair: () -> Unit,
    modifier: Modifier = Modifier,
) {
    FenpoCard(modifier = modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(20.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(16.dp)) {
                LaptopIllustration()
                Text(text = stringResource(R.string.not_paired_title), style = MaterialTheme.typography.titleMedium)
            }
            Text(
                text = stringResource(R.string.not_paired_body),
                modifier = Modifier.padding(top = 12.dp),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
            Button(onClick = onPair, modifier = Modifier.padding(top = 16.dp)) {
                Text(stringResource(R.string.not_paired_action))
            }
            Text(
                text = stringResource(R.string.not_paired_get),
                modifier = Modifier.padding(top = 12.dp),
                style = MaterialTheme.typography.bodySmall,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun ConnectionState(connected: Boolean) {
    val color by animateColorAsState(
        if (connected) FenpoTheme.extendedColors.success else MaterialTheme.colorScheme.onSurfaceVariant,
        label = "connection",
    )
    Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(6.dp)) {
        Box(
            Modifier
                .size(8.dp)
                .clip(CircleShape)
                .background(color),
        )
        Text(
            text = stringResource(if (connected) R.string.pc_connected else R.string.pc_not_connected),
            style = MaterialTheme.typography.labelLarge,
            color = color,
        )
    }
}

/** The other phone, drawn as the laptop is. */
@Composable
private fun PhoneIllustration() {
    val screen =
        Brush.linearGradient(
            listOf(MaterialTheme.colorScheme.surfaceContainerHighest, MaterialTheme.colorScheme.primaryContainer),
        )
    Box(
        Modifier
            .padding(horizontal = 8.dp)
            .size(width = 34.dp, height = 60.dp)
            .clip(RoundedCornerShape(8.dp))
            .background(screen)
            .border(3.dp, FenpoTheme.extendedColors.deviceFrame, RoundedCornerShape(8.dp)),
    )
}

/** Laptop drawing from the design: screen with the Cam-to-Çiçek gradient and a base. */
@Composable
private fun LaptopIllustration() {
    val frame = FenpoTheme.extendedColors.deviceFrame
    val screen =
        Brush.linearGradient(
            listOf(MaterialTheme.colorScheme.surfaceContainerHighest, MaterialTheme.colorScheme.primaryContainer),
        )
    Box(modifier = Modifier.padding(horizontal = 9.dp).padding(bottom = 6.dp)) {
        Box(
            Modifier
                .size(width = 64.dp, height = 44.dp)
                .clip(RoundedCornerShape(6.dp))
                .background(screen)
                .border(3.dp, frame, RoundedCornerShape(6.dp)),
        )
        Box(
            Modifier
                .align(Alignment.BottomCenter)
                .offset(y = 6.dp)
                .size(width = 82.dp, height = 5.dp)
                .clip(RoundedCornerShape(bottomStart = 5.dp, bottomEnd = 5.dp))
                .background(frame),
        )
    }
}
