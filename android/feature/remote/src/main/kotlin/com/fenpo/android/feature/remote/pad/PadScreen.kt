package com.fenpo.android.feature.remote.pad

import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.systemBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.systemGestureExclusion
import androidx.compose.material3.FilledTonalIconButton
import androidx.compose.material3.FilledTonalIconToggleButton
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.RoundRect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.PathOperation
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.changedToDown
import androidx.compose.ui.input.pointer.changedToUpIgnoreConsumed
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.component.FenpoBackdrop
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import com.fenpo.android.feature.remote.FullScreenNotice
import com.fenpo.android.feature.remote.NoticeAction
import com.fenpo.android.feature.remote.R
import com.fenpo.protocol.v1.PadButton
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

/**
 * The phone as a game controller, always dark. One surface follows all fingers ([PadTouches]); what is
 * drawn over it only shows where things are. Each button is one for a screen reader, too, which presses
 * it for a moment.
 *
 * @param onReading What the fingers hold, on every change.
 * @param onPress A button went down.
 * @param realPad A controller is connected to the phone, so the one on the screen fades.
 * @param shown What the fingers hold at first; for pictures of the screen.
 */
@Composable
internal fun PadScreen(
    state: PadUiState,
    onReading: (PadReading) -> Unit,
    onPress: () -> Unit,
    onClose: () -> Unit,
    onRetry: () -> Unit,
    feedback: Boolean,
    onFeedback: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
    realPad: Boolean = false,
    shown: PadTouch = PadTouch(),
) {
    FenpoBackdrop(modifier) {
        BoxWithConstraints(
            Modifier
                .fillMaxSize()
                .windowInsetsPadding(WindowInsets.displayCutout.union(WindowInsets.systemBars))
                // The thumbs lie where a swipe from the edge would leave the game.
                .systemGestureExclusion(),
        ) {
            val dp = LocalDensity.current.density
            val width = constraints.maxWidth.toFloat()
            val height = constraints.maxHeight.toFloat()
            val layout = remember(width, height, dp) { PadLayout(width, height, dp) }
            val touches = remember(layout) { PadTouches(layout) }
            var touch by remember(layout) { mutableStateOf(shown) }
            val currentOnReading by rememberUpdatedState(onReading)
            val currentOnPress by rememberUpdatedState(onPress)
            DisposableEffect(touches) {
                onDispose {
                    touches.clear()
                    currentOnReading(PadReading.REST)
                }
            }
            val scope = rememberCoroutineScope()
            val press: (PadReading) -> Unit = { button ->
                scope.launch {
                    currentOnReading(touch.reading + button)
                    delay(PRESS_MILLIS)
                    currentOnReading(touch.reading)
                }
            }
            val ready = state.phase == PadPhase.OPEN || state.phase == PadPhase.OPENING
            Box(
                Modifier
                    .fillMaxSize()
                    .pointerInput(touches) {
                        follow(touches) { now ->
                            val before = touch
                            touch = now
                            if (now.reading != before.reading) currentOnReading(now.reading)
                            if (now.reading.pressedSince(before.reading)) currentOnPress()
                        }
                    },
            ) {
                Box(Modifier.fillMaxSize().alpha(if (realPad || !ready) FADED else 1f)) {
                    Stick(layout, layout.leftStick, touch.left)
                    Stick(layout, layout.rightStick, touch.right)
                    Cross(layout, touch.reading.buttons, press)
                    layout.buttons.forEach { spot ->
                        Button(
                            spot,
                            layout.unit,
                            down = spot.hold.within(touch.reading),
                            onPress = { press(spot.hold) },
                        )
                    }
                }
                if (ready) {
                    val (left, top, right, bottom) = layout.middle
                    Middle(
                        state = state,
                        realPad = realPad,
                        onClose = onClose,
                        feedback = feedback,
                        onFeedback = onFeedback,
                        modifier = Modifier.at(left, top, right - left, bottom - top),
                    )
                }
            }
        }
        if (state.phase != PadPhase.OPEN && state.phase != PadPhase.OPENING) Problem(state.phase, onClose, onRetry)
    }
}

/** Whether all of this is held in [all]. */
private fun PadReading.within(all: PadReading): Boolean =
    all.buttons and buttons == buttons && all.leftTrigger >= leftTrigger && all.rightTrigger >= rightTrigger

private suspend fun PointerInputScope.follow(
    touches: PadTouches,
    onTouch: (PadTouch) -> Unit,
) = awaitPointerEventScope {
    while (true) {
        awaitPointerEvent().changes.forEach { change ->
            val id = change.id.value
            val at = change.position
            when {
                // Not on one of the app's own buttons in the middle.
                change.changedToDown() -> touches.down(id, at.x, at.y, change.uptimeMillis)

                change.changedToUpIgnoreConsumed() -> touches.up(id, change.uptimeMillis)

                change.pressed -> touches.move(id, at.x, at.y)
            }
            change.consume()
        }
        onTouch(touches.now())
    }
}

/** A place in pixels, with the size in pixels. */
@Composable
private fun Modifier.at(
    left: Float,
    top: Float,
    width: Float,
    height: Float,
): Modifier =
    with(LocalDensity.current) {
        this@at
            .offset { IntOffset(left.roundToInt(), top.roundToInt()) }
            .size(width.toDp(), height.toDp())
    }

@Composable
private fun Button(
    spot: PadSpot,
    unit: Float,
    down: Boolean,
    onPress: () -> Unit,
) {
    val look = lookOf(spot)
    val round = spot.width == spot.height
    val shape = if (round) CircleShape else RoundedCornerShape(percent = 36)
    val name = stringResource(look.name)
    val colors = MaterialTheme.colorScheme
    val background =
        when {
            look.color != null -> {
                val top = if (down) lerp(look.color.first, Color.White, 0.45f) else look.color.first
                val bottom = if (down) lerp(look.color.second, Color.White, 0.3f) else look.color.second
                Brush.linearGradient(listOf(top, bottom))
            }

            down -> {
                Brush.linearGradient(listOf(colors.primary, colors.primary))
            }

            else -> {
                Brush.linearGradient(listOf(colors.surfaceContainerHighest, colors.surfaceContainerHigh))
            }
        }
    val content =
        when {
            look.color != null -> Color.White
            down -> colors.onPrimary
            else -> colors.onSurface
        }
    Box(
        modifier =
            Modifier
                .at(spot.x - spot.width / 2, spot.y - spot.height / 2, spot.width, spot.height)
                .graphicsLayer {
                    val scale = if (down) PRESSED else 1f
                    scaleX = scale
                    scaleY = scale
                }.clip(shape)
                .background(background)
                .border(1.dp, FenpoTheme.extendedColors.cardBorder, shape)
                .clearAndSetSemantics {
                    contentDescription = name
                    role = Role.Button
                    onClick {
                        onPress()
                        true
                    }
                },
        contentAlignment = Alignment.Center,
    ) {
        if (look.icon != null) {
            Icon(painterResource(look.icon), contentDescription = null, Modifier.size(unit.toDp(20f)), tint = content)
        } else {
            Letters(look.letters, unit, if (look.color != null) 22f else 14f, content)
        }
    }
}

/** Letters of a button; they grow with the button, not with the phone's font size. */
@Composable
private fun Letters(
    text: String,
    unit: Float,
    size: Float,
    color: Color,
) {
    val fontSize = with(LocalDensity.current) { (size * unit).toSp() }
    Text(text, color = color, fontSize = fontSize, lineHeight = fontSize, fontWeight = FontWeight.Bold)
}

@Composable
private fun Float.toDp(units: Float): Dp = with(LocalDensity.current) { (this@toDp * units).toDp() }

@Composable
private fun Stick(
    layout: PadLayout,
    rest: Pair<Float, Float>,
    held: HeldStick?,
) {
    val colors = MaterialTheme.colorScheme
    val radius = layout.stickRadius
    val base = colors.surfaceContainerHigh.copy(alpha = 0.55f)
    val ring = colors.onSurface.copy(alpha = 0.22f)
    val knob =
        if (held != null) {
            listOf(colors.primary, colors.inversePrimary)
        } else {
            listOf(colors.surfaceContainerHighest, colors.surfaceContainerHigh)
        }
    val line = 1.5.dp
    Box(
        Modifier.fillMaxSize().drawBehind {
            val middle = held?.let { Offset(it.x, it.y) } ?: Offset(rest.first, rest.second)
            val top = held?.let { Offset(it.knobX, it.knobY) } ?: middle
            drawCircle(base, radius, middle)
            drawCircle(ring, radius, middle, style = Stroke(line.toPx()))
            val size = radius * KNOB
            val shade = Brush.linearGradient(knob, top - Offset(size, size), top + Offset(size, size))
            drawCircle(shade, size, top)
            drawCircle(ring, size, top, style = Stroke(line.toPx()))
        },
    )
}

@Composable
private fun Cross(
    layout: PadLayout,
    buttons: Int,
    onPress: (PadReading) -> Unit,
) {
    val spot = layout.cross
    val colors = MaterialTheme.colorScheme
    val border = colors.onSurface.copy(alpha = 0.22f)
    val lit = colors.primary
    val size = spot.width
    val arm = size / 3
    Box(
        Modifier.at(spot.x - size / 2, spot.y - size / 2, size, size).drawBehind {
            val corner = CornerRadius(arm * 0.3f)
            val across = Path().apply { addRoundRect(RoundRect(Rect(Offset(0f, arm), Size(size, arm)), corner)) }
            val along = Path().apply { addRoundRect(RoundRect(Rect(Offset(arm, 0f), Size(arm, size)), corner)) }
            val shape = Path.combine(PathOperation.Union, across, along)
            drawPath(shape, Brush.linearGradient(listOf(colors.surfaceContainerHighest, colors.surfaceContainerHigh)))
            drawPath(shape, border, style = Stroke(1.dp.toPx()))
        },
    ) {
        ARMS.forEach { (button, name, column, row) ->
            val down = buttons and button.value != 0
            val label = stringResource(name)
            Box(
                Modifier
                    .at(column * arm, row * arm, arm, arm)
                    .drawBehind {
                        val out = Offset((column - 1).toFloat(), (row - 1).toFloat())
                        val side = Offset(-out.y, out.x)
                        val middle = Offset(arm / 2, arm / 2)
                        val tip = middle + out * (arm * 0.2f)
                        val back = middle - out * (arm * 0.12f)
                        val arrow =
                            Path().apply {
                                moveTo(tip.x, tip.y)
                                (back + side * (arm * 0.22f)).let { lineTo(it.x, it.y) }
                                (back - side * (arm * 0.22f)).let { lineTo(it.x, it.y) }
                                close()
                            }
                        if (down) drawCircle(lit.copy(alpha = 0.35f), arm * 0.46f, middle)
                        drawPath(arrow, if (down) lit else colors.onSurface)
                    }.clearAndSetSemantics {
                        contentDescription = label
                        role = Role.Button
                        onClick {
                            onPress(PadReading(buttons = button.value))
                            true
                        }
                    },
            )
        }
    }
}

/** The way out, what the PC takes the phone for, and what is missing for more. */
@Composable
private fun Middle(
    state: PadUiState,
    realPad: Boolean,
    onClose: () -> Unit,
    feedback: Boolean,
    onFeedback: (Boolean) -> Unit,
    modifier: Modifier = Modifier,
) {
    var noteRead by rememberSaveable { mutableStateOf(false) }
    val colors = MaterialTheme.colorScheme
    Column(
        modifier = modifier,
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        Row(
            horizontalArrangement = Arrangement.spacedBy(8.dp),
            verticalAlignment = Alignment.CenterVertically,
        ) {
            FilledTonalIconButton(onClick = onClose) {
                Icon(painterResource(FenpoIcons.Back), stringResource(R.string.pad_close))
            }
            Text(
                text = statusText(state),
                modifier = Modifier.weight(1f, fill = false),
                style = MaterialTheme.typography.labelLarge,
                color = colors.onSurface,
                textAlign = TextAlign.Center,
                maxLines = 2,
                overflow = TextOverflow.Ellipsis,
            )
            FilledTonalIconToggleButton(checked = feedback, onCheckedChange = onFeedback) {
                Icon(painterResource(FenpoIcons.Vibrate), stringResource(R.string.pad_feedback))
            }
        }
        if (realPad) {
            Text(
                text = stringResource(R.string.pad_real),
                style = MaterialTheme.typography.bodySmall,
                color = colors.onSurfaceVariant,
                textAlign = TextAlign.Center,
            )
        } else if (state.controllerMissing && !noteRead) {
            Row(
                modifier =
                    Modifier
                        .widthIn(max = 420.dp)
                        .clip(RoundedCornerShape(16.dp))
                        .background(colors.surfaceContainerHigh)
                        .padding(start = 12.dp),
                verticalAlignment = Alignment.CenterVertically,
            ) {
                Text(
                    text = stringResource(R.string.pad_missing),
                    modifier = Modifier.weight(1f, fill = false).padding(vertical = 5.dp),
                    style = MaterialTheme.typography.bodySmall,
                    color = colors.onSurface,
                    overflow = TextOverflow.Ellipsis,
                )
                TextButton(onClick = { noteRead = true }) { Text(stringResource(R.string.pad_missing_ok)) }
            }
        }
    }
}

@Composable
private fun statusText(state: PadUiState): String =
    when {
        state.phase != PadPhase.OPEN -> stringResource(R.string.pad_opening)
        state.keys -> stringResource(R.string.pad_keys)
        state.player > 0 -> stringResource(R.string.pad_controller_player, state.player)
        else -> stringResource(R.string.pad_controller)
    }

@Composable
private fun Problem(
    phase: PadPhase,
    onClose: () -> Unit,
    onRetry: () -> Unit,
) {
    val lost = phase == PadPhase.LOST
    val text =
        when (phase) {
            PadPhase.LOST -> R.string.pad_lost
            PadPhase.NOT_ALLOWED -> R.string.pad_not_allowed
            PadPhase.ENDED -> R.string.pad_ended
            else -> R.string.pad_failed
        }
    FullScreenNotice(
        text = stringResource(text),
        onClose = onClose,
        busy = lost,
        main = if (lost) null else NoticeAction(stringResource(R.string.pc_screen_retry), onRetry),
    )
}

/** How a button looks: coloured with a letter, or plain with letters or an icon. */
private class Look(
    @param:StringRes val name: Int,
    val letters: String = "",
    @param:DrawableRes val icon: Int? = null,
    val color: Pair<Color, Color>? = null,
)

private fun lookOf(spot: PadSpot): Look =
    when (spot.hold) {
        hold(PadButton.PAD_BUTTON_A) -> Look(R.string.pad_a, "A", color = GREEN)
        hold(PadButton.PAD_BUTTON_B) -> Look(R.string.pad_b, "B", color = RED)
        hold(PadButton.PAD_BUTTON_X) -> Look(R.string.pad_x, "X", color = BLUE)
        hold(PadButton.PAD_BUTTON_Y) -> Look(R.string.pad_y, "Y", color = YELLOW)
        hold(PadButton.PAD_BUTTON_LEFT_SHOULDER) -> Look(R.string.pad_left_shoulder, "LB")
        hold(PadButton.PAD_BUTTON_RIGHT_SHOULDER) -> Look(R.string.pad_right_shoulder, "RB")
        hold(PadButton.PAD_BUTTON_LEFT_STICK) -> Look(R.string.pad_left_click, "L3")
        hold(PadButton.PAD_BUTTON_RIGHT_STICK) -> Look(R.string.pad_right_click, "R3")
        hold(PadButton.PAD_BUTTON_BACK) -> Look(R.string.pad_back, icon = FenpoIcons.Copy)
        hold(PadButton.PAD_BUTTON_GUIDE) -> Look(R.string.pad_guide, icon = FenpoIcons.House)
        hold(PadButton.PAD_BUTTON_START) -> Look(R.string.pad_start, icon = FenpoIcons.Menu)
        PadReading(leftTrigger = 1f) -> Look(R.string.pad_left_trigger, "LT")
        else -> Look(R.string.pad_right_trigger, "RT")
    }

private fun hold(button: PadButton) = PadReading(buttons = button.value)

private data class Arm(
    val button: PadButton,
    @param:StringRes val name: Int,
    val column: Int,
    val row: Int,
)

private val ARMS =
    listOf(
        Arm(PadButton.PAD_BUTTON_UP, R.string.pad_up, 1, 0),
        Arm(PadButton.PAD_BUTTON_LEFT, R.string.pad_left, 0, 1),
        Arm(PadButton.PAD_BUTTON_RIGHT, R.string.pad_right, 2, 1),
        Arm(PadButton.PAD_BUTTON_DOWN, R.string.pad_down, 1, 2),
    )

// The colours of the icon tiles; white has its contrast on them.
private val GREEN = Color(0xFF4DB389) to Color(0xFF24795A)
private val RED = Color(0xFFF2876A) to Color(0xFFC74A26)
private val BLUE = Color(0xFF55A8EC) to Color(0xFF2673BE)
private val YELLOW = Color(0xFFF0A548) to Color(0xFFC76C12)

private const val FADED = 0.35f
private const val PRESSED = 0.94f

/** The knob's part of the stick. */
private const val KNOB = 0.46f

/** How long a press through a screen reader lasts; games look about sixty times a second. */
private const val PRESS_MILLIS = 90L
