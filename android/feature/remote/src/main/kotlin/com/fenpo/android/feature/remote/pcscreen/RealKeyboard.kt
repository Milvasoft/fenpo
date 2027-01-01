package com.fenpo.android.feature.remote.pcscreen

import android.view.InputDevice
import android.view.KeyCharacterMap
import android.view.KeyEvent
import com.fenpo.android.feature.remote.functionKey
import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyCode
import com.fenpo.protocol.v1.PcKeyPhase

/**
 * A key of a keyboard that is attached to this device.
 *
 * @property written What it writes here with the keys held beside it, as [KeyEvent.getUnicodeChar] says; 0 for nothing.
 * @property plain What it writes alone.
 * @property alt The left Alt; the right one is [altGr].
 */
internal data class KeyStroke(
    val code: Int,
    val down: Boolean = true,
    val written: Int = 0,
    val plain: Int = written,
    val ctrl: Boolean = false,
    val alt: Boolean = false,
    val altGr: Boolean = false,
    val shift: Boolean = false,
    val meta: Boolean = false,
    val mouse: Boolean = false,
) {
    companion object {
        /** `null` for keys of the keyboard on the screen, which types into the field there. */
        fun of(event: KeyEvent): KeyStroke? {
            val typed = event.device?.isVirtual == false && event.flags and KeyEvent.FLAG_SOFT_KEYBOARD == 0
            if (!typed || event.action !in setOf(KeyEvent.ACTION_DOWN, KeyEvent.ACTION_UP)) return null
            return KeyStroke(
                code = event.keyCode,
                down = event.action == KeyEvent.ACTION_DOWN,
                written = event.unicodeChar,
                plain = event.getUnicodeChar(0),
                ctrl = event.isCtrlPressed,
                alt = event.metaState and KeyEvent.META_ALT_LEFT_ON != 0,
                altGr = event.metaState and KeyEvent.META_ALT_RIGHT_ON != 0,
                shift = event.isShiftPressed,
                meta = event.isMetaPressed,
                mouse = event.isFromMouse(),
            )
        }

        private fun KeyEvent.isFromMouse() = source and InputDevice.SOURCE_MOUSE == InputDevice.SOURCE_MOUSE
    }
}

/**
 * Types on the PC with the keyboard attached to this device, as if it were the PC's: characters go as text, as
 * this device's own layout writes them, every other key goes down and up when it does here. So Ctrl, Shift and
 * Alt are held there for the mouse too. What Android keeps for itself (volume, Back) stays here.
 */
internal class RealKeyboard(
    private val onText: (String) -> Unit,
    private val onKey: (PcKey) -> Unit,
) {
    /** What each key that is down here did; `null` when the PC holds nothing for it. */
    private val held = LinkedHashMap<Int, PcKey?>()
    private var accent = 0

    /**
     * @param phone The other side is a phone: it has no keys to hold, and takes a combination as one.
     * @return Whether the key was for the other side.
     */
    fun take(
        stroke: KeyStroke,
        phone: Boolean = false,
    ): Boolean {
        if (!stroke.down) {
            if (stroke.code !in held) return false
            held.remove(stroke.code)?.let { onKey(it.copy(phase = PcKeyPhase.PC_KEY_PHASE_UP)) }
            return true
        }
        val modifier = MODIFIERS[stroke.code]
        return when {
            modifier != null -> modifier(stroke.code, modifier, phone)
            stroke.mouse -> SIDE_BUTTONS[stroke.code]?.let { press(stroke, it, phone) } ?: false
            else -> typed(stroke, phone)
        }
    }

    /** Nobody types here any more: nothing stays down on the PC. */
    fun letGo() {
        held.values
            .filterNotNull()
            .reversed()
            .forEach { onKey(it.copy(phase = PcKeyPhase.PC_KEY_PHASE_UP)) }
        held.clear()
        accent = 0
    }

    private fun modifier(
        code: Int,
        virtualKey: Int,
        phone: Boolean,
    ): Boolean {
        if (code in held) return true
        // The right Alt writes characters here; held on the PC it would turn them into menu keys.
        val key = PcKey(virtual_key = virtualKey).takeUnless { phone || code == KeyEvent.KEYCODE_ALT_RIGHT }
        held[code] = key
        key?.let { onKey(it.copy(phase = PcKeyPhase.PC_KEY_PHASE_DOWN)) }
        return true
    }

    private fun typed(
        stroke: KeyStroke,
        phone: Boolean,
    ): Boolean {
        val waiting = accent != 0 && stroke.code == KeyEvent.KEYCODE_SPACE
        val key = KEYS[stroke.code]
        val combined = stroke.ctrl || stroke.alt || stroke.meta
        return when {
            key != null && !waiting -> press(stroke, key, phone)
            !combined && write(stroke.written) -> true.also { held[stroke.code] = null }
            else -> combination(stroke)?.let { press(stroke, it, phone) } ?: false
        }
    }

    private fun press(
        stroke: KeyStroke,
        key: PcKey,
        phone: Boolean,
    ): Boolean {
        accent = 0
        when {
            phone -> {
                onKey(key.copy(ctrl = stroke.ctrl, alt = stroke.alt || stroke.altGr, shift = stroke.shift))
                held[stroke.code] = null
            }

            // The PC does not hold the right Alt, see above.
            stroke.altGr -> {
                onKey(key.copy(alt = true))
                held[stroke.code] = null
            }

            // Again and again while it is held, as a keyboard does it.
            else -> {
                onKey(key.copy(phase = PcKeyPhase.PC_KEY_PHASE_DOWN))
                held[stroke.code] = key
            }
        }
        return true
    }

    /** Writes [char]; an accent waits for its letter. */
    private fun write(char: Int): Boolean {
        val before = accent
        when {
            char and KeyCharacterMap.COMBINING_ACCENT != 0 -> {
                if (before != 0) onText(textOf(before))
                accent = char and KeyCharacterMap.COMBINING_ACCENT_MASK
                return true
            }

            char == 0 || Character.isISOControl(char) -> {
                return false
            }
        }
        accent = 0
        val together = if (before == 0) 0 else KeyCharacterMap.getDeadChar(before, char)
        onText(
            when {
                before == 0 -> textOf(char)
                together != 0 -> textOf(together)
                char == ' '.code -> textOf(before)
                else -> textOf(before) + textOf(char)
            },
        )
        return true
    }

    private fun textOf(char: Int) = String(Character.toChars(char))

    private companion object {
        // Windows' virtual-key codes.
        const val SHIFT = 0x10
        const val CONTROL = 0x11
        const val ALT = 0x12
        const val WINDOWS = 0x5B
        const val SIGNS = 0xBA
        const val PLUS = 0xBB
        const val COMMA = 0xBC
        const val MINUS = 0xBD
        const val PERIOD = 0xBE
        const val SLASH = 0xBF
        const val GRAVE = 0xC0
        const val LEFT_BRACKET = 0xDB
        const val BACKSLASH = 0xDC
        const val RIGHT_BRACKET = 0xDD
        const val QUOTE = 0xDE

        val MODIFIERS =
            mapOf(
                KeyEvent.KEYCODE_SHIFT_LEFT to SHIFT,
                KeyEvent.KEYCODE_SHIFT_RIGHT to SHIFT,
                KeyEvent.KEYCODE_CTRL_LEFT to CONTROL,
                KeyEvent.KEYCODE_CTRL_RIGHT to CONTROL,
                KeyEvent.KEYCODE_ALT_LEFT to ALT,
                KeyEvent.KEYCODE_ALT_RIGHT to ALT,
                KeyEvent.KEYCODE_META_LEFT to WINDOWS,
                KeyEvent.KEYCODE_META_RIGHT to WINDOWS,
            )

        /** The buttons at a mouse's side, which Android reports as keys: the browser's back and forward. */
        val SIDE_BUTTONS =
            mapOf(
                KeyEvent.KEYCODE_BACK to PcKey(virtual_key = 0xA6),
                KeyEvent.KEYCODE_FORWARD to PcKey(virtual_key = 0xA7),
            )

        val KEYS =
            mapOf(
                KeyEvent.KEYCODE_ENTER to PcKeyCode.PC_KEY_CODE_ENTER,
                KeyEvent.KEYCODE_NUMPAD_ENTER to PcKeyCode.PC_KEY_CODE_ENTER,
                KeyEvent.KEYCODE_DEL to PcKeyCode.PC_KEY_CODE_BACKSPACE,
                KeyEvent.KEYCODE_FORWARD_DEL to PcKeyCode.PC_KEY_CODE_DELETE,
                KeyEvent.KEYCODE_TAB to PcKeyCode.PC_KEY_CODE_TAB,
                KeyEvent.KEYCODE_ESCAPE to PcKeyCode.PC_KEY_CODE_ESCAPE,
                KeyEvent.KEYCODE_SPACE to PcKeyCode.PC_KEY_CODE_SPACE,
                KeyEvent.KEYCODE_DPAD_LEFT to PcKeyCode.PC_KEY_CODE_LEFT,
                KeyEvent.KEYCODE_DPAD_RIGHT to PcKeyCode.PC_KEY_CODE_RIGHT,
                KeyEvent.KEYCODE_DPAD_UP to PcKeyCode.PC_KEY_CODE_UP,
                KeyEvent.KEYCODE_DPAD_DOWN to PcKeyCode.PC_KEY_CODE_DOWN,
                KeyEvent.KEYCODE_PAGE_UP to PcKeyCode.PC_KEY_CODE_PAGE_UP,
                KeyEvent.KEYCODE_PAGE_DOWN to PcKeyCode.PC_KEY_CODE_PAGE_DOWN,
                KeyEvent.KEYCODE_MOVE_HOME to PcKeyCode.PC_KEY_CODE_HOME,
                KeyEvent.KEYCODE_MOVE_END to PcKeyCode.PC_KEY_CODE_END,
            ).mapValues { PcKey(code = it.value) } +
                (KeyEvent.KEYCODE_F1..KeyEvent.KEYCODE_F12).associateWith {
                    PcKey(virtual_key = functionKey(it - KeyEvent.KEYCODE_F1 + 1))
                } +
                mapOf(
                    KeyEvent.KEYCODE_INSERT to 0x2D,
                    KeyEvent.KEYCODE_SYSRQ to 0x2C,
                    KeyEvent.KEYCODE_BREAK to 0x13,
                    KeyEvent.KEYCODE_MENU to 0x5D,
                ).mapValues { PcKey(virtual_key = it.value) }

        /** What the number pad does while it writes no digits. */
        val PAD_KEYS =
            mapOf(
                KeyEvent.KEYCODE_NUMPAD_0 to PcKey(virtual_key = 0x2D),
                KeyEvent.KEYCODE_NUMPAD_1 to PcKey(code = PcKeyCode.PC_KEY_CODE_END),
                KeyEvent.KEYCODE_NUMPAD_2 to PcKey(code = PcKeyCode.PC_KEY_CODE_DOWN),
                KeyEvent.KEYCODE_NUMPAD_3 to PcKey(code = PcKeyCode.PC_KEY_CODE_PAGE_DOWN),
                KeyEvent.KEYCODE_NUMPAD_4 to PcKey(code = PcKeyCode.PC_KEY_CODE_LEFT),
                KeyEvent.KEYCODE_NUMPAD_6 to PcKey(code = PcKeyCode.PC_KEY_CODE_RIGHT),
                KeyEvent.KEYCODE_NUMPAD_7 to PcKey(code = PcKeyCode.PC_KEY_CODE_HOME),
                KeyEvent.KEYCODE_NUMPAD_8 to PcKey(code = PcKeyCode.PC_KEY_CODE_UP),
                KeyEvent.KEYCODE_NUMPAD_9 to PcKey(code = PcKeyCode.PC_KEY_CODE_PAGE_UP),
                KeyEvent.KEYCODE_NUMPAD_DOT to PcKey(code = PcKeyCode.PC_KEY_CODE_DELETE),
            )

        /** Signs whose key Windows names after them, on every layout. */
        val NAMED = mapOf('+' to PLUS, '=' to PLUS, ',' to COMMA, '-' to MINUS, '.' to PERIOD)

        /** The others by where they lie. */
        val PLACES =
            mapOf(
                KeyEvent.KEYCODE_SEMICOLON to SIGNS,
                KeyEvent.KEYCODE_EQUALS to PLUS,
                KeyEvent.KEYCODE_COMMA to COMMA,
                KeyEvent.KEYCODE_MINUS to MINUS,
                KeyEvent.KEYCODE_PERIOD to PERIOD,
                KeyEvent.KEYCODE_SLASH to SLASH,
                KeyEvent.KEYCODE_GRAVE to GRAVE,
                KeyEvent.KEYCODE_LEFT_BRACKET to LEFT_BRACKET,
                KeyEvent.KEYCODE_BACKSLASH to BACKSLASH,
                KeyEvent.KEYCODE_RIGHT_BRACKET to RIGHT_BRACKET,
                KeyEvent.KEYCODE_APOSTROPHE to QUOTE,
            )

        /** The key for a combination such as Ctrl+C: by what is written on it, else by where it lies. */
        fun combination(stroke: KeyStroke): PcKey? {
            val sign =
                stroke.plain
                    .takeIf { it in 1..Char.MAX_VALUE.code }
                    ?.toChar()
                    ?.uppercaseChar()
            val virtualKey =
                when {
                    sign != null && (sign in 'A'..'Z' || sign in '0'..'9') -> sign.code
                    sign in NAMED -> NAMED[sign]
                    stroke.code in KeyEvent.KEYCODE_0..KeyEvent.KEYCODE_9 -> '0'.code + stroke.code - KeyEvent.KEYCODE_0
                    stroke.code in KeyEvent.KEYCODE_A..KeyEvent.KEYCODE_Z -> 'A'.code + stroke.code - KeyEvent.KEYCODE_A
                    else -> PLACES[stroke.code]
                }
            return virtualKey?.let { PcKey(virtual_key = it) } ?: PAD_KEYS[stroke.code]
        }
    }
}
