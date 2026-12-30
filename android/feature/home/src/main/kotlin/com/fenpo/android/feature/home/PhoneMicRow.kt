package com.fenpo.android.feature.home

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.selection.toggleable
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.animateSize
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.media.MicPlace
import com.fenpo.android.core.media.PhoneMicPhase
import com.fenpo.android.core.media.PhoneMicState

/** What the microphone's row can ask for. */
class PhoneMicActions(
    val onUse: (Boolean) -> Unit = {},
    val onMute: (Boolean) -> Unit = {},
    val onRaw: (Boolean) -> Unit = {},
)

/**
 * This phone as the PC's microphone: on and off, and while it is on the meter, mute, the name to pick
 * on the PC and the raw sound for music.
 *
 * @param level How loud it is now, 0 to 1; read while drawing only.
 */
@Composable
internal fun PhoneMicRow(
    mic: PhoneMicState,
    raw: Boolean,
    level: () -> Float,
    actions: PhoneMicActions,
    modifier: Modifier = Modifier,
) {
    val on = mic.phase == PhoneMicPhase.STARTING || mic.phase == PhoneMicPhase.ON
    Column(modifier.animateSize()) {
        FenpoListRow(
            title = stringResource(R.string.pc_mic),
            supporting = stringResource(summary(mic)),
            leading = { IconTile(FenpoIcons.Microphone) },
            trailing = { Switch(checked = on, onCheckedChange = null) },
            modifier = Modifier.toggleable(value = on, role = Role.Switch, onValueChange = actions.onUse),
        )
        if (mic.phase == PhoneMicPhase.ON) {
            Row(
                modifier = Modifier.padding(start = 16.dp, end = 16.dp, bottom = 8.dp),
                horizontalArrangement = Arrangement.spacedBy(16.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Meter(level, Modifier.weight(1f))
                FilledTonalButton(onClick = { actions.onMute(!mic.muted) }) {
                    Text(stringResource(if (mic.muted) R.string.pc_mic_unmute else R.string.pc_mic_mute))
                }
            }
            mic.place?.let { Place(it) }
            FenpoListRow(
                title = stringResource(R.string.pc_mic_raw),
                supporting = stringResource(R.string.pc_mic_raw_summary),
                trailing = { Switch(checked = raw, onCheckedChange = null) },
                modifier = Modifier.toggleable(value = raw, role = Role.Switch, onValueChange = actions.onRaw),
            )
        }
    }
}

private fun summary(mic: PhoneMicState): Int =
    when (mic.phase) {
        PhoneMicPhase.OFF -> {
            R.string.pc_mic_off
        }

        PhoneMicPhase.STARTING -> {
            R.string.pc_mic_starting
        }

        PhoneMicPhase.NOT_ALLOWED -> {
            R.string.pc_mic_not_allowed
        }

        PhoneMicPhase.FAILED -> {
            R.string.pc_mic_failed
        }

        PhoneMicPhase.ON -> {
            when {
                mic.inCall -> R.string.pc_mic_in_call
                mic.muted -> R.string.pc_mic_muted
                else -> R.string.pc_mic_on
            }
        }
    }

/** Where the PC plays it: the name to pick there, or that no app there can hear it yet. */
@Composable
private fun Place(place: MicPlace) {
    val name = place.microphone
    if (name == null) {
        NoteBox(
            text = stringResource(R.string.pc_mic_no_cable),
            icon = FenpoIcons.Info,
            modifier = Modifier.padding(start = 16.dp, end = 16.dp, bottom = 8.dp),
            emphasized = false,
        )
    } else {
        Text(
            text =
                if (name.isEmpty()) {
                    stringResource(R.string.pc_mic_pick_fenpo)
                } else {
                    stringResource(R.string.pc_mic_pick, name)
                },
            modifier = Modifier.padding(start = 16.dp, end = 16.dp, bottom = 8.dp),
            style = MaterialTheme.typography.bodyMedium,
            color = MaterialTheme.colorScheme.onSurfaceVariant,
        )
    }
}

/** A bar as long as the sound is loud. The row's words say the rest to a screen reader. */
@Composable
private fun Meter(
    level: () -> Float,
    modifier: Modifier = Modifier,
) {
    val ground = MaterialTheme.colorScheme.surfaceContainerHighest
    val bar = MaterialTheme.colorScheme.primary
    Canvas(modifier.fillMaxWidth().height(10.dp).clearAndSetSemantics {}) {
        val round = CornerRadius(size.height / 2)
        drawRoundRect(ground, cornerRadius = round)
        val loud = level().coerceIn(0f, 1f)
        if (loud > 0f) {
            drawRoundRect(bar, size = Size(maxOf(size.width * loud, size.height), size.height), cornerRadius = round)
        }
    }
}
