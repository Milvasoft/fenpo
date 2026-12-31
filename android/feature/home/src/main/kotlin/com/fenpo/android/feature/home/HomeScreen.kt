package com.fenpo.android.feature.home

import android.widget.Toast
import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.fenpo.android.core.connection.clipboard.ClipboardSendActivity
import com.fenpo.android.core.data.settings.HomeSection
import com.fenpo.android.core.data.settings.QuickAction
import com.fenpo.android.core.designsystem.component.BottomBarSpacer
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoColumns
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoRootTopBar
import com.fenpo.android.core.designsystem.component.FileTypeBadge
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.PcChoice
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.component.animateSize
import com.fenpo.android.core.designsystem.component.appear
import com.fenpo.android.core.designsystem.component.rememberPcChange
import com.fenpo.android.core.designsystem.format.relativeTime
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import kotlinx.coroutines.launch
import java.time.Instant
import java.util.Locale

/** Home tab with its view model. */
@Composable
fun HomeRoute(
    onPair: () -> Unit,
    onOpenNotificationSettings: () -> Unit,
    modifier: Modifier = Modifier,
    onOpenCamera: () -> Unit = {},
    onOpenPhotos: () -> Unit = {},
    onOpenTransfer: (String) -> Unit = {},
    onOpenPermissions: () -> Unit = {},
    onOpenNews: () -> Unit = {},
    onFinishPairing: () -> Unit = {},
    viewModel: HomeViewModel = hiltViewModel(),
) {
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val scope = rememberCoroutineScope()
    LifecycleResumeEffect(Unit) {
        viewModel.refresh()
        onPauseOrDispose {}
    }
    HomeScreen(
        state = state,
        onPair = onPair,
        onOpenNotificationSettings = onOpenNotificationSettings,
        modifier = modifier,
        onOpenTransfer = onOpenTransfer,
        onOpenPermissions = onOpenPermissions,
        onConnect = viewModel::connectNow,
        onUsePc = rememberPcChange(state.transferring, viewModel::usePc),
        onWake = {
            scope.launch {
                Toast.makeText(context, wakeMessage(viewModel.wake()), Toast.LENGTH_LONG).show()
            }
        },
        onSkipPermissions = viewModel::skipMissingPermissions,
        onOpenNews = onOpenNews,
        onCloseNews = viewModel::closeNews,
        onFinishPairing = onFinishPairing,
        onQuickAction = { action ->
            when (action) {
                QuickAction.SEND_CLIPBOARD -> {
                    context.startActivity(ClipboardSendActivity.intent(context))
                }

                QuickAction.PASTE_FROM_PC -> {
                    scope.launch {
                        viewModel.requestPcClipboard()?.let { problem ->
                            Toast.makeText(context, problem, Toast.LENGTH_SHORT).show()
                        }
                    }
                }

                QuickAction.SEND_PHOTOS -> {
                    onOpenPhotos()
                }

                QuickAction.CAMERA -> {
                    onOpenCamera()
                }
            }
        },
    )
}

/**
 * Home screen (design: "Ana ekran"): the PC card, then the quick actions, the notification
 * mirroring row and recent transfers in the order the user gave them (Settings > Home screen).
 */
@Composable
fun HomeScreen(
    state: HomeUiState,
    onPair: () -> Unit,
    onOpenNotificationSettings: () -> Unit,
    modifier: Modifier = Modifier,
    onQuickAction: (QuickAction) -> Unit = {},
    onOpenTransfer: (String) -> Unit = {},
    onOpenPermissions: () -> Unit = {},
    onConnect: () -> Unit = {},
    onWake: () -> Unit = {},
    onUsePc: (PcChoice) -> Unit = {},
    onSkipPermissions: () -> Unit = {},
    onOpenNews: () -> Unit = {},
    onCloseNews: () -> Unit = {},
    onFinishPairing: () -> Unit = {},
) {
    Column(
        modifier =
            modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState()),
    ) {
        FenpoRootTopBar(title = stringResource(R.string.home_title)) {
            IconButton(onClick = onPair) {
                Icon(painterResource(FenpoIcons.Plus), contentDescription = stringResource(R.string.home_add_pc))
            }
        }
        if (!state.ready) return@Column
        FenpoColumns { wide ->
            // In a wide window what to do is on the left, what went on is on the right.
            val sections = state.layout.shownSections.filter { it.hasContent(state) }
            val side = if (wide) sections.filter { it != HomeSection.QUICK_ACTIONS } else emptyList()
            val first: @Composable () -> Unit = {
                PcPart(
                    state = state,
                    onPair = onPair,
                    onOpenPermissions = onOpenPermissions,
                    onConnect = onConnect,
                    onWake = onWake,
                    onUsePc = onUsePc,
                    onSkipPermissions = onSkipPermissions,
                    onOpenNews = onOpenNews,
                    onCloseNews = onCloseNews,
                    onFinishPairing = onFinishPairing,
                )
                Sections(sections - side.toSet(), state, onQuickAction, onOpenNotificationSettings, onOpenTransfer)
            }
            val second: (@Composable () -> Unit)? =
                if (side.isEmpty()) {
                    null
                } else {
                    {
                        Sections(side, state, onQuickAction, onOpenNotificationSettings, onOpenTransfer, top = true)
                    }
                }
            first to second
        }
        BottomBarSpacer()
    }
}

/** The PC card, or how to pair, and one reminder. */
@Composable
private fun PcPart(
    state: HomeUiState,
    onPair: () -> Unit,
    onOpenPermissions: () -> Unit,
    onConnect: () -> Unit,
    onWake: () -> Unit,
    onUsePc: (PcChoice) -> Unit,
    onSkipPermissions: () -> Unit,
    onOpenNews: () -> Unit,
    onCloseNews: () -> Unit,
    onFinishPairing: () -> Unit,
) {
    Column(
        modifier =
            Modifier
                .appear(0)
                .padding(horizontal = 16.dp)
                // The chips, "Connect now" and the reminders come and go with the connection.
                .animateSize(),
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        if (state.pc != null) {
            PcCard(
                state.pc,
                onPair = onPair,
                onOpenPermissions = onOpenPermissions,
                onConnect = onConnect,
                onWake = onWake,
                pcs = state.pcs,
                onUsePc = onUsePc,
                onFinishPairing = onFinishPairing,
            )
            if (state.missingPermissions > 0) {
                ReminderCard(
                    text =
                        pluralStringResource(
                            R.plurals.permissions_reminder,
                            state.missingPermissions,
                            state.missingPermissions,
                        ),
                    open = stringResource(R.string.problem_open_permissions),
                    close = stringResource(R.string.permissions_reminder_skip),
                    onOpen = onOpenPermissions,
                    onClose = onSkipPermissions,
                )
            } else if (state.hasNews) {
                ReminderCard(
                    text = stringResource(R.string.news_text),
                    open = stringResource(R.string.news_open),
                    close = stringResource(R.string.news_close),
                    onOpen = onOpenNews,
                    onClose = onCloseNews,
                )
            }
        } else {
            NotPairedCard(onPair = onPair)
        }
    }
}

private fun HomeSection.hasContent(state: HomeUiState): Boolean =
    when (this) {
        HomeSection.QUICK_ACTIONS -> true
        HomeSection.NOTIFICATIONS -> state.mirroring != null && state.pc?.phone != true
        HomeSection.RECENT_TRANSFERS -> state.transfers.isNotEmpty()
    }

/** [top]: they begin a column of their own. */
@Composable
private fun Sections(
    sections: List<HomeSection>,
    state: HomeUiState,
    onQuickAction: (QuickAction) -> Unit,
    onOpenNotificationSettings: () -> Unit,
    onOpenTransfer: (String) -> Unit,
    top: Boolean = false,
) {
    var afterTransfers = false
    sections.forEachIndexed { index, section ->
        // The transfers have a heading; what comes after them stands apart, so it does not look like one of them.
        val above =
            if (afterTransfers) {
                22.dp
            } else if (top && index == 0) {
                0.dp
            } else {
                8.dp
            }
        val place = Modifier.appear(index + 1).padding(start = 16.dp, end = 16.dp, top = above)
        when (section) {
            HomeSection.QUICK_ACTIONS -> {
                QuickActions(state = state, onQuickAction = onQuickAction, modifier = place)
            }

            HomeSection.NOTIFICATIONS -> {
                if (state.mirroring != null && state.pc?.phone != true) {
                    MirroringRow(
                        summary = state.mirroring,
                        now = state.now,
                        onClick = onOpenNotificationSettings,
                        modifier = place,
                    )
                }
            }

            HomeSection.RECENT_TRANSFERS -> {
                if (state.transfers.isNotEmpty()) {
                    RecentTransfers(
                        state,
                        onOpen = onOpenTransfer,
                        modifier = Modifier.appear(index + 1),
                        first = top && index == 0,
                    )
                }
            }
        }
        afterTransfers = section == HomeSection.RECENT_TRANSFERS && state.transfers.isNotEmpty()
    }
}

/** Permissions the user has neither given nor skipped, or what an update brought. */
@Composable
private fun ReminderCard(
    text: String,
    open: String,
    close: String,
    onOpen: () -> Unit,
    onClose: () -> Unit,
) {
    FenpoCard(modifier = Modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(start = 20.dp, top = 16.dp, end = 20.dp, bottom = 12.dp)) {
            Text(
                text = text,
                style = MaterialTheme.typography.bodyMedium,
            )
            Row(modifier = Modifier.padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                FilledTonalButton(onClick = onOpen) { Text(open) }
                TextButton(onClick = onClose) { Text(close) }
            }
        }
    }
}

/** Another phone gives its clipboard only when somebody sends it there, and needs no webcam. */
private val HomeUiState.shownActions: List<QuickAction>
    get() =
        layout.shownActions.filter {
            pc?.phone != true || (it != QuickAction.PASTE_FROM_PC && it != QuickAction.CAMERA)
        }

/** Two in a row, in the user's order; a last one alone takes the whole row. */
@Composable
private fun QuickActions(
    state: HomeUiState,
    onQuickAction: (QuickAction) -> Unit,
    modifier: Modifier = Modifier,
) {
    Column(modifier = modifier, verticalArrangement = Arrangement.spacedBy(8.dp)) {
        state.shownActions.chunked(2).forEach { row ->
            Row(modifier = Modifier.height(IntrinsicSize.Min), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                row.forEach { action ->
                    QuickActionTile(
                        action = action,
                        summary = state.summaryOf(action),
                        onClick = { onQuickAction(action) },
                        modifier = Modifier.weight(1f),
                    )
                }
            }
        }
    }
}

@Composable
private fun HomeUiState.summaryOf(action: QuickAction): String =
    when (action) {
        QuickAction.SEND_CLIPBOARD -> {
            phoneClipboardPreview?.let { "“$it…”" } ?: stringResource(R.string.action_send_clipboard_empty)
        }

        QuickAction.PASTE_FROM_PC -> {
            pcClipboardPreview ?: stringResource(R.string.action_paste_from_pc_empty)
        }

        QuickAction.SEND_PHOTOS -> {
            if (recentPhotoCount > 0) {
                pluralStringResource(R.plurals.action_send_photos_ready, recentPhotoCount, recentPhotoCount)
            } else {
                stringResource(R.string.action_send_photos_empty)
            }
        }

        QuickAction.CAMERA -> {
            stringResource(R.string.action_camera_summary)
        }
    }

@get:DrawableRes
internal val QuickAction.icon: Int
    get() =
        when (this) {
            QuickAction.SEND_CLIPBOARD -> FenpoIcons.Clipboard
            QuickAction.PASTE_FROM_PC -> FenpoIcons.Paste
            QuickAction.SEND_PHOTOS -> FenpoIcons.Photo
            QuickAction.CAMERA -> FenpoIcons.Camera
        }

@get:StringRes
internal val QuickAction.title: Int
    get() =
        when (this) {
            QuickAction.SEND_CLIPBOARD -> R.string.action_send_clipboard
            QuickAction.PASTE_FROM_PC -> R.string.action_paste_from_pc
            QuickAction.SEND_PHOTOS -> R.string.action_send_photos
            QuickAction.CAMERA -> R.string.action_camera
        }

@Composable
private fun QuickActionTile(
    action: QuickAction,
    summary: String,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    FenpoCard(
        // At least the design's 104 dp, taller when the font is (Samsung's is): device test, 16 October.
        modifier = modifier.heightIn(min = 104.dp).fillMaxHeight(),
        onClick = onClick,
    ) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
            IconTile(action.icon)
            Column {
                Text(text = stringResource(action.title), style = MaterialTheme.typography.titleMedium)
                Text(
                    text = summary,
                    style = MaterialTheme.typography.bodySmall,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
            }
        }
    }
}

@Composable
private fun MirroringRow(
    summary: MirroringSummary,
    now: Instant,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val apps = pluralStringResource(R.plurals.mirroring_apps, summary.appCount, summary.appCount)
    val text =
        if (summary.lastSender != null && summary.lastAt != null) {
            stringResource(R.string.mirroring_apps_last, apps, summary.lastSender, relativeTime(summary.lastAt, now))
        } else {
            apps
        }
    FenpoCard(modifier = modifier.fillMaxWidth(), onClick = onClick) {
        Row(
            modifier = Modifier.padding(horizontal = 16.dp, vertical = 14.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            IconTile(FenpoIcons.Bell)
            Column(modifier = Modifier.weight(1f)) {
                Text(text = stringResource(R.string.mirroring_title), style = MaterialTheme.typography.titleMedium)
                Text(
                    text = text,
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
            Icon(
                painterResource(FenpoIcons.Chevron),
                contentDescription = null,
                tint = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        }
    }
}

@Composable
private fun RecentTransfers(
    state: HomeUiState,
    onOpen: (String) -> Unit,
    modifier: Modifier = Modifier,
    first: Boolean = false,
) {
    Column(modifier) {
        SectionLabel(stringResource(R.string.recent_transfers), first = first)
        FenpoCard(modifier = Modifier.padding(horizontal = 16.dp)) {
            state.transfers.forEachIndexed { index, item ->
                if (index > 0) RowDivider()
                TransferRow(item = item, state = state, onOpen = onOpen)
            }
        }
    }
}

@Composable
private fun TransferRow(
    item: TransferItem,
    state: HomeUiState,
    onOpen: (String) -> Unit,
) {
    val extension =
        item.fileName
            .substringAfterLast('.', "")
            .uppercase(Locale.ROOT)
            .take(4)
    val isImage = extension in setOf("JPG", "JPEG", "PNG", "HEIC", "WEBP", "GIF")
    val colors = MaterialTheme.colorScheme
    val detail =
        if (item.incoming) {
            relativeTime(item.at, state.now)
        } else {
            item.folder
                ?: relativeTime(item.at, state.now)
        }
    FenpoListRow(
        title = item.fileName,
        supporting =
            item.phone?.let {
                stringResource(
                    if (item.incoming) R.string.transfer_from_phone else R.string.transfer_to_phone,
                    it,
                    detail,
                )
            } ?: stringResource(if (item.incoming) R.string.transfer_from_pc else R.string.transfer_to_pc, detail),
        leading = {
            FileTypeBadge(
                label = extension,
                containerColor = if (isImage) colors.tertiaryContainer else colors.primaryContainer,
                contentColor = if (isImage) colors.onTertiaryContainer else colors.onPrimaryContainer,
            )
        },
        trailing = {
            Icon(
                painterResource(FenpoIcons.Chevron),
                contentDescription = null,
                tint = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        },
        modifier = Modifier.clickable { onOpen(item.id) },
    )
}
