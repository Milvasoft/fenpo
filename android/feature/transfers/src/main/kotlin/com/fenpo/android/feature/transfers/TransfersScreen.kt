package com.fenpo.android.feature.transfers

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.LinearProgressIndicator
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.ProgressIndicatorDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.fenpo.android.core.connection.transfer.ActiveTransfer
import com.fenpo.android.core.data.transfer.TransferOutcome
import com.fenpo.android.core.data.transfer.TransferRecord
import com.fenpo.android.core.designsystem.component.BottomBarSpacer
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoRootTopBar
import com.fenpo.android.core.designsystem.component.FileTypeBadge
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.component.animateSize
import com.fenpo.android.core.designsystem.component.appear
import com.fenpo.android.core.designsystem.component.rememberOpenRow
import com.fenpo.android.core.designsystem.format.relativeTime
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import java.time.Instant
import java.util.Locale

/** Transfers tab with its view model. */
@Composable
fun TransfersRoute(
    onOpenTransfer: (String) -> Unit,
    modifier: Modifier = Modifier,
    viewModel: TransfersViewModel = hiltViewModel(),
) {
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    TransfersScreen(
        state = state,
        modifier = modifier,
        onCancel = viewModel::cancel,
        onPause = viewModel::pause,
        onOpen = onOpenTransfer,
    )
}

/**
 * Transfers tab. The design does not detail this screen; it uses the rows of "Recent transfers" on
 * the home screen: transfers in progress with their bar and "Cancel", then the history. Every row
 * opens the transfer's screen ([TransferDetailScreen]), so none looks tappable without doing anything.
 */
@Composable
fun TransfersScreen(
    modifier: Modifier = Modifier,
    state: TransfersUiState = TransfersUiState(),
    onCancel: (String) -> Unit = {},
    onPause: (String, Boolean) -> Unit = { _, _ -> },
    onOpen: (String) -> Unit = {},
) {
    val row = rememberOpenRow()
    val open: (String) -> Unit = {
        row.choose(it)
        onOpen(it)
    }
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoRootTopBar(title = stringResource(R.string.transfers_title))
        if (!state.ready) return@Column
        if (state.active.isEmpty() && state.history.isEmpty()) {
            EmptyCard()
            return@Column
        }
        if (state.active.isNotEmpty()) {
            SectionLabel(stringResource(R.string.transfers_now), modifier = Modifier.appear(0))
            FenpoCard(modifier = Modifier.appear(0).padding(horizontal = 16.dp).animateSize()) {
                state.active.forEachIndexed { index, transfer ->
                    if (index > 0) RowDivider()
                    ActiveRow(transfer, onCancel, onPause, open, selected = row.isOpen(transfer.id))
                }
            }
        }
        if (state.history.isNotEmpty()) {
            SectionLabel(stringResource(R.string.transfers_history), modifier = Modifier.appear(1))
            FenpoCard(modifier = Modifier.appear(1).padding(horizontal = 16.dp).animateSize()) {
                state.history.forEachIndexed { index, record ->
                    if (index > 0) RowDivider()
                    HistoryRow(record, state.now, open, selected = row.isOpen(record.id))
                }
            }
        }
        BottomBarSpacer()
    }
}

@Composable
private fun EmptyCard() {
    FenpoCard(modifier = Modifier.appear(0).padding(horizontal = 16.dp).fillMaxWidth()) {
        Column(modifier = Modifier.padding(20.dp)) {
            Text(stringResource(R.string.transfers_empty_title), style = MaterialTheme.typography.titleMedium)
            Text(
                text = stringResource(R.string.transfers_empty_body),
                modifier = Modifier.padding(top = 8.dp),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun ActiveRow(
    transfer: ActiveTransfer,
    onCancel: (String) -> Unit,
    onPause: (String, Boolean) -> Unit,
    onOpen: (String) -> Unit,
    selected: Boolean,
) {
    val phone = transfer.phone
    Column(modifier = Modifier.clickable { onOpen(transfer.id) }, verticalArrangement = Arrangement.spacedBy(4.dp)) {
        FenpoListRow(
            title = transfer.fileName,
            titleLines = 1,
            supporting =
                withCount(
                    stringResource(
                        when {
                            transfer.paused -> R.string.transfers_paused
                            transfer.waiting && phone != null -> R.string.transfers_waiting_phone
                            transfer.waiting -> R.string.transfers_waiting
                            transfer.incoming && phone != null -> R.string.transfers_receiving_phone
                            transfer.incoming -> R.string.transfers_receiving
                            phone != null -> R.string.transfers_sending_phone
                            else -> R.string.transfers_sending
                        },
                        phone.orEmpty(),
                    ),
                    transfer.fileCount,
                ),
            selected = selected,
            leading = { TransferBadge(transfer.fileName) },
            trailing = {
                if (transfer.canPause) {
                    IconButton(onClick = { onPause(transfer.id, !transfer.paused) }) {
                        Icon(
                            painterResource(if (transfer.paused) FenpoIcons.Play else FenpoIcons.Pause),
                            stringResource(
                                if (transfer.paused) R.string.transfers_continue else R.string.transfers_pause,
                            ),
                        )
                    }
                }
                TextButton(onClick = { onCancel(transfer.id) }) { Text(stringResource(R.string.transfers_cancel)) }
            },
        )
        TransferProgress(transfer, Modifier.padding(start = 16.dp, end = 16.dp, bottom = 12.dp))
    }
}

/** How far [transfer] is; the bar glides from one report to the next. */
@Composable
internal fun TransferProgress(
    transfer: ActiveTransfer,
    modifier: Modifier = Modifier,
) {
    val fraction by animateFloatAsState(
        targetValue = if (transfer.totalBytes > 0) transfer.bytesDone.toFloat() / transfer.totalBytes else 0f,
        animationSpec = ProgressIndicatorDefaults.ProgressAnimationSpec,
        label = "progress",
    )
    LinearProgressIndicator(progress = { fraction }, modifier = modifier.fillMaxWidth())
}

@Composable
private fun HistoryRow(
    record: TransferRecord,
    now: Instant,
    onOpen: (String) -> Unit,
    selected: Boolean,
) {
    val time = relativeTime(record.at, now)
    val phone = record.phone
    val supporting =
        when {
            phone != null && record.outcome == TransferOutcome.COMPLETED -> {
                stringResource(
                    if (record.incoming) R.string.transfers_from_phone else R.string.transfers_to_phone,
                    phone,
                    time,
                )
            }

            phone != null && record.outcome == TransferOutcome.DECLINED -> {
                stringResource(R.string.transfers_declined_phone, phone, time)
            }

            record.outcome == TransferOutcome.COMPLETED -> {
                stringResource(if (record.incoming) R.string.transfers_from_pc else R.string.transfers_to_pc, time)
            }

            record.outcome == TransferOutcome.DECLINED -> {
                stringResource(R.string.transfers_declined, time)
            }

            record.outcome == TransferOutcome.CANCELLED -> {
                stringResource(R.string.transfers_cancelled, time)
            }

            else -> {
                stringResource(R.string.transfers_failed, time)
            }
        }
    FenpoListRow(
        title = record.fileName,
        titleLines = 1,
        supporting = withCount(supporting, record.fileCount),
        selected = selected,
        leading = { TransferBadge(record.fileName) },
        trailing = { Chevron() },
        modifier = Modifier.clickable { onOpen(record.id) },
    )
}

/** [status], plus the file count when there are several: "Sent to the PC · 12 files". */
@Composable
private fun withCount(
    status: String,
    count: Int,
): String =
    if (count == 1) {
        status
    } else {
        stringResource(
            R.string.transfers_with_count,
            status,
            pluralStringResource(R.plurals.transfers_count, count, count),
        )
    }

/** The chevron of a row that opens another screen. */
@Composable
internal fun Chevron() {
    Icon(
        painterResource(FenpoIcons.Chevron),
        contentDescription = null,
        tint = MaterialTheme.colorScheme.onSurfaceVariant,
    )
}

/** The file type badge of a transfer row. */
@Composable
internal fun TransferBadge(fileName: String) {
    val extension =
        fileName
            .substringAfterLast('.', "")
            .uppercase(Locale.ROOT)
            .take(4)
    val isImage = extension in setOf("JPG", "JPEG", "PNG", "HEIC", "WEBP", "GIF")
    val colors = MaterialTheme.colorScheme
    FileTypeBadge(
        label = extension,
        containerColor = if (isImage) colors.tertiaryContainer else colors.primaryContainer,
        contentColor = if (isImage) colors.onTertiaryContainer else colors.onPrimaryContainer,
    )
}
