package com.fenpo.android.feature.remote.pad

import android.view.KeyEvent
import android.view.MotionEvent
import com.fenpo.protocol.v1.PadButton
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class RealPadTest {
    private val pad = RealPad()

    private fun axes(vararg values: Pair<Int, Float>) = pad.axes { axis -> values.toMap()[axis] ?: 0f }

    @Test
    fun buttonsAreHeldUntilTheyAreLetGo() {
        assertTrue(pad.key(KeyEvent.KEYCODE_BUTTON_B, down = true))
        assertTrue(pad.key(KeyEvent.KEYCODE_BUTTON_MODE, down = true))
        assertEquals(PadButton.PAD_BUTTON_B.value or PadButton.PAD_BUTTON_GUIDE.value, pad.reading.buttons)
        pad.key(KeyEvent.KEYCODE_BUTTON_B, down = false)
        assertEquals(PadButton.PAD_BUTTON_GUIDE.value, pad.reading.buttons)
        assertFalse(pad.key(KeyEvent.KEYCODE_BACK, down = true), "Back is the phone's")
        pad.clear()
        assertTrue(pad.reading.resting)
    }

    @Test
    fun upIsPositiveOnThePc() {
        axes(MotionEvent.AXIS_Y to -1f, MotionEvent.AXIS_Z to 1f, MotionEvent.AXIS_X to 0.05f)
        val reading = pad.reading
        assertEquals(1f, reading.leftY, 0.01f)
        assertEquals(1f, reading.rightX, 0.01f)
        axes(MotionEvent.AXIS_X to 0.05f)
        assertTrue(pad.reading.resting, "A stick that rests a little beside its middle")
    }

    @Test
    fun theCrossComesAsAnAxisOrAsKeys() {
        axes(MotionEvent.AXIS_HAT_X to -1f, MotionEvent.AXIS_HAT_Y to 1f)
        assertEquals(PadButton.PAD_BUTTON_LEFT.value or PadButton.PAD_BUTTON_DOWN.value, pad.reading.buttons)
        axes()
        pad.key(KeyEvent.KEYCODE_DPAD_UP, down = true)
        assertEquals(PadButton.PAD_BUTTON_UP.value, pad.reading.buttons)
    }

    @Test
    fun aTriggerIsAnAxisWhereThereIsOne() {
        pad.key(KeyEvent.KEYCODE_BUTTON_L2, down = true)
        assertEquals(1f, pad.reading.leftTrigger, "Only a key")
        axes(MotionEvent.AXIS_BRAKE to 0.4f, MotionEvent.AXIS_RTRIGGER to 0.7f)
        assertEquals(0.4f, pad.reading.leftTrigger)
        assertEquals(0.7f, pad.reading.rightTrigger)
    }
}
