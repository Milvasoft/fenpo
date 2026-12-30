package com.fenpo.android.feature.remote.pad

import org.junit.Test
import kotlin.math.hypot
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class PadReadingTest {
    @Test
    fun aroundTheMiddleAStickIsStill() {
        assertEquals(StickTilt.MIDDLE, StickTilt.of(0.1f, 0f, 0.12f))
        assertEquals(StickTilt.MIDDLE, StickTilt.of(0f, 0f, 0f))
        assertEquals(StickTilt.MIDDLE, StickTilt.of(Float.NaN, 1f, 0.12f))
        assertEquals(StickTilt.MIDDLE, StickTilt.of(Float.POSITIVE_INFINITY, 1f, 0.12f))
    }

    @Test
    fun behindTheDeadZoneItBeginsAtNothing() {
        val tilt = StickTilt.of(0.13f, 0f, 0.12f)
        assertTrue(tilt.x in 0.001f..0.05f, "$tilt")
        assertEquals(0.5f, StickTilt.of(0.56f, 0f, 0.12f).x, 0.001f)
    }

    @Test
    fun itGoesNoFartherThanItsRing() {
        val tilt = StickTilt.of(3f, -4f, 0.12f)
        assertEquals(1f, hypot(tilt.x, tilt.y), 0.001f)
        assertEquals(0.6f, tilt.x, 0.001f)
        assertEquals(-0.8f, tilt.y, 0.001f)
    }

    @Test
    fun twoControllersAddUp() {
        val screen = PadReading(buttons = 1, leftX = 0.2f, rightTrigger = 1f)
        val real = PadReading(buttons = 8, leftX = -0.9f, leftY = 0.1f, rightTrigger = 0.4f)
        assertEquals(PadReading(buttons = 9, leftX = -0.9f, leftY = 0.1f, rightTrigger = 1f), screen + real)
        assertEquals(screen + real, real + screen)
    }

    @Test
    fun onlyKnownButtonsAndSizesGoOut() {
        val state = PadReading(buttons = -1, leftX = 5f, leftY = Float.NaN, leftTrigger = -2f).toState()
        assertEquals(0x7FFF, state.buttons)
        assertEquals(1f, state.left_x)
        assertEquals(0f, state.left_y)
        assertEquals(0f, state.left_trigger)
    }

    @Test
    fun onlyAButtonThatGoesDownIsFelt() {
        assertTrue(PadReading(buttons = 3).pressedSince(PadReading(buttons = 1)))
        assertTrue(PadReading(leftTrigger = 1f).pressedSince(PadReading.REST))
        assertFalse(PadReading(buttons = 1, leftX = 1f).pressedSince(PadReading(buttons = 3)))
    }
}
