package com.fenpo.android.feature.mirror

import com.fenpo.android.feature.mirror.host.GuestKey
import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyCode
import com.fenpo.protocol.v1.PhoneKey
import com.fenpo.protocol.v1.ScreenGlobalAction
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class GuestKeyTest {
    @Test
    fun editsTheField() {
        assertEquals(GuestKey.InField(PhoneKey.PHONE_KEY_ENTER), GuestKey.of(PcKey(PcKeyCode.PC_KEY_CODE_ENTER)))
        assertEquals(GuestKey.InField(PhoneKey.PHONE_KEY_PASTE), GuestKey.of(PcKey(virtual_key = 0x56, ctrl = true)))
        assertEquals(GuestKey.Typed(" "), GuestKey.of(PcKey(PcKeyCode.PC_KEY_CODE_SPACE)))
    }

    @Test
    fun hasTheThreeButtons() {
        assertEquals(
            GuestKey.System(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_BACK),
            GuestKey.of(PcKey(PcKeyCode.PC_KEY_CODE_ESCAPE)),
        )
        assertEquals(
            GuestKey.System(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_HOME),
            GuestKey.of(PcKey(PcKeyCode.PC_KEY_CODE_WINDOWS)),
        )
        assertEquals(
            GuestKey.System(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_RECENTS),
            GuestKey.of(PcKey(PcKeyCode.PC_KEY_CODE_TAB, alt = true)),
        )
    }

    @Test
    fun leavesOutWhatOnlyAPcHas() {
        assertNull(GuestKey.of(PcKey(PcKeyCode.PC_KEY_CODE_TAB)))
        assertNull(GuestKey.of(PcKey(PcKeyCode.PC_KEY_CODE_F5)))
        assertNull(GuestKey.of(PcKey(virtual_key = 0x56)), "A letter without Ctrl comes as text")
        assertNull(GuestKey.of(PcKey(virtual_key = 0x57, ctrl = true)))
    }
}
