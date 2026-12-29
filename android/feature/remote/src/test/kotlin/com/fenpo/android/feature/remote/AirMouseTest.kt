package com.fenpo.android.feature.remote

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class AirMouseTest {
    @Test
    fun turningRightAndUpMovesRightAndUp() {
        // Clockwise seen from above; the top edge comes up.
        val (dx, dy) = AirMouse.way(aroundX = 1f, aroundZ = -1f, seconds = 0.02f)
        assertTrue(dx > 0f)
        assertTrue(dy < 0f)
    }

    @Test
    fun aTremblingHandAndAGapMoveNothing() {
        assertEquals(0f to 0f, AirMouse.way(0.01f, -0.02f, 0.02f))
        assertEquals(0f to 0f, AirMouse.way(1f, 1f, 3f))
        assertEquals(0f to 0f, AirMouse.way(1f, 1f, 0f))
    }
}
