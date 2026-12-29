package com.fenpo.android.core.connection.phonesettings

import org.junit.Test
import kotlin.math.abs
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class LevelsTest {
    @Test
    fun volumesGoThereAndBack() {
        for (max in listOf(7, 15, 25)) {
            for (step in 0..max) assertEquals(step, Levels.stepOf(Levels.percentOf(step, 0, max), 0, max))
        }
        assertEquals(0, Levels.percentOf(1, 1, 7))
        assertEquals(100, Levels.percentOf(7, 1, 7))
        assertEquals(1, Levels.stepOf(0, 1, 7))
    }

    @Test
    fun aLittleSoundIsNotSilence() {
        assertEquals(1, Levels.stepOf(3, 0, 7))
        assertEquals(0, Levels.stepOf(0, 0, 7))
    }

    @Test
    fun nonsenseStaysInRange() {
        assertEquals(7, Levels.stepOf(400, 0, 7))
        assertEquals(0, Levels.stepOf(-3, 0, 7))
        assertEquals(100, Levels.percentOf(99, 0, 7))
        assertEquals(0, Levels.percentOf(3, 3, 3))
        assertEquals(255, Levels.brightnessOf(4000))
        assertEquals(1, Levels.brightnessOf(-1))
    }

    @Test
    fun brightnessFollowsTheEye() {
        assertEquals(0, Levels.sliderOf(1))
        assertEquals(100, Levels.sliderOf(255))
        // Half the slider is a twelfth of the light.
        assertEquals(22, Levels.brightnessOf(50))
        for (slider in 20..100 step 5) {
            assertTrue(abs(slider - Levels.sliderOf(Levels.brightnessOf(slider))) <= 1, "$slider")
        }
    }
}
