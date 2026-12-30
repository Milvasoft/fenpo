package com.fenpo.android.feature.remote

import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyCode
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class HeldKeysTest {
    @Test
    fun aLetterWithCtrlIsAKey() {
        assertEquals(PcKey(virtual_key = 0x43, ctrl = true), HeldKeys(ctrl = true).chord("c"))
        assertEquals(PcKey(virtual_key = 0x31, alt = true, shift = true), HeldKeys(alt = true, shift = true).chord("1"))
    }

    @Test
    fun everythingElseStaysText() {
        assertNull(HeldKeys().chord("c"))
        assertNull(HeldKeys(shift = true).chord("c"))
        assertNull(HeldKeys(ctrl = true).chord("ş"))
        assertNull(HeldKeys(ctrl = true).chord("copy"))
        assertNull(HeldKeys(ctrl = true).chord(""))
    }

    @Test
    fun heldKeysJoinTheOnesOfTheKey() {
        val tab = PcKey(code = PcKeyCode.PC_KEY_CODE_TAB, alt = true)
        assertEquals(tab.copy(shift = true), HeldKeys(shift = true).with(tab))
    }

    @Test
    fun shortcutsAreWindowsOwn() {
        assertEquals(PcKey(virtual_key = 0x56, ctrl = true), PcShortcut.PASTE.key)
        assertEquals(PcKey(virtual_key = 0x73, alt = true), PcShortcut.CLOSE_WINDOW.key)
        assertEquals(0x7B, functionKey(12))
    }
}
