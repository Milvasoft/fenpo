package com.fenpo.android.feature.home

import android.widget.Toast
import androidx.annotation.DrawableRes
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.fenpo.android.core.connection.VersionGap
import com.fenpo.android.core.connection.clipboard.ClipboardSendActivity
import com.fenpo.android.core.connection.openitem.PcPage
import com.fenpo.android.core.connection.pcload.PcLoadState
import com.fenpo.android.core.designsystem.component.BottomBarSpacer
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoColumns
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoRootTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.NoteBox
import com.fenpo.android.core.designsystem.component.PcChoice
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.component.animateSize
import com.fenpo.android.core.designsystem.component.appear
import com.fenpo.android.core.designsystem.component.rememberPcChange
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.media.PcSoundState
import com.fenpo.protocol.v1.MediaAction
import com.fenpo.protocol.v1.MediaState
import kotlinx.coroutines.launch
import com.fenpo.android.core.connection.R as ConnectionR

/** PC tab with its view models. */
@Composable
fun PcRoute(
    onPair: () -> Unit,
    modifier: Modifier = Modifier,
    onOpenTouchpad: () -> Unit = {},
    onOpenPcScreen: (phone: Boolean) -> Unit = {},
    onOpenSecondScreen: () -> Unit = {},
    onOpenPresenter: () -> Unit = {},
    onOpenPad: () -> Unit = {},
    onOpenPermissions: () -> Unit = {},
    onOpenCommands: () -> Unit = {},
    onOpenNotes: () -> Unit = {},
    onFinishPairing: () -> Unit = {},
    viewModel: HomeViewModel = hiltViewModel(),
    pcViewModel: PcViewModel = hiltViewModel(),
) {
    val state by viewModel.uiState.collectAsStateWithLifecycle()
    val tab by pcViewModel.state.collectAsStateWithLifecycle()
    // Only while this tab is on the screen; the PC measures as long as it is collected.
    val load by pcViewModel.load.collectAsStateWithLifecycle()
    val page by pcViewModel.page.collectAsStateWithLifecycle()
    LifecycleResumeEffect(pcViewModel) {
        pcViewModel.look(true)
        onPauseOrDispose { pcViewModel.look(false) }
    }
    val micLevel = pcViewModel.micLevel.collectAsStateWithLifecycle()
    val context = LocalContext.current
    val scope = rememberCoroutineScope()

    fun run(
        done: Int,
        action: suspend () -> PcActionResult,
    ) {
        scope.launch {
            val message =
                when (action()) {
                    PcActionResult.DONE -> done
                    PcActionResult.NOT_CONNECTED -> ConnectionR.string.pc_not_connected
                    PcActionResult.UNSUPPORTED -> ConnectionR.string.pc_update_needed
                }
            if (message != 0) Toast.makeText(context, message, Toast.LENGTH_SHORT).show()
        }
    }
    PcScreen(
        pc = state.pc,
        ready = state.ready,
        pcs = state.pcs,
        onUsePc = rememberPcChange(state.transferring, viewModel::usePc),
        tab = tab,
        load = load,
        page = page,
        onOpenPage = {
            if (!context.openPage(it)) Toast.makeText(context, R.string.pc_page_no_browser, Toast.LENGTH_SHORT).show()
        },
        onPair = onPair,
        onRing = { run(R.string.pc_ringing) { pcViewModel.ring() } },
        onLock = { run(ConnectionR.string.lock_pc_sent) { pcViewModel.lock() } },
        onSendClipboard = { context.startActivity(ClipboardSendActivity.intent(context)) },
        onMedia = { action -> run(0) { pcViewModel.media(action) } },
        onVolume = { up -> run(0) { pcViewModel.volume(up) } },
        onSound = pcViewModel::setSound,
        micLevel = { micLevel.value },
        micActions = pcViewModel.micActions,
        onOpenTouchpad = onOpenTouchpad,
        onOpenPcScreen = { onOpenPcScreen(state.pc?.phone == true) },
        onOpenSecondScreen = onOpenSecondScreen,
        onOpenPresenter = onOpenPresenter,
        onOpenPad = onOpenPad,
        onOpenPermissions = onOpenPermissions,
        onConnect = viewModel::connectNow,
        onWake = {
            scope.launch {
                Toast.makeText(context, wakeMessage(viewModel.wake()), Toast.LENGTH_LONG).show()
            }
        },
        onOpenCommands = onOpenCommands,
        onOpenNotes = onOpenNotes,
        onDisconnect = viewModel::disconnect,
        onFinishPairing = onFinishPairing,
        modifier = modifier,
    )
}

/**
 * PC tab. The design does not detail it; it uses the home screen's card and rows: the PC card,
 * what the PC plays when it says so, and what the phone can ask of the PC.
 */
@Composable
fun PcScreen(
    pc: PcCardState?,
    onPair: () -> Unit,
    modifier: Modifier = Modifier,
    ready: Boolean = true,
    pcs: List<PcChoice> = emptyList(),
    onUsePc: (PcChoice) -> Unit = {},
    tab: PcTabState = PcTabState(),
    load: PcLoadState? = null,
    page: PcPage? = null,
    onOpenPage: (PcPage) -> Unit = {},
    onRing: () -> Unit = {},
    onLock: () -> Unit = {},
    onSendClipboard: () -> Unit = {},
    onMedia: (MediaAction) -> Unit = {},
    onVolume: (Boolean) -> Unit = {},
    onSound: (Boolean) -> Unit = {},
    micLevel: () -> Float = { 0f },
    micActions: PhoneMicActions = PhoneMicActions(),
    onOpenTouchpad: () -> Unit = {},
    onOpenPcScreen: () -> Unit = {},
    onOpenSecondScreen: () -> Unit = {},
    onOpenPresenter: () -> Unit = {},
    onOpenPad: () -> Unit = {},
    onOpenPermissions: () -> Unit = {},
    onConnect: () -> Unit = {},
    onWake: () -> Unit = {},
    onOpenCommands: () -> Unit = {},
    onOpenNotes: () -> Unit = {},
    onDisconnect: () -> Unit = {},
    onFinishPairing: () -> Unit = {},
) {
    Column(modifier = modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        FenpoRootTopBar(title = stringResource(if (pc?.phone == true) R.string.phone_title else R.string.pc_title))
        if (!ready) return@Column
        FenpoColumns { wide ->
            val first: @Composable () -> Unit = {
                Column(modifier = Modifier.appear(0).padding(horizontal = 16.dp).animateSize()) {
                    if (pc != null) {
                        PcCard(
                            pc,
                            onPair = onPair,
                            onOpenPermissions = onOpenPermissions,
                            onConnect = onConnect,
                            onWake = onWake,
                            pcs = pcs,
                            onUsePc = onUsePc,
                            onFinishPairing = onFinishPairing,
                        )
                    } else {
                        NotPairedCard(onPair = onPair)
                    }
                }
                if (pc != null) {
                    val gap =
                        when (pc.versionGap) {
                            VersionGap.NONE -> null
                            VersionGap.PC_OLDER -> R.string.pc_older
                            VersionGap.PHONE_OLDER -> R.string.phone_older
                        }
                    if (gap != null) {
                        NoteBox(
                            text = stringResource(gap),
                            icon = FenpoIcons.Info,
                            modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 8.dp),
                            emphasized = false,
                        )
                    }
                    // Always here, also while the PC does not allow it: the page behind it asks, or says what to do.
                    RemoteCard(
                        access = tab.screen,
                        phone = pc.phone,
                        extra = tab.extra,
                        onOpen = onOpenPcScreen,
                        onOpenSecond = onOpenSecondScreen,
                        modifier = Modifier.appear(1).padding(start = 16.dp, end = 16.dp, top = 8.dp),
                    )
                    // What happens at once; what opens a page of its own is in the list.
                    Row(
                        modifier =
                            Modifier
                                .appear(1)
                                .padding(start = 16.dp, end = 16.dp, top = 8.dp)
                                .height(IntrinsicSize.Min),
                        horizontalArrangement = Arrangement.spacedBy(8.dp),
                    ) {
                        val even = Modifier.weight(1f).fillMaxHeight()
                        if (!pc.phone) {
                            NowTile(FenpoIcons.Bell, R.string.pc_ring, onRing, even)
                            NowTile(FenpoIcons.Lock, R.string.pc_lock, onLock, even)
                        }
                        NowTile(FenpoIcons.Clipboard, R.string.action_send_clipboard, onSendClipboard, even)
                    }
                    var lastPage by remember { mutableStateOf(page) }
                    LaunchedEffect(page) { page?.let { lastPage = it } }
                    AnimatedVisibility(visible = page != null) {
                        (page ?: lastPage)?.let {
                            Column(Modifier.appear(1)) {
                                SectionLabel(stringResource(R.string.pc_page))
                                PcPageCard(it, onOpen = { onOpenPage(it) }, Modifier.padding(horizontal = 16.dp))
                            }
                        }
                    }
                    // Kept while the card folds away after the PC has stopped playing.
                    var lastMedia by remember { mutableStateOf(tab.media) }
                    LaunchedEffect(tab.media) { tab.media?.let { lastMedia = it } }
                    AnimatedVisibility(visible = tab.media != null) {
                        (tab.media ?: lastMedia)?.let { media ->
                            Column(Modifier.appear(1)) {
                                SectionLabel(stringResource(R.string.pc_now_playing))
                                NowPlaying(media, onMedia, onVolume, Modifier.padding(horizontal = 16.dp))
                            }
                        }
                    }
                    var lastSound by remember { mutableStateOf(tab.sound) }
                    LaunchedEffect(tab.sound) { tab.sound?.let { lastSound = it } }
                    var lastMic by remember { mutableStateOf(tab.mic) }
                    LaunchedEffect(tab.mic) { tab.mic?.let { lastMic = it } }
                    AnimatedVisibility(visible = tab.sound != null || tab.mic != null) {
                        Column(Modifier.appear(1)) {
                            SectionLabel(stringResource(R.string.pc_here))
                            FenpoCard(modifier = Modifier.padding(horizontal = 16.dp)) {
                                val sound = tab.sound ?: lastSound
                                sound?.let { SoundRow(it, onSound) }
                                (tab.mic ?: lastMic)?.let { mic ->
                                    if (sound != null) RowDivider()
                                    PhoneMicRow(mic, tab.rawMic, micLevel, micActions)
                                }
                            }
                        }
                    }
                }
            }
            val second: (@Composable () -> Unit)? =
                if (pc == null || (pc.phone && !pc.connected)) {
                    null
                } else {
                    {
                        SectionLabel(
                            stringResource(if (pc.phone) R.string.phone_actions else R.string.pc_actions),
                            modifier = Modifier.appear(2),
                            first = wide,
                        )
                        FenpoCard(modifier = Modifier.appear(2).padding(horizontal = 16.dp)) {
                            if (!pc.phone) {
                                PcPages(
                                    tab,
                                    onOpenTouchpad,
                                    onOpenPresenter,
                                    onOpenPad,
                                    onOpenCommands,
                                    onOpenNotes,
                                )
                            }
                            if (pc.connected) {
                                if (!pc.phone) RowDivider()
                                ActionRow(
                                    FenpoIcons.Pause,
                                    R.string.pc_disconnect,
                                    R.string.pc_disconnect_summary,
                                    onClick = onDisconnect,
                                )
                            }
                        }
                        var lastLoad by remember { mutableStateOf(load) }
                        LaunchedEffect(load) { load?.let { lastLoad = it } }
                        AnimatedVisibility(visible = load != null) {
                            (load ?: lastLoad)?.let {
                                Column {
                                    SectionLabel(stringResource(R.string.pc_load_title))
                                    PcLoadCard(it, Modifier.padding(horizontal = 16.dp))
                                    Text(
                                        text = uptimeText(it.uptimeMinutes),
                                        modifier = Modifier.padding(start = 32.dp, end = 32.dp, top = 10.dp),
                                        style = MaterialTheme.typography.bodyMedium,
                                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                                    )
                                }
                            }
                        }
                    }
                }
            if (wide || second == null) {
                first to second
            } else {
                val all: @Composable () -> Unit = {
                    first()
                    second()
                }
                all to null
            }
        }
        BottomBarSpacer()
    }
}

/** What opens a page of its own to use the PC with. */
@Composable
private fun ColumnScope.PcPages(
    tab: PcTabState,
    onOpenTouchpad: () -> Unit,
    onOpenPresenter: () -> Unit,
    onOpenPad: () -> Unit,
    onOpenCommands: () -> Unit,
    onOpenNotes: () -> Unit,
) {
    OpenRow(
        FenpoIcons.Pc,
        R.string.pc_touchpad,
        R.string.pc_touchpad_summary,
        onClick = onOpenTouchpad,
    )
    RowDivider()
    OpenRow(
        FenpoIcons.Next,
        R.string.pc_presenter,
        R.string.pc_presenter_summary,
        onClick = onOpenPresenter,
    )
    if (tab.pad) {
        RowDivider()
        OpenRow(FenpoIcons.Game, R.string.pc_pad, R.string.pc_pad_summary, onClick = onOpenPad)
    }
    RowDivider()
    OpenRow(
        FenpoIcons.Play,
        R.string.commands_title,
        R.string.commands_summary,
        onClick = onOpenCommands,
    )
    if (tab.notes) {
        RowDivider()
        OpenRow(
            FenpoIcons.Note,
            R.string.pc_notes,
            R.string.pc_notes_summary,
            onClick = onOpenNotes,
        )
    }
}

/** The PC's sound on this phone, on and off. */
@Composable
private fun SoundRow(
    sound: PcSoundState,
    onSound: (Boolean) -> Unit,
) {
    val on = sound == PcSoundState.STARTING || sound == PcSoundState.PLAYING
    val summary =
        when (sound) {
            PcSoundState.OFF -> R.string.pc_sound_off
            PcSoundState.STARTING -> R.string.pc_sound_starting
            PcSoundState.PLAYING -> R.string.pc_sound_on
            PcSoundState.FAILED -> R.string.pc_sound_failed
        }
    FenpoListRow(
        title = stringResource(R.string.pc_sound),
        supporting = stringResource(summary),
        leading = { IconTile(FenpoIcons.Speaker) },
        trailing = { Switch(checked = on, onCheckedChange = null) },
        modifier = Modifier.toggleable(value = on, role = Role.Switch, onValueChange = onSound),
    )
}

@Composable
private fun NowPlaying(
    media: MediaState,
    onMedia: (MediaAction) -> Unit,
    onVolume: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
) {
    FenpoCard(modifier = modifier.fillMaxWidth()) {
        Column(modifier = Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            Column {
                Text(
                    text = media.title.ifEmpty { media.app_name },
                    style = MaterialTheme.typography.titleMedium,
                    maxLines = 1,
                    overflow = TextOverflow.Ellipsis,
                )
                val detail =
                    listOf(
                        media.artist,
                        media.app_name,
                    ).filter { it.isNotBlank() }.distinct().joinToString(" · ")
                if (detail.isNotEmpty()) {
                    Text(
                        text = detail,
                        style = MaterialTheme.typography.bodyMedium,
                        color = MaterialTheme.colorScheme.onSurfaceVariant,
                        maxLines = 1,
                        overflow = TextOverflow.Ellipsis,
                    )
                }
            }
            Row(
                modifier = Modifier.fillMaxWidth(),
                horizontalArrangement = Arrangement.SpaceBetween,
                verticalAlignment = Alignment.CenterVertically,
            ) {
                MediaButton(FenpoIcons.VolumeDown, R.string.pc_volume_down) { onVolume(false) }
                MediaButton(FenpoIcons.Previous, R.string.pc_previous, enabled = media.can_previous) {
                    onMedia(MediaAction.MEDIA_ACTION_PREVIOUS)
                }
                MediaButton(
                    if (media.playing) FenpoIcons.Pause else FenpoIcons.Play,
                    if (media.playing) R.string.pc_pause else R.string.pc_play,
                ) { onMedia(MediaAction.MEDIA_ACTION_TOGGLE) }
                MediaButton(
                    FenpoIcons.Next,
                    R.string.pc_next,
                    enabled = media.can_next,
                ) { onMedia(MediaAction.MEDIA_ACTION_NEXT) }
                MediaButton(FenpoIcons.VolumeUp, R.string.pc_volume_up) { onVolume(true) }
            }
        }
    }
}

@Composable
private fun MediaButton(
    @DrawableRes icon: Int,
    label: Int,
    enabled: Boolean = true,
    onClick: () -> Unit,
) {
    FilledTonalIconButton(onClick = onClick, enabled = enabled) {
        Icon(painterResource(icon), contentDescription = stringResource(label))
    }
}

/** The PC's screen on this phone, what this tab is most for, and this phone as a second one. */
@Composable
private fun RemoteCard(
    access: ScreenAccess,
    phone: Boolean,
    extra: Boolean,
    onOpen: () -> Unit,
    onOpenSecond: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = MaterialTheme.colorScheme
    val usable = access == ScreenAccess.READY || access == ScreenAccess.ASK
    val summary =
        when (access) {
            ScreenAccess.READY -> if (phone) R.string.phone_screen_summary else R.string.pc_screen_summary
            ScreenAccess.ASK -> if (phone) R.string.phone_screen_ask_summary else R.string.pc_screen_ask_summary
            ScreenAccess.OFF -> R.string.pc_screen_off_summary
            ScreenAccess.NO_WIFI -> R.string.pc_screen_wifi_summary
        }
    FenpoCard(modifier = modifier.fillMaxWidth()) {
        Row(
            modifier = Modifier.clickable(onClick = onOpen).padding(horizontal = 16.dp, vertical = 18.dp),
            horizontalArrangement = Arrangement.spacedBy(16.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            IconTile(if (phone) FenpoIcons.Phone else FenpoIcons.Pc)
            Column(Modifier.weight(1f)) {
                Text(stringResource(R.string.pc_screen), style = MaterialTheme.typography.titleLarge)
                Text(
                    text = stringResource(summary),
                    style = MaterialTheme.typography.bodyMedium,
                    color = colors.onSurfaceVariant,
                )
            }
            // Filled only while a touch leads to the picture.
            Box(
                modifier =
                    Modifier
                        .size(44.dp)
                        .background(if (usable) colors.primary else colors.surfaceContainerHigh, CircleShape),
                contentAlignment = Alignment.Center,
            ) {
                Icon(
                    painterResource(FenpoIcons.Chevron),
                    contentDescription = null,
                    tint = if (usable) colors.onPrimary else colors.onSurfaceVariant,
                )
            }
        }
        if (extra) {
            RowDivider()
            OpenRow(
                FenpoIcons.Screens,
                R.string.pc_second_screen,
                R.string.pc_second_screen_summary,
                onClick = onOpenSecond,
            )
        }
    }
}

/** Something the PC does at once. */
@Composable
private fun NowTile(
    @DrawableRes icon: Int,
    title: Int,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    FenpoCard(modifier = modifier, onClick = onClick) {
        Column(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 14.dp),
            verticalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            IconTile(icon)
            Text(stringResource(title), style = MaterialTheme.typography.titleSmall)
        }
    }
}

/** A row that opens a page. */
@Composable
private fun OpenRow(
    @DrawableRes icon: Int,
    title: Int,
    summary: Int,
    onClick: () -> Unit,
) {
    FenpoListRow(
        title = stringResource(title),
        supporting = stringResource(summary),
        leading = { IconTile(icon) },
        trailing = {
            Icon(
                painterResource(FenpoIcons.Chevron),
                contentDescription = null,
                tint = MaterialTheme.colorScheme.onSurfaceVariant,
            )
        },
        modifier = Modifier.clickable(onClick = onClick),
    )
}

@Composable
private fun ActionRow(
    @DrawableRes icon: Int,
    title: Int,
    summary: Int,
    onClick: () -> Unit,
) {
    FenpoListRow(
        title = stringResource(title),
        supporting = stringResource(summary),
        leading = { IconTile(icon) },
        modifier = Modifier.clickable(onClick = onClick),
    )
}
