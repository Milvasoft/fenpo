package com.fenpo.android.feature.remote.pad

import com.fenpo.protocol.v1.PadRumble
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PadRumblesTest {
    private val rumbles = PadRumbles()

    private fun next(
        strong: Float,
        weak: Float,
        at: Long,
    ) = rumbles.next(PadRumble(strong = strong, weak = weak), at)

    @Test
    fun theMotorStartsAnewOnlyForAChangeOrAfterASecond() {
        assertEquals(128, next(0.5f, 0f, 10_000))
        assertNull(next(0.52f, 0f, 10_033))
        assertEquals(255, next(1f, 0f, 10_066))
        assertNull(next(1f, 0f, 10_900))
        assertEquals(255, next(1f, 0f, 11_066))
        assertEquals(0, next(0f, 0f, 11_100))
        assertNull(next(0f, 0f, 11_133))
    }

    @Test
    fun itEndsByItself() {
        next(1f, 0f, 10_000)
        assertTrue(rumbles.shaking(11_999))
        assertFalse(rumbles.shaking(12_000))
        assertNull(next(0f, 0f, 12_500), "Nothing to stop")
        assertEquals(255, next(1f, 0f, 12_600))
    }

    @Test
    fun whateverThePcSaysStaysInBounds() {
        assertEquals(255, next(40f, 0f, 10_000))
        assertEquals(0, next(Float.NaN, -3f, 10_100))
        assertTrue(next(0f, 1f, 10_200)!! in 170..190)
    }
}
