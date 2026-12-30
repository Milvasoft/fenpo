package com.fenpo.android.feature.remote

import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyCode

/** Ctrl, Alt and Shift tapped on the phone: they stay down for the next key and are let go after it. */
internal data class HeldKeys(
    val ctrl: Boolean = false,
    val alt: Boolean = false,
    val shift: Boolean = false,
) {
    fun with(key: PcKey): PcKey = key.copy(ctrl = key.ctrl || ctrl, alt = key.alt || alt, shift = key.shift || shift)

    /**
     * What a typed letter or digit becomes, or `null` when it goes as text: no key has it, or neither Ctrl nor
     * Alt is held.
     */
    fun chord(typed: String): PcKey? {
        val char = typed.singleOrNull()?.uppercaseChar()
        // Windows names the keys of letters and digits after them.
        if (char == null || !(ctrl || alt) || (char !in 'A'..'Z' && char !in '0'..'9')) return null
        return with(PcKey(virtual_key = char.code))
    }
}

/** Combinations people use on a PC, as one touch each. */
internal enum class PcShortcut(
    val label: Int,
    val key: PcKey,
) {
    COPY(R.string.shortcut_copy, PcKey(virtual_key = 'C'.code, ctrl = true)),
    PASTE(R.string.shortcut_paste, PcKey(virtual_key = 'V'.code, ctrl = true)),
    CUT(R.string.shortcut_cut, PcKey(virtual_key = 'X'.code, ctrl = true)),
    UNDO(R.string.shortcut_undo, PcKey(virtual_key = 'Z'.code, ctrl = true)),
    SELECT_ALL(R.string.shortcut_select_all, PcKey(virtual_key = 'A'.code, ctrl = true)),
    SWITCH_WINDOW(R.string.shortcut_switch, PcKey(code = PcKeyCode.PC_KEY_CODE_TAB, alt = true)),
    CLOSE_WINDOW(R.string.shortcut_close, PcKey(virtual_key = functionKey(4), alt = true)),
    DESKTOP(R.string.shortcut_desktop, PcKey(virtual_key = 'D'.code, win = true)),
    TASK_MANAGER(R.string.shortcut_tasks, PcKey(code = PcKeyCode.PC_KEY_CODE_ESCAPE, ctrl = true, shift = true)),
}

/** Windows' code of F1 to F12. */
internal fun functionKey(number: Int) = F1 + number - 1

private const val F1 = 0x70
