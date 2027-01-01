package com.fenpo.android.feature.remote.pcscreen

import androidx.annotation.StringRes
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
import androidx.compose.material3.FilledTonalIconToggleButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.ExperimentalComposeUiApi
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.AwaitPointerEventScope
import androidx.compose.ui.input.pointer.PointerEvent
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.motionEventSpy
import androidx.compose.ui.input.pointer.pointerHoverIcon
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChange
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.feature.remote.FullScreenNotice
import com.fenpo.android.feature.remote.NoticeAction
import com.fenpo.android.feature.remote.PcKeyboard
import com.fenpo.android.feature.remote.R
import com.fenpo.protocol.v1.PcButton
import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyCode
import kotlinx.coroutines.delay
import kotlin.time.Duration.Companion.seconds

/**
 * What touches and typing on the PC's picture do; places are parts of the picture.
 *
 * @property scroll The content follows the fingers, by parts of the picture's width and height.
 * @property mouse A real mouse is used now, or a finger again.
 * @property wheel Turns the wheel of a real mouse, in notches to the right and down.
 * @property button A button of a real mouse goes down or up.
 */
class PcScreenActions(
    val point: (Pair<Float, Float>) -> Unit = {},
    val click: () -> Unit = {},
    val rightClick: () -> Unit = {},
    val middleClick: () -> Unit = {},
    val press: () -> Unit = {},
    val release: () -> Unit = {},
    val held: () -> Unit = {},
    val scroll: (Float, Float) -> Unit = { _, _ -> },
    val wheel: (Float, Float) -> Unit = { _, _ -> },
    val button: (PcButton, Boolean) -> Unit = { _, _ -> },
    val mouse: (Boolean) -> Unit = {},
    val text: (String) -> Unit = {},
    val key: (PcKey) -> Unit = {},
)

/**
 * The PC's screen with its controls, always dark. A tap clicks where it lands, a held finger clicks
 * right, or drags when it moves on. One finger scrolls, or moves the picture once it is enlarged; two
 * scroll or, spread, enlarge. A mouse and a keyboard attached to this device work as if they were the PC's ([RealMouse],
 * [RealKeyboard]). With the pointer on, the finger pushes the PC's pointer instead, as on a touchpad, and the
 * enlarged picture goes along. The buttons fade to a small handle.
 *
 * Another phone is used as if it were in the hand: the finger that lies on the picture lies on its screen,
 * two still scroll or enlarge, and its Back, Home and overview are among the buttons.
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
    startWithPointer: Boolean = false,
    onExtra: (Boolean) -> Unit = {},
    onArea: (Int, Int) -> Unit = { _, _ -> },
    picture: @Composable (Modifier) -> Unit,
) {
    var typing by rememberSaveable { mutableStateOf(startWithKeyboard) }
    var pointer by rememberSaveable { mutableStateOf(startWithPointer) }
    var controls by remember { mutableStateOf(true) }
    LaunchedEffect(controls, state.phase, pointer) {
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
            if (state.width > 0) Picture(state, actions, pointer && state.canControl && !state.phone, picture)
            if (state.phase == PcScreenPhase.SHOWING) {
                Controls(
                    state = state,
                    shown = controls,
                    onShow = { controls = true },
                    onClose = onClose,
                    onMonitor = onMonitor,
                    onExtra = onExtra,
                    onKeyboard = { typing = !typing },
                    pointer = pointer,
                    onPointer = { pointer = it },
                    onKey = actions.key,
                )
                if (state.canControl && !typing) Gestures(state.phone, pointer, controls)
            } else {
                Notice(state, onRetry, onClose, onOwn = { onExtra(false) })
            }
        }
        if (typing && state.canControl && state.phase == PcScreenPhase.SHOWING) {
            PcKeyboard(actions.text, actions.key, actions.middleClick, takesFocus = true)
        }
    }
}

@OptIn(ExperimentalComposeUiApi::class)
@Composable
private fun Picture(
    state: PcScreenUiState,
    actions: PcScreenActions,
    pointer: Boolean,
    picture: @Composable (Modifier) -> Unit,
) {
    var view by remember(state.width, state.height) {
        mutableStateOf(PictureView(0f, 0f, state.width.toFloat(), state.height.toFloat()))
    }
    val control by rememberUpdatedState(state.canControl)
    val act by rememberUpdatedState(actions)
    val phone by rememberUpdatedState(state.phone)
    val scope = rememberCoroutineScope()
    val density = LocalDensity.current
    val glide =
        remember(scope, density) {
            Glide(scope, density, runsOn = { !phone }) { by -> view.partsOf(by).let { act.scroll(it.x, it.y) } }
        }
    val mouse = remember(glide) { RealMouse(glide) }
    // Where the pointer is, as far as this phone put it there.
    var place by remember(state.monitor, state.extra) { mutableStateOf(0.5f to 0.5f) }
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
                }.then(if (state.canControl) Modifier.pointerHoverIcon(RealMouse.iconOf(state.pointer)) else Modifier)
                .motionEventSpy(mouse::see)
                .pointerInput(state.width, state.height, state.monitor, state.canControl) {
                    if (state.canControl) {
                        with(mouse) { follow({ view }, { view = it }, { place = it }, actions) }
                    }
                }.pointerInput(state.width, state.height, state.monitor, state.phone, pointer) {
                    when {
                        state.phone -> direct({ view }, { view = it }, { control }, actions, glide)
                        pointer -> pushes({ view }, { view = it }, { place }, { place = it }, actions, glide)
                        else -> touches({ view }, { view = it }, { control }, actions, glide)
                    }
                },
        contentAlignment = Alignment.Center,
    ) {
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
    pointer: Boolean,
    onPointer: (Boolean) -> Unit,
    onKey: (PcKey) -> Unit,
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
                Icon(
                    painterResource(if (state.phone) FenpoIcons.Close else FenpoIcons.Back),
                    stringResource(R.string.pc_screen_close),
                )
            }
            if (state.monitors.size > 1 || state.extraOffered || state.extra) Screens(state, onMonitor, onExtra)
            if (state.canControl) {
                if (state.phone) {
                    PhoneKeys(onKey)
                } else {
                    FilledTonalIconToggleButton(checked = pointer, onCheckedChange = onPointer) {
                        Icon(painterResource(FenpoIcons.Cursor), stringResource(R.string.pc_screen_pointer))
                    }
                }
                FilledTonalIconButton(onClick = onKeyboard) {
                    Icon(painterResource(FenpoIcons.Keyboard), stringResource(R.string.pc_screen_keyboard))
                }
            }
        }
    }
}

/** The other phone's own three buttons; a PC's keys stand for them (protocol/README, "A phone as the other side"). */
@Composable
private fun PhoneKeys(onKey: (PcKey) -> Unit) {
    FilledTonalIconButton(onClick = { onKey(PcKey(code = PcKeyCode.PC_KEY_CODE_ESCAPE)) }) {
        Icon(painterResource(FenpoIcons.Back), stringResource(R.string.pc_screen_phone_back))
    }
    FilledTonalIconButton(onClick = { onKey(PcKey(code = PcKeyCode.PC_KEY_CODE_WINDOWS)) }) {
        Icon(painterResource(FenpoIcons.House), stringResource(R.string.pc_screen_phone_home))
    }
    FilledTonalIconButton(onClick = { onKey(PcKey(code = PcKeyCode.PC_KEY_CODE_TAB, alt = true)) }) {
        Icon(painterResource(FenpoIcons.Screens), stringResource(R.string.pc_screen_phone_recents))
    }
}

/** What a finger does now, for as long as the buttons are there. */
@Composable
private fun BoxScope.Gestures(
    phone: Boolean,
    pointer: Boolean,
    shown: Boolean,
) {
    AnimatedVisibility(
        visible = shown,
        modifier = Modifier.align(Alignment.BottomCenter).safeDrawingPadding().padding(16.dp),
        enter = fadeIn(),
        exit = fadeOut(),
    ) {
        Text(
            stringResource(
                when {
                    phone -> R.string.pc_screen_phone_gestures
                    pointer -> R.string.pc_screen_gestures_pointer
                    else -> R.string.pc_screen_gestures
                },
            ),
            modifier =
                Modifier
                    .clip(RoundedCornerShape(20.dp))
                    .background(MaterialTheme.colorScheme.surfaceContainerHigh.copy(alpha = 0.92f))
                    .padding(horizontal = 16.dp, vertical = 10.dp),
            color = MaterialTheme.colorScheme.onSurface,
            style = MaterialTheme.typography.bodyMedium,
            textAlign = TextAlign.Center,
        )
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
        if (state.phone) {
            phase.phoneText()
        } else {
            pcText(phase, state.extra)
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

@StringRes
private fun PcScreenPhase.phoneText(): Int =
    when (this) {
        PcScreenPhase.CONNECTING, PcScreenPhase.SHOWING -> R.string.pc_screen_phone_connecting
        PcScreenPhase.ASKING -> R.string.pc_screen_phone_asking
        PcScreenPhase.LOCKED -> R.string.pc_screen_phone_locked
        PcScreenPhase.NOT_ALLOWED, PcScreenPhase.NOT_OFFERED -> R.string.pc_screen_phone_not_allowed
        PcScreenPhase.ENDED -> R.string.pc_screen_phone_ended
        PcScreenPhase.FAILED, PcScreenPhase.NO_EXTRA -> R.string.pc_screen_failed
        PcScreenPhase.NO_WIFI -> R.string.pc_screen_phone_no_wifi
    }

@StringRes
private fun pcText(
    phase: PcScreenPhase,
    extra: Boolean,
): Int =
    when (phase) {
        PcScreenPhase.CONNECTING, PcScreenPhase.SHOWING -> {
            if (extra) R.string.pc_screen_extra_opening else R.string.pc_screen_connecting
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

/** Gestures on the picture; see [PcScreenView]. */
private suspend fun PointerInputScope.touches(
    view: () -> PictureView,
    onView: (PictureView) -> Unit,
    control: () -> Boolean,
    actions: PcScreenActions,
    glide: Glide,
) {
    val slop = viewConfiguration.touchSlop
    val near = DOUBLE_TAP_REACH.toPx()
    var lastTap: Pair<Long, Offset>? = null
    var lastPlace: Pair<Float, Float>? = null
    awaitEachGesture {
        val down = awaitFirstDown(requireUnconsumed = false)
        if (down.isConsumed) return@awaitEachGesture
        glide.stop()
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
                val under = { view().placeAt(down.position.x, down.position.y) }
                fingers(first, slop, view, onView, under, control, actions, glide, alone = true)
            }
        }
    }
}

/**
 * Gestures on another phone's picture: one finger does there what it does here, as soon as it is clear that
 * it is alone. Two scroll or enlarge.
 */
private suspend fun PointerInputScope.direct(
    view: () -> PictureView,
    onView: (PictureView) -> Unit,
    control: () -> Boolean,
    actions: PcScreenActions,
    glide: Glide,
) {
    val slop = viewConfiguration.touchSlop
    awaitEachGesture {
        val down = awaitFirstDown(requireUnconsumed = false)
        if (down.isConsumed) return@awaitEachGesture
        glide.stop()
        val under = { view().placeAt(down.position.x, down.position.y) }
        var pressed = false

        fun press(): Boolean {
            val place = under()
            if (pressed || place == null || !control()) return pressed
            actions.point(place)
            actions.press()
            pressed = true
            return true
        }
        try {
            var now = down.uptimeMillis
            while (true) {
                val left = ALONE - (now - down.uptimeMillis)
                val event =
                    when {
                        pressed -> awaitPointerEvent()
                        left <= 0 -> null
                        else -> withTimeoutOrNull(left) { awaitPointerEvent() }
                    }
                if (event == null) {
                    // Nothing can be done with it: the rest of this touch is for nobody.
                    if (!press()) return@awaitEachGesture
                    continue
                }
                now = event.changes.first().uptimeMillis
                val change = event.changes.firstOrNull { it.id == down.id }
                if (change == null || !change.pressed) {
                    press()
                    break
                }
                if (!pressed && event.changes.count { it.pressed } > 1) {
                    fingers(event, slop, view, onView, under, control, actions, glide)
                    return@awaitEachGesture
                }
                if (!pressed && (change.position - down.position).getDistance() > slop && !press()) {
                    fingers(event, slop, view, onView, under, control, actions, glide)
                    return@awaitEachGesture
                }
                if (pressed) actions.point(view().nearestTo(change.position.x, change.position.y))
                event.changes.forEach { it.consume() }
            }
        } finally {
            // Also when the gesture is cancelled: no finger may stay on the other phone.
            if (pressed) actions.release()
        }
    }
}

/** Gestures with the pointer on, the same as on the touchpad: push, tap, hold and drag, two fingers. */
private suspend fun PointerInputScope.pushes(
    view: () -> PictureView,
    onView: (PictureView) -> Unit,
    place: () -> Pair<Float, Float>,
    onPlace: (Pair<Float, Float>) -> Unit,
    actions: PcScreenActions,
    glide: Glide,
) {
    val slop = viewConfiguration.touchSlop
    awaitEachGesture {
        val down = awaitFirstDown(requireUnconsumed = false)
        if (down.isConsumed) return@awaitEachGesture
        glide.stop()
        var now = down.uptimeMillis
        var moved = false
        var dragging = false
        try {
            while (true) {
                // Counts from the touch: a resting finger still reports tiny moves.
                val left = viewConfiguration.longPressTimeoutMillis - (now - down.uptimeMillis)
                val event =
                    when {
                        moved || dragging -> awaitPointerEvent()
                        left <= 0 -> null
                        else -> withTimeoutOrNull(left) { awaitPointerEvent() }
                    }
                if (event == null) {
                    dragging = true
                    actions.held()
                    actions.point(place())
                    actions.press()
                    continue
                }
                now = event.changes.first().uptimeMillis
                val pressed = event.changes.filter { it.pressed }
                if (pressed.isEmpty()) break
                if (pressed.size > 1 && !dragging) {
                    val did = fingers(event, slop, view, onView, place, { true }, actions, glide)
                    if (!moved && did == TwoFingers.UNDECIDED) {
                        actions.point(place())
                        actions.rightClick()
                    }
                    return@awaitEachGesture
                }
                val change = pressed.first()
                if (!moved && (change.position - down.position).getDistance() > slop) moved = true
                if (moved || dragging) {
                    val by = change.positionChange()
                    onPlace(view().pushed(place(), by.x, by.y))
                    actions.point(place())
                    onView(view().showing(place()))
                }
                event.changes.forEach { it.consume() }
            }
            if (!moved && !dragging) {
                actions.point(place())
                actions.click()
            }
        } finally {
            // Also when the gesture is cancelled: the PC must not keep the button down.
            if (dragging) actions.release()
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

/**
 * A moving finger moves the enlarged picture; two of them scroll the PC or enlarge the picture.
 *
 * @param scrollAt Where the PC scrolls.
 * @param alone One finger scrolls too while the picture is not enlarged.
 * @return What two fingers did.
 */
private suspend fun AwaitPointerEventScope.fingers(
    first: PointerEvent,
    slop: Float,
    view: () -> PictureView,
    onView: (PictureView) -> Unit,
    scrollAt: () -> Pair<Float, Float>?,
    control: () -> Boolean,
    actions: PcScreenActions,
    glide: Glide,
    alone: Boolean = false,
): TwoFingers {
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
                    scrollAt()?.let(actions.point)
                }
            }
            val pan = event.calculatePan()
            when (two) {
                TwoFingers.SCROLL -> if (control()) glide.move(event.changes.first().uptimeMillis, pan)
                TwoFingers.ZOOM -> onView(view().zoomed(event.calculateZoom(), middle.x, middle.y).moved(pan.x, pan.y))
                TwoFingers.UNDECIDED -> Unit
            }
        } else if (!several) {
            val move = pressed.first().positionChange()
            if (alone && control() && view().zoom == 1f) {
                if (two != TwoFingers.SCROLL) scrollAt()?.let(actions.point)
                two = TwoFingers.SCROLL
                glide.move(pressed.first().uptimeMillis, move)
            } else {
                onView(view().moved(move.x, move.y))
            }
        }
        event.changes.forEach { it.consume() }
        event = awaitPointerEvent()
    }
    if (two == TwoFingers.SCROLL) glide.letGo(event.changes.first().uptimeMillis)
    return two
}

private val CONTROLS_STAY = 4.seconds

/** How long a second finger may take to join the first, in milliseconds. */
private const val ALONE = 80L
private val DOUBLE_TAP_REACH = 40.dp
