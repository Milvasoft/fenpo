package com.fenpo.android.feature.remote.pcscreen

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculateCentroid
import androidx.compose.foundation.gestures.calculateCentroidSize
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.AwaitPointerEventScope
import androidx.compose.ui.input.pointer.PointerEvent
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChange
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.feature.remote.FullScreenNotice
import com.fenpo.android.feature.remote.KeyRow
import com.fenpo.android.feature.remote.NoticeAction
import com.fenpo.android.feature.remote.R
import com.fenpo.android.feature.remote.TypingField
import com.fenpo.protocol.v1.PcKeyCode
import kotlinx.coroutines.delay
import kotlin.time.Duration.Companion.seconds

/** What touches and typing on the PC's picture do; places are parts of the picture. */
class PcScreenActions(
    val point: (Pair<Float, Float>) -> Unit = {},
    val click: () -> Unit = {},
    val rightClick: () -> Unit = {},
    val press: () -> Unit = {},
    val release: () -> Unit = {},
    val held: () -> Unit = {},
    val scroll: (Float, Float) -> Unit = { _, _ -> },
    val text: (String) -> Unit = {},
    val key: (PcKeyCode) -> Unit = {},
)

/**
 * The PC's screen with its controls, always dark. A tap clicks where it lands, a held finger clicks
 * right, or drags when it moves on; two fingers scroll or, spread, enlarge, and one moves the enlarged
 * picture. The buttons fade to a small handle.
 *
 * @param onExtra Makes the phone a screen of its own beside the PC's, or shows the PC's own again.
 * @param onArea The size of the whole view in pixels, whenever it changes; the keyboard does not count.
 * @param picture The surface the PC's picture is drawn on.
 */
@Composable
fun PcScreenView(
    state: PcScreenUiState,
    actions: PcScreenActions,
    onClose: () -> Unit,
    onMonitor: (Int) -> Unit,
    onRetry: () -> Unit,
    modifier: Modifier = Modifier,
    startWithKeyboard: Boolean = false,
    onExtra: (Boolean) -> Unit = {},
    onArea: (Int, Int) -> Unit = { _, _ -> },
    picture: @Composable (Modifier) -> Unit,
) {
    var typing by rememberSaveable { mutableStateOf(startWithKeyboard) }
    var controls by remember { mutableStateOf(true) }
    LaunchedEffect(controls, state.phase) {
        if (controls && state.phase == PcScreenPhase.SHOWING) {
            delay(CONTROLS_STAY)
            controls = false
        }
    }
    Column(
        modifier
            .fillMaxSize()
            .onSizeChanged { onArea(it.width, it.height) }
            .background(Color.Black)
            .imePadding(),
    ) {
        Box(Modifier.weight(1f).fillMaxWidth()) {
            if (state.width > 0) Picture(state, actions, picture)
            if (state.phase == PcScreenPhase.SHOWING) {
                Controls(
                    state = state,
                    shown = controls,
                    onShow = { controls = true },
                    onClose = onClose,
                    onMonitor = onMonitor,
                    onExtra = onExtra,
                    onKeyboard = { typing = !typing },
                )
            } else {
                Notice(state, onRetry, onClose, onOwn = { onExtra(false) })
            }
        }
        if (typing && state.canControl && state.phase == PcScreenPhase.SHOWING) {
            KeyRow(actions.key)
            TypingField(onText = actions.text, onKey = actions.key, takesFocus = true)
        }
    }
}

@Composable
private fun Picture(
    state: PcScreenUiState,
    actions: PcScreenActions,
    picture: @Composable (Modifier) -> Unit,
) {
    var view by remember(state.width, state.height) {
        mutableStateOf(PictureView(0f, 0f, state.width.toFloat(), state.height.toFloat()))
    }
    val control by rememberUpdatedState(state.canControl)
    Box(
        modifier =
            Modifier
                .fillMaxSize()
                .clipToBounds()
                .onSizeChanged {
                    // A screen made for this phone reaches every edge.
                    val fills = state.extra && ScreenArea.alike(state.width, state.height, it.width, it.height)
                    val seen =
                        view.copy(
                            pictureWidth = if (fills) it.width.toFloat() else state.width.toFloat(),
                            pictureHeight = if (fills) it.height.toFloat() else state.height.toFloat(),
                        )
                    view = seen.inView(it.width.toFloat(), it.height.toFloat())
                }.pointerInput(state.width, state.height) {
                    touches({ view }, { view = it }, { control }, actions)
                },
        contentAlignment = Alignment.Center,
    ) {
        val density = LocalDensity.current
        if (view.fittedWidth > 0) {
            picture(
                with(density) { Modifier.size(view.fittedWidth.toDp(), view.fittedHeight.toDp()) }.graphicsLayer {
                    scaleX = view.zoom
                    scaleY = view.zoom
                    translationX = view.panX
                    translationY = view.panY
                },
            )
        }
    }
}

@Composable
private fun BoxScope.Controls(
    state: PcScreenUiState,
    shown: Boolean,
    onShow: () -> Unit,
    onClose: () -> Unit,
    onMonitor: (Int) -> Unit,
    onExtra: (Boolean) -> Unit,
    onKeyboard: () -> Unit,
) {
    val show = stringResource(R.string.pc_screen_controls)
    AnimatedVisibility(
        visible = !shown,
        modifier = Modifier.align(Alignment.TopCenter).safeDrawingPadding(),
        enter = fadeIn(),
        exit = fadeOut(),
    ) {
        Box(
            modifier =
                Modifier
                    .clip(CircleShape)
                    .clickable(onClickLabel = show, role = Role.Button, onClick = onShow)
                    .padding(horizontal = 24.dp, vertical = 12.dp),
        ) {
            Spacer(
                Modifier
                    .size(width = 44.dp, height = 6.dp)
                    .background(Color.White.copy(alpha = 0.5f), CircleShape),
            )
        }
    }
    AnimatedVisibility(
        visible = shown,
        modifier = Modifier.align(Alignment.TopCenter).safeDrawingPadding().padding(8.dp),
        enter = fadeIn(),
        exit = fadeOut(),
    ) {
        Row(
            modifier =
                Modifier
                    .clip(RoundedCornerShape(28.dp))
                    .background(MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.92f))
                    .padding(6.dp),
            horizontalArrangement = Arrangement.spacedBy(6.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            FilledTonalIconButton(onClick = onClose) {
                Icon(painterResource(FenpoIcons.Back), stringResource(R.string.pc_screen_close))
            }
            if (state.monitors.size > 1 || state.extraOffered || state.extra) Screens(state, onMonitor, onExtra)
            if (state.canControl) {
                FilledTonalIconButton(onClick = onKeyboard) {
                    Icon(painterResource(FenpoIcons.Keyboard), stringResource(R.string.pc_screen_keyboard))
                }
            }
        }
    }
}

/** Which of the PC's screens is shown, or the added one. */
@Composable
private fun Screens(
    state: PcScreenUiState,
    onMonitor: (Int) -> Unit,
    onExtra: (Boolean) -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    Box {
        TextButton(onClick = { open = true }) {
            Text(
                when {
                    state.extra -> stringResource(R.string.pc_screen_extra)
                    state.monitors.size > 1 -> stringResource(R.string.pc_screen_monitor, state.monitor)
                    else -> stringResource(R.string.pc_screen_own)
                },
            )
        }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) {
            if (state.monitors.size <= 1) {
                DropdownMenuItem(
                    text = { Text(stringResource(R.string.pc_screen_own)) },
                    onClick = {
                        open = false
                        if (state.extra) onExtra(false)
                    },
                )
            }
            state.monitors.takeIf { it.size > 1 }.orEmpty().forEach { monitor ->
                val number = stringResource(R.string.pc_screen_monitor, monitor.number)
                DropdownMenuItem(
                    text = { Text(if (monitor.name.isEmpty()) number else "$number · ${monitor.name}") },
                    onClick = {
                        open = false
                        if (state.extra || monitor.number != state.monitor) onMonitor(monitor.number)
                    },
                )
            }
            if (state.extraOffered || state.extra) {
                DropdownMenuItem(
                    text = { Text(stringResource(R.string.pc_screen_extra)) },
                    onClick = {
                        open = false
                        if (!state.extra) onExtra(true)
                    },
                )
            }
        }
    }
}

/** What is wrong, in words that say what to do, or that it is on its way. */
@Composable
private fun Notice(
    state: PcScreenUiState,
    onRetry: () -> Unit,
    onClose: () -> Unit,
    onOwn: () -> Unit,
) {
    val phase = state.phase
    val text =
        when (phase) {
            PcScreenPhase.CONNECTING, PcScreenPhase.SHOWING -> {
                if (state.extra) R.string.pc_screen_extra_opening else R.string.pc_screen_connecting
            }

            PcScreenPhase.ASKING -> {
                R.string.pc_screen_asking
            }

            PcScreenPhase.NOT_OFFERED -> {
                R.string.pc_screen_not_offered
            }

            PcScreenPhase.NO_EXTRA -> {
                R.string.pc_screen_no_extra
            }

            PcScreenPhase.LOCKED -> {
                R.string.pc_screen_locked
            }

            PcScreenPhase.NOT_ALLOWED -> {
                R.string.pc_screen_not_allowed
            }

            PcScreenPhase.ENDED -> {
                R.string.pc_screen_ended
            }

            PcScreenPhase.FAILED -> {
                R.string.pc_screen_failed
            }

            PcScreenPhase.NO_WIFI -> {
                R.string.pc_screen_no_wifi
            }
        }
    val connecting = phase == PcScreenPhase.CONNECTING || phase == PcScreenPhase.ASKING
    FullScreenNotice(
        text = stringResource(text),
        onClose = onClose,
        busy = connecting,
        main = if (connecting) null else NoticeAction(stringResource(R.string.pc_screen_retry), onRetry),
        other =
            if (phase == PcScreenPhase.NO_EXTRA) {
                NoticeAction(stringResource(R.string.pc_screen_own), onOwn)
            } else {
                null
            },
    )
}

/** Gestures on the picture; see [PcScreenView]. */
private suspend fun PointerInputScope.touches(
    view: () -> PictureView,
    onView: (PictureView) -> Unit,
    control: () -> Boolean,
    actions: PcScreenActions,
) {
    val slop = viewConfiguration.touchSlop
    val near = DOUBLE_TAP_REACH.toPx()
    var lastTap: Pair<Long, Offset>? = null
    var lastPlace: Pair<Float, Float>? = null
    awaitEachGesture {
        val down = awaitFirstDown(requireUnconsumed = false)
        val hold = viewConfiguration.longPressTimeoutMillis
        var event: PointerEvent? = null
        var now = down.uptimeMillis
        // Still and alone: a tap or the start of a hold.
        while (true) {
            val left = hold - (now - down.uptimeMillis)
            event = if (left <= 0) null else withTimeoutOrNull(left) { awaitPointerEvent() }
            val changes = event?.changes ?: break
            now = changes.first().uptimeMillis
            if (changes.size > 1 || changes.none { it.pressed }) break
            if ((changes.first().position - down.position).getDistance() > slop) break
        }
        val place = view().placeAt(down.position.x, down.position.y)
        val first = event
        when {
            first == null -> {
                if (place != null && control()) hold(place, down.position, slop, view, actions)
            }

            first.changes.none { it.pressed } -> {
                if (place == null || !control()) return@awaitEachGesture
                // Windows wants the second click where the first was; fingers are not that exact.
                val again =
                    lastTap?.let { (at, where) ->
                        down.uptimeMillis - at < viewConfiguration.doubleTapTimeoutMillis &&
                            (down.position - where).getDistance() < near
                    } == true
                val target = if (again) lastPlace ?: place else place
                actions.point(target)
                actions.click()
                lastTap = if (again) null else down.uptimeMillis to down.position
                lastPlace = target
            }

            else -> {
                fingers(first, down.position, slop, view, onView, control, actions)
            }
        }
    }
}

/** A held finger: lifted it clicks right, moved it drags. */
private suspend fun AwaitPointerEventScope.hold(
    place: Pair<Float, Float>,
    start: Offset,
    slop: Float,
    view: () -> PictureView,
    actions: PcScreenActions,
) {
    actions.point(place)
    actions.held()
    var dragging = false
    try {
        while (true) {
            val change = awaitPointerEvent().changes.first()
            if (!change.pressed) break
            if (!dragging && (change.position - start).getDistance() > slop) {
                dragging = true
                actions.press()
            }
            if (dragging) actions.point(view().nearestTo(change.position.x, change.position.y))
            change.consume()
        }
        if (!dragging) actions.rightClick()
    } finally {
        // Also when the gesture is cancelled: the PC must not keep the button down.
        if (dragging) actions.release()
    }
}

/** A moving finger moves the enlarged picture; two of them scroll the PC or enlarge the picture. */
private suspend fun AwaitPointerEventScope.fingers(
    first: PointerEvent,
    start: Offset,
    slop: Float,
    view: () -> PictureView,
    onView: (PictureView) -> Unit,
    control: () -> Boolean,
    actions: PcScreenActions,
) {
    var event = first
    var two = TwoFingers.UNDECIDED
    var spread: Float? = null
    var together = Offset.Unspecified
    var several = false
    while (event.changes.any { it.pressed }) {
        val pressed = event.changes.filter { it.pressed }
        if (pressed.size >= 2) {
            several = true
            val middle = event.calculateCentroid()
            val size = event.calculateCentroidSize() * 2
            if (spread == null) {
                spread = size
                together = middle
            }
            if (two == TwoFingers.UNDECIDED) {
                two = TwoFingers.of(size - (spread ?: size), (middle - together).getDistance(), slop)
                if (two == TwoFingers.SCROLL && control()) {
                    view().placeAt(start.x, start.y)?.let(actions.point)
                }
            }
            val pan = event.calculatePan()
            when (two) {
                TwoFingers.SCROLL -> if (control()) actions.scroll(pan.x, pan.y)
                TwoFingers.ZOOM -> onView(view().zoomed(event.calculateZoom(), middle.x, middle.y).moved(pan.x, pan.y))
                TwoFingers.UNDECIDED -> Unit
            }
        } else if (!several) {
            val move = pressed.first().positionChange()
            onView(view().moved(move.x, move.y))
        }
        event.changes.forEach { it.consume() }
        event = awaitPointerEvent()
    }
}

private val CONTROLS_STAY = 4.seconds
private val DOUBLE_TAP_REACH = 40.dp
