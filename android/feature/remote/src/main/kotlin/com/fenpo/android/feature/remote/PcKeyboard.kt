package com.fenpo.android.feature.remote

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.DropdownMenu
import androidx.compose.material3.DropdownMenuItem
import androidx.compose.material3.FilledTonalButton
import androidx.compose.material3.FilterChip
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.OutlinedTextField
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyCode
import java.util.Locale

/** The keys a phone's keyboard lacks and the field that types on the PC. Ctrl, Alt and Shift count for both. */
@Composable
internal fun PcKeyboard(
    onText: (String) -> Unit,
    onKey: (PcKey) -> Unit,
    onMiddleClick: () -> Unit,
    modifier: Modifier = Modifier,
    onDictate: (() -> Unit)? = null,
    takesFocus: Boolean = false,
) {
    var held by remember { mutableStateOf(HeldKeys()) }
    val press = { key: PcKey ->
        onKey(held.with(key))
        held = HeldKeys()
    }
    Column(modifier) {
        KeyRow(
            held = held,
            onHold = { held = it },
            onKey = press,
            onShortcut = {
                held = HeldKeys()
                onKey(it)
            },
            onMiddleClick = onMiddleClick,
        )
        TypingField(
            onText = {
                // Text, not the key: where a letter lies differs between keyboards.
                onText(if (held.shift) it.uppercase(Locale.getDefault()) else it)
                held = HeldKeys()
            },
            onKey = { press(PcKey(code = it)) },
            onChord = { typed ->
                val key = held.chord(typed)
                if (key != null) press(key)
                key != null
            },
            onDictate = onDictate,
            takesFocus = takesFocus,
        )
    }
}

@Composable
private fun KeyRow(
    held: HeldKeys,
    onHold: (HeldKeys) -> Unit,
    onKey: (PcKey) -> Unit,
    onShortcut: (PcKey) -> Unit,
    onMiddleClick: () -> Unit,
) {
    Row(
        modifier =
            Modifier
                .fillMaxWidth()
                .horizontalScroll(rememberScrollState())
                .padding(horizontal = 16.dp, vertical = 8.dp),
        horizontalArrangement = Arrangement.spacedBy(8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Held(R.string.key_ctrl, held.ctrl) { onHold(held.copy(ctrl = !held.ctrl)) }
        Held(R.string.key_alt, held.alt) { onHold(held.copy(alt = !held.alt)) }
        Held(R.string.key_shift, held.shift) { onHold(held.copy(shift = !held.shift)) }
        KeyMenu(stringResource(R.string.key_shortcuts)) { close ->
            PcShortcut.entries.forEach { shortcut ->
                DropdownMenuItem(
                    text = { Text(stringResource(shortcut.label)) },
                    onClick = {
                        close()
                        onShortcut(shortcut.key)
                    },
                )
            }
            DropdownMenuItem(
                text = { Text(stringResource(R.string.shortcut_middle_click)) },
                onClick = {
                    close()
                    onMiddleClick()
                },
            )
        }
        KEYS.forEach { (code, label) ->
            FilledTonalButton(onClick = { onKey(PcKey(code = code)) }) { Text(stringResource(label)) }
        }
        KeyMenu(stringResource(R.string.key_functions)) { close ->
            (1..FUNCTION_KEYS).forEach { number ->
                DropdownMenuItem(
                    text = { Text("F$number") },
                    onClick = {
                        close()
                        onKey(PcKey(virtual_key = functionKey(number)))
                    },
                )
            }
        }
    }
}

@Composable
private fun Held(
    label: Int,
    on: Boolean,
    onClick: () -> Unit,
) = FilterChip(selected = on, onClick = onClick, label = { Text(stringResource(label)) })

@Composable
private fun KeyMenu(
    label: String,
    items: @Composable (close: () -> Unit) -> Unit,
) {
    var open by remember { mutableStateOf(false) }
    Box {
        FilledTonalButton(onClick = { open = true }) { Text(label) }
        DropdownMenu(expanded = open, onDismissRequest = { open = false }) { items { open = false } }
    }
}

/**
 * Typing goes out as it happens: added characters as text, removed ones as Backspace.
 *
 * @param onChord Takes a character as a key combination; `true` when it was one, and it stays out of the field.
 */
@Composable
private fun TypingField(
    onText: (String) -> Unit,
    onKey: (PcKeyCode) -> Unit,
    onChord: (String) -> Boolean,
    onDictate: (() -> Unit)?,
    takesFocus: Boolean,
) {
    var value by remember { mutableStateOf("") }
    val focus = remember { FocusRequester() }
    if (takesFocus) LaunchedEffect(focus) { focus.requestFocus() }
    OutlinedTextField(
        value = value,
        onValueChange = { next ->
            val common = value.commonPrefixWith(next).length
            val added = next.substring(common)
            if (common < value.length || !onChord(added)) {
                repeat(value.length - common) { onKey(PcKeyCode.PC_KEY_CODE_BACKSPACE) }
                if (added.isNotEmpty()) onText(added)
                value = next.takeLast(KEEP_CHARS)
            }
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

private val KEYS =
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
        PcKeyCode.PC_KEY_CODE_DELETE to R.string.key_delete,
        PcKeyCode.PC_KEY_CODE_HOME to R.string.key_home,
        PcKeyCode.PC_KEY_CODE_END to R.string.key_end,
        PcKeyCode.PC_KEY_CODE_PAGE_UP to R.string.key_page_up,
        PcKeyCode.PC_KEY_CODE_PAGE_DOWN to R.string.key_page_down,
    )

private const val FUNCTION_KEYS = 12
private const val KEEP_CHARS = 40
