package com.fenpo.android.feature.remote

import android.content.ActivityNotFoundException
import android.content.Intent
import android.speech.RecognizerIntent
import android.widget.Toast
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChange
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.fenpo.android.core.designsystem.component.FenpoSubTopBar
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.protocol.v1.PcButton
import com.fenpo.protocol.v1.PcClickKind
import com.fenpo.protocol.v1.PcKeyCode

/** Touchpad and keyboard with its view model. */
@Composable
fun TouchpadRoute(
    onBack: () -> Unit,
    modifier: Modifier = Modifier,
    viewModel: RemoteViewModel = hiltViewModel(),
) {
    val availability by viewModel.availability.collectAsStateWithLifecycle()
    val haptics = LocalHapticFeedback.current
    val context = LocalContext.current
    val airMouse = remember(context) { AirMouse(context, viewModel::move) }
    DisposableEffect(airMouse) { onDispose { airMouse.stop() } }
    val dictate =
        rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            result.data
                ?.getStringArrayListExtra(RecognizerIntent.EXTRA_RESULTS)
                ?.firstOrNull()
                ?.let(viewModel::text)
        }
    TouchpadScreen(
        availability = availability,
        onBack = onBack,
        pad =
            TouchpadActions(
                move = viewModel::move,
                click = { viewModel.click() },
                rightClick = { viewModel.click(PcButton.PC_BUTTON_RIGHT) },
                press = {
                    haptics.performHapticFeedback(HapticFeedbackType.LongPress)
                    viewModel.click(kind = PcClickKind.PC_CLICK_KIND_PRESS)
                },
                release = { viewModel.click(kind = PcClickKind.PC_CLICK_KIND_RELEASE) },
                scroll = viewModel::scroll,
                air = { on -> if (on) airMouse.start() else airMouse.stop() },
            ),
        hasAirMouse = airMouse.available,
        onDictate = {
            val speech =
                Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                    .putExtra(RecognizerIntent.EXTRA_LANGUAGE_MODEL, RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
            try {
                dictate.launch(speech)
            } catch (_: ActivityNotFoundException) {
                Toast.makeText(context, R.string.touchpad_no_dictation, Toast.LENGTH_SHORT).show()
            }
        },
        onText = viewModel::text,
        onKey = { viewModel.key(it) },
        modifier = modifier,
    )
}

/** What the touch surface does with the finger. */
class TouchpadActions(
    val move: (Float, Float) -> Unit = { _, _ -> },
    val click: () -> Unit = {},
    val rightClick: () -> Unit = {},
    val press: () -> Unit = {},
    val release: () -> Unit = {},
    val scroll: (Float, Float) -> Unit = { _, _ -> },
    val air: (Boolean) -> Unit = {},
)

/**
 * The phone as the PC's touchpad and keyboard (pc_input.proto). The design does not draw it; it
 * uses the app's sub-screen bar, card shapes and buttons. One finger moves and taps, two fingers
 * scroll or right-click, a long press starts a drag; the field below types on the PC, and its
 * microphone opens the phone's own speech input. With "Air mouse" on, a held finger lets the phone's
 * turns move the pointer.
 */
@Composable
fun TouchpadScreen(
    availability: RemoteAvailability,
    onBack: () -> Unit,
    onText: (String) -> Unit,
    onKey: (PcKeyCode) -> Unit,
    modifier: Modifier = Modifier,
    pad: TouchpadActions = TouchpadActions(),
    hasAirMouse: Boolean = false,
    onDictate: () -> Unit = {},
    startInAir: Boolean = false,
) {
    var inAir by rememberSaveable { mutableStateOf(startInAir) }
    Column(modifier = modifier.fillMaxSize().imePadding()) {
        FenpoSubTopBar(title = stringResource(R.string.touchpad_title), onBack = onBack)
        AvailabilityNote(availability)
        if (hasAirMouse) {
            FilterChip(
                selected = inAir,
                onClick = { inAir = !inAir },
                label = { Text(stringResource(R.string.touchpad_air)) },
                modifier = Modifier.padding(horizontal = 16.dp),
            )
        }
        Box(
            modifier =
                Modifier
                    .weight(1f)
                    .fillMaxWidth()
                    .padding(horizontal = 16.dp, vertical = 8.dp)
                    .clip(RoundedCornerShape(24.dp))
                    .background(MaterialTheme.colorScheme.surfaceContainerHigh)
                    .pointerInput(inAir) { if (inAir) airPad(pad) else touchpad(pad) },
            contentAlignment = Alignment.Center,
        ) {
            Text(
                stringResource(if (inAir) R.string.touchpad_air_hint else R.string.touchpad_hint),
                modifier = Modifier.padding(32.dp),
                style = MaterialTheme.typography.bodyMedium,
                color = MaterialTheme.colorScheme.onSurfaceVariant,
                textAlign = TextAlign.Center,
            )
        }
        Row(
            modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp),
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            FilledTonalButton(
                onClick = pad.click,
                modifier = Modifier.weight(1f),
            ) { Text(stringResource(R.string.touchpad_left)) }
            FilledTonalButton(onClick = pad.rightClick, modifier = Modifier.weight(1f)) {
                Text(stringResource(R.string.touchpad_right))
            }
        }
        KeyRow(onKey)
        TypingField(onText = onText, onKey = onKey, onDictate = onDictate)
    }
}

@Composable
internal fun KeyRow(onKey: (PcKeyCode) -> Unit) {
    val keys =
        listOf(
            PcKeyCode.PC_KEY_CODE_ESCAPE to R.string.key_esc,
            PcKeyCode.PC_KEY_CODE_TAB to R.string.key_tab,
            PcKeyCode.PC_KEY_CODE_LEFT to R.string.key_left,
            PcKeyCode.PC_KEY_CODE_UP to R.string.key_up,
            PcKeyCode.PC_KEY_CODE_DOWN to R.string.key_down,
            PcKeyCode.PC_KEY_CODE_RIGHT to R.string.key_right,
            PcKeyCode.PC_KEY_CODE_BACKSPACE to R.string.key_backspace,
            PcKeyCode.PC_KEY_CODE_ENTER to R.string.key_enter,
            PcKeyCode.PC_KEY_CODE_WINDOWS to R.string.key_windows,
        )
    Row(
        modifier =
            Modifier
                .fillMaxWidth()
                .horizontalScroll(
                    rememberScrollState(),
                ).padding(horizontal = 16.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
    ) {
        keys.forEach { (code, label) -> FilledTonalButton(onClick = { onKey(code) }) { Text(stringResource(label)) } }
    }
}

/** Typing goes out as it happens: added characters as text, removed ones as Backspace. */
@Composable
internal fun TypingField(
    onText: (String) -> Unit,
    onKey: (PcKeyCode) -> Unit,
    onDictate: (() -> Unit)? = null,
    takesFocus: Boolean = false,
) {
    var value by remember { mutableStateOf("") }
    val focus = remember { FocusRequester() }
    if (takesFocus) LaunchedEffect(focus) { focus.requestFocus() }
    OutlinedTextField(
        value = value,
        onValueChange = { next ->
            val common = value.commonPrefixWith(next).length
            repeat(value.length - common) { onKey(PcKeyCode.PC_KEY_CODE_BACKSPACE) }
            onText(next.substring(common))
            value = next.takeLast(KEEP_CHARS)
        },
        modifier =
            Modifier
                .fillMaxWidth()
                .padding(start = 16.dp, end = 16.dp, bottom = 16.dp)
                .focusRequester(focus),
        placeholder = { Text(stringResource(R.string.touchpad_type)) },
        trailingIcon =
            onDictate?.let {
                {
                    IconButton(onClick = it) {
                        Icon(
                            painterResource(FenpoIcons.Microphone),
                            contentDescription = stringResource(R.string.touchpad_dictate),
                        )
                    }
                }
            },
        // The keyboard's own Enter is the PC's.
        keyboardOptions = KeyboardOptions(imeAction = ImeAction.Send),
        keyboardActions =
            KeyboardActions(
                onSend = {
                    onKey(PcKeyCode.PC_KEY_CODE_ENTER)
                    value = ""
                },
            ),
        singleLine = true,
    )
}

/** Gestures of the touch surface; see [TouchpadScreen]. */
private suspend fun PointerInputScope.touchpad(actions: TouchpadActions) {
    val slop = viewConfiguration.touchSlop
    awaitEachGesture {
        val down = awaitFirstDown(requireUnconsumed = false)
        var maxPointers = 1
        var moved = false
        var dragging = false
        var lastTime = down.uptimeMillis
        while (true) {
            val waitingForHold = !moved && !dragging && maxPointers == 1
            // A resting finger still reports tiny moves; the hold counts from the touch, not from
            // the last event, or it never ends (device test, 16 October).
            val holdLeft = LONG_PRESS_MS - (lastTime - down.uptimeMillis)
            var next =
                when {
                    !waitingForHold -> awaitPointerEvent()
                    holdLeft <= 0 -> null
                    else -> withTimeoutOrNull(holdLeft) { awaitPointerEvent() }
                }
            if (next == null) {
                // Held still: a drag starts.
                dragging = true
                actions.press()
                next = awaitPointerEvent()
            }
            val event = next
            event.changes.firstOrNull()?.let { lastTime = it.uptimeMillis }
            val pressed = event.changes.filter { it.pressed }
            if (pressed.isEmpty()) break
            maxPointers = maxOf(maxPointers, pressed.size)
            if (pressed.size == 1 && maxPointers == 1) {
                val change = pressed.first()
                if (!moved && (change.position - down.position).getDistance() > slop) moved = true
                if (moved || dragging) {
                    val delta = change.positionChange()
                    actions.move(delta.x, delta.y)
                }
            } else if (pressed.size >= 2) {
                val delta = pressed.fold(Offset.Zero) { sum, c -> sum + c.positionChange() } / pressed.size.toFloat()
                if (delta.getDistance() > 0f) {
                    moved = true
                    actions.scroll(delta.x, delta.y)
                }
            }
            event.changes.forEach { it.consume() }
        }
        when {
            dragging -> actions.release()
            moved -> Unit
            maxPointers >= 2 -> actions.rightClick()
            else -> actions.click()
        }
    }
}

/** In the air: a short touch clicks, a held finger lets the phone's turns move the pointer. */
private suspend fun PointerInputScope.airPad(actions: TouchpadActions) {
    awaitEachGesture {
        awaitFirstDown(requireUnconsumed = false).consume()
        val tapped = withTimeoutOrNull(TAP_MS) { waitForUpOrCancellation() } != null
        if (tapped) {
            actions.click()
        } else {
            actions.air(true)
            try {
                while (awaitPointerEvent().changes.any { it.pressed }) Unit
            } finally {
                actions.air(false)
            }
        }
    }
}

private const val TAP_MS = 180L
private const val LONG_PRESS_MS = 450L
private const val KEEP_CHARS = 40
