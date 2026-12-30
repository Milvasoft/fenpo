package com.fenpo.android.feature.transfers.photos

import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import org.junit.Test
import kotlin.math.abs
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PhotoThrowsTest {
    private val screen = Size(1000f, 2000f)
    private val middle = Offset(500f, 1000f)

    private fun thrown(
        x: Float,
        y: Float,
        from: Offset = middle,
    ) = PhotoThrows.of(from, Offset(x, y), screen)

    @Test
    fun straightUp() {
        val thrown = assertNotNull(thrown(0f, -4000f))
        assertEquals(0.5f, thrown.x)
        assertEquals(0f, thrown.angle)
        assertEquals(2f, thrown.speed)
    }

    @Test
    fun leavesWhereItsWayMeetsTheTopEdge() {
        val right = assertNotNull(thrown(1000f, -4000f))
        assertEquals(0.75f, right.x)
        assertTrue(abs(right.angle - 14.04f) < 0.01f, "${right.angle}")
        val left = assertNotNull(thrown(-3000f, -3000f, from = Offset(500f, 1500f)))
        assertEquals(0f, left.x, "Past the side counts as the corner")
        assertEquals(-45f, left.angle, 0.01f)
    }

    @Test
    fun aSlowDragGoesBack() {
        assertNull(thrown(0f, -1700f))
        assertNull(thrown(0f, 0f))
        assertNotNull(thrown(0f, -1900f))
    }

    @Test
    fun downAndSidewaysAreNoThrow() {
        assertNull(thrown(0f, 6000f))
        assertNull(thrown(6000f, -1000f))
    }

    @Test
    fun aVeryHardFlickStaysWithinTheProtocol() {
        val velocity = Offset(0f, -40_000f)
        val thrown = assertNotNull(PhotoThrows.of(middle, velocity, screen))
        assertEquals(8f, thrown.speed)
        assertEquals(Offset(0f, -16_000f), PhotoThrows.flight(velocity, thrown, screen))
    }

    @Test
    fun fliesUntilNothingOfItIsLeft() {
        val photo = Rect(200f, 600f, 800f, 1400f)
        assertEquals(0.7f, PhotoThrows.timeToLeave(photo, Offset(0f, -2000f), screen))
        assertEquals(0.1f, PhotoThrows.timeToLeave(photo, Offset(8000f, -4000f), screen), "Over the side first")
        assertEquals(0.1f, PhotoThrows.timeToLeave(photo, Offset(-8000f, -4000f), screen))
    }
}
