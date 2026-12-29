package com.fenpo.android.feature.home

import android.icu.text.DecimalFormat
import androidx.annotation.DrawableRes
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ProgressIndicatorDefaults
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalResources
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.connection.pcload.PcLoadState
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.IconTone
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.icon.FenpoIcons

/** How busy the PC is: processor, memory, drives, battery and how long it has been on. */
@Composable
internal fun PcLoadCard(
    load: PcLoadState,
    modifier: Modifier = Modifier,
) {
    val locale = LocalResources.current.configuration.locales[0]
    val numbers = DecimalFormat.getInstance(locale)

    fun size(bytes: Long): Pair<String, Int> {
        val (value, terabytes) = binarySize(bytes)
        numbers.maximumFractionDigits = if (value < 10) 1 else 0
        return numbers.format(value) to if (terabytes) R.string.pc_load_tb else R.string.pc_load_gb
    }

    @Composable
    fun sizeText(bytes: Long): String = size(bytes).let { (number, unit) -> stringResource(unit, number) }

    FenpoCard(modifier = modifier) {
        Meter(
            FenpoIcons.Gauge,
            stringResource(R.string.pc_load_processor),
            percent(load.processorPercent),
            load.processorPercent,
        )
        RowDivider()
        Meter(
            FenpoIcons.Pc,
            stringResource(R.string.pc_load_memory),
            stringResource(R.string.pc_load_of, sizeText(load.memoryUsed), sizeText(load.memoryTotal)) + " · " +
                percent(load.memoryPercent),
            load.memoryPercent,
        )
        load.drives.forEach { drive ->
            RowDivider()
            Meter(
                FenpoIcons.Folder,
                stringResource(R.string.pc_load_drive, drive.name),
                stringResource(R.string.pc_load_free, sizeText(drive.free)),
                drive.usedPercent,
            )
        }
        load.batteryPercent?.let {
            RowDivider()
            val charging = if (load.charging) stringResource(R.string.pc_load_charging) + " · " else ""
            Meter(
                FenpoIcons.Battery,
                stringResource(R.string.pc_load_battery),
                charging + percent(it),
                it,
                fullIsBad = false,
            )
        }
    }
}

@Composable
private fun percent(value: Int): String = stringResource(R.string.pc_load_percent, value)

/** For how long the PC has been on, in the two biggest units. */
@Composable
internal fun uptimeText(minutes: Long): String {
    val hours = minutes / 60
    val days = hours / 24
    return when {
        days > 0 -> stringResource(R.string.pc_load_on_days, days, hours % 24)
        hours > 0 -> stringResource(R.string.pc_load_on_hours, hours, minutes % 60)
        else -> stringResource(R.string.pc_load_on_minutes, minutes)
    }
}

/** In GB of 2^30 bytes as Windows counts, so that the numbers are those of its File Explorer; or TB. */
internal fun binarySize(bytes: Long): Pair<Double, Boolean> {
    val gigabytes = bytes / GIGABYTE
    return if (gigabytes >= TERABYTE) gigabytes / TERABYTE to true else gigabytes to false
}

@Composable
private fun Meter(
    @DrawableRes icon: Int,
    name: String,
    detail: String,
    percent: Int,
    fullIsBad: Boolean = true,
) {
    val filled by animateFloatAsState(
        targetValue = percent / 100f,
        animationSpec = ProgressIndicatorDefaults.ProgressAnimationSpec,
        label = "load",
    )
    val alarming = if (fullIsBad) percent >= NEARLY_FULL else percent <= NEARLY_EMPTY
    Row(
        modifier =
            Modifier
                .fillMaxWidth()
                .padding(horizontal = 16.dp, vertical = 12.dp)
                .semantics(mergeDescendants = true) {},
        horizontalArrangement = Arrangement.spacedBy(16.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        IconTile(icon, tone = if (icon == FenpoIcons.Pc) IconTone.PLUM else IconTone.of(icon))
        Column(modifier = Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                Text(name, style = MaterialTheme.typography.bodyLarge, modifier = Modifier.weight(1f))
                Text(
                    text = detail,
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            LinearProgressIndicator(
                progress = { filled },
                // The number next to it says the same.
                modifier = Modifier.fillMaxWidth().clearAndSetSemantics {},
                color = MaterialTheme.colorScheme.run { if (alarming) error else primary },
                drawStopIndicator = {},
            )
        }
    }
}

private const val GIGABYTE = 1024.0 * 1024 * 1024
private const val TERABYTE = 1024.0
private const val NEARLY_FULL = 95
private const val NEARLY_EMPTY = 15
