package com.fenpo.android.feature.remote.pcscreen

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class ScreenAreaTest {
    @Test
    fun thePhonesShapeIsKeptUpTo1920() {
        assertEquals(ScreenArea(864, 1920), ScreenArea.of(1080, 2400))
        assertEquals(ScreenArea(1920, 864), ScreenArea.of(2400, 1080))
        assertEquals(ScreenArea(1600, 720), ScreenArea.of(1600, 720))
        assertEquals(ScreenArea(1920, 1200), ScreenArea.of(2560, 1600))
    }

    @Test
    fun sidesAreEven() {
        for (side in 1001..1100) {
            val area = ScreenArea.of(side, 2337)!!
            assertEquals(0, area.width % 2)
            assertEquals(0, area.height % 2)
            assertTrue(area.height <= 1920)
        }
    }

    @Test
    fun aViewWithoutASizeIsNoScreen() {
        assertNull(ScreenArea.of(0, 0))
        assertNull(ScreenArea.of(1080, 0))
        assertNull(ScreenArea.of(-5, 100))
        assertNull(ScreenArea.of(200, 2400), "A sliver in split screen")
    }

    @Test
    fun aNearSizeReachesTheEdgesAndAnotherShapeDoesNot() {
        assertTrue(ScreenArea.alike(1600, 720, 2400, 1080))
        // The nearest one the PC's driver has.
        assertTrue(ScreenArea.alike(720, 1600, 1080, 2520))
        // Turned, and the new picture is still on its way.
        assertFalse(ScreenArea.alike(1600, 720, 1080, 2400))
        assertFalse(ScreenArea.alike(1600, 1200, 1812, 2176))
        assertFalse(ScreenArea.alike(0, 0, 1080, 2400))
    }
}
