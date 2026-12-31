package com.fenpo.android.feature.mirror

import com.fenpo.protocol.v1.PhoneEdge
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PhonePointerTest {
    private val pointer = PhonePointer(1000f, 2000f, density = 2f)

    @Test
    fun comesInAtTheEdgeTheMouseLeftThePc() {
        pointer.enter(PhoneEdge.PHONE_EDGE_LEFT, at = 0.25f)
        assertEquals(24f, pointer.x)
        assertEquals(500f, pointer.y)
        pointer.enter(PhoneEdge.PHONE_EDGE_RIGHT, at = 9f)
        assertEquals(976f, pointer.x)
        assertEquals(1999f, pointer.y)
        pointer.enter(PhoneEdge.PHONE_EDGE_LEFT, at = Float.NaN)
        assertEquals(1000f, pointer.y)
    }

    @Test
    fun goesBackOnlyWhenPushedOverTheSameEdge() {
        pointer.enter(PhoneEdge.PHONE_EDGE_LEFT, at = 0.5f)
        assertFalse(pointer.move(-20f, 0f, held = false), "At the edge, not yet through it")
        assertEquals(0f, pointer.x)
        assertFalse(pointer.move(5f, 0f, held = false))
        assertFalse(pointer.move(-15f, 0f, held = false), "Moving away starts again")
        assertTrue(pointer.move(-20f, 100f, held = false))
        assertEquals(0.6f, pointer.part, 0.001f)

        pointer.enter(PhoneEdge.PHONE_EDGE_LEFT, at = 0.5f)
        assertFalse(pointer.move(4000f, 0f, held = false), "The other edge is only an edge")
        assertEquals(999f, pointer.x)
    }

    @Test
    fun comesInAndGoesBackAtTheTopAndTheBottomToo() {
        pointer.enter(PhoneEdge.PHONE_EDGE_TOP, at = 0.25f)
        assertEquals(250f, pointer.x)
        assertEquals(24f, pointer.y)
        assertFalse(pointer.move(-3000f, 0f, held = false), "The side is only an edge")
        assertTrue(pointer.move(300f, -40f, held = false))
        assertEquals(0.6f, pointer.part, 0.001f)

        pointer.enter(PhoneEdge.PHONE_EDGE_BOTTOM, at = 0.5f)
        assertEquals(500f, pointer.x)
        assertEquals(1976f, pointer.y)
        assertFalse(pointer.move(0f, -4000f, held = false), "The other edge is only an edge")
        assertFalse(pointer.move(0f, 1100f, held = true), "A drag does not end there")
        assertTrue(pointer.move(0f, 40f, held = false))
        assertEquals(0.5f, pointer.part, 0.001f)
    }

    @Test
    fun anEdgeThePcDoesNotNameIsTheLeftOne() {
        pointer.enter(PhoneEdge.PHONE_EDGE_UNSPECIFIED, at = 0.5f)
        assertEquals(24f, pointer.x)
        assertTrue(pointer.move(-40f, 0f, held = false))
    }

    @Test
    fun aDragDoesNotEndAtTheEdge() {
        pointer.enter(PhoneEdge.PHONE_EDGE_RIGHT, at = 0.5f)
        assertFalse(pointer.move(3000f, 0f, held = true))
        assertFalse(pointer.move(10f, 0f, held = false))
        assertTrue(pointer.move(20f, 0f, held = false))
    }

    @Test
    fun nonsenseDoesNotMoveIt() {
        pointer.enter(PhoneEdge.PHONE_EDGE_LEFT, at = 0.5f)
        assertFalse(pointer.move(Float.NaN, Float.NEGATIVE_INFINITY, held = false))
        assertEquals(24f, pointer.x)
        pointer.resize(100f, 200f)
        assertEquals(199f, pointer.y)
    }

    private val touches = PointerTouches(density = 2f)

    private fun PointerTouches.run(): List<TouchPart> = generateSequence { next()?.also { done(true) } }.toList()

    @Test
    fun aClickIsATapAndAHeldButtonStaysDown() {
        touches.press(10f, 20f)
        val down = assertNotNull(touches.next())
        assertTrue(down.first && !down.last)
        assertNull(touches.next(), "One after the other")
        touches.done(true)
        assertNull(touches.next(), "Held: the finger just stays")
        touches.release()
        assertEquals(listOf(TouchPart(10f, 20f, 10f, 20f, 16, first = false, last = true)), touches.run())
        assertTrue(touches.run().isEmpty())
    }

    @Test
    fun aDragFollowsThePointerInPieces() {
        touches.press(0f, 0f)
        touches.next()
        touches.drag(5f, 0f)
        touches.drag(9f, 3f)
        touches.done(true)
        assertEquals(listOf(TouchPart(0f, 0f, 9f, 3f, 16, first = false, last = false)), touches.run())
        touches.drag(10f, 3f)
        touches.release()
        assertEquals(listOf(TouchPart(9f, 3f, 10f, 3f, 16, first = false, last = true)), touches.run())
    }

    @Test
    fun quickClicksWaitForEachOther() {
        repeat(2) {
            touches.press(1f, 1f)
            touches.release()
        }
        val parts = touches.run()
        assertEquals(2, parts.size)
        assertTrue(parts.all { it.first && it.last })
        repeat(50) {
            touches.press(1f, 1f)
            touches.release()
        }
        assertEquals(8, touches.run().size)
    }

    @Test
    fun aBrokenTouchIsGivenUp() {
        touches.press(1f, 1f)
        touches.next()
        touches.done(false)
        assertFalse(touches.holding)
        touches.drag(50f, 50f)
        touches.release()
        assertTrue(touches.run().isEmpty())
        touches.press(2f, 2f)
        assertTrue(assertNotNull(touches.next()).first)
    }

    @Test
    fun theWheelSwipesTheOtherWayAndStaysInside() {
        touches.wheel(0f, 1f, 500f, 1000f, 1000f, 2000f)
        touches.wheel(0f, 1f, 500f, 1000f, 1000f, 2000f)
        val swipe = touches.run().single()
        assertEquals(500f, swipe.fromX)
        assertEquals(-288f, swipe.toY - swipe.fromY)

        touches.wheel(0f, 1f, 500f, 10f, 1000f, 2000f)
        val fromTop = touches.run().single()
        assertEquals(96f, fromTop.toY)
        assertEquals(240f, fromTop.fromY)

        touches.wheel(0f, 1e9f, 500f, 1000f, 1000f, 2000f)
        val far = touches.run().single()
        assertTrue(far.fromY <= 1904f && far.toY >= 96f)
        touches.wheel(Float.NaN, 0f, 0f, 0f, 1000f, 2000f)
        assertTrue(touches.run().isEmpty())
    }
}
