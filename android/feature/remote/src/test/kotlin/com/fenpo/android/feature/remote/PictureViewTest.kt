package com.fenpo.android.feature.remote

import com.fenpo.android.feature.remote.pcscreen.PictureView
import com.fenpo.android.feature.remote.pcscreen.TwoFingers
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull

class PictureViewTest {
    /** A 16:9 picture on a longer phone: 200 px of black on either side. */
    private val view = PictureView(2000f, 900f, 1920f, 1080f)

    private fun assertPlace(
        x: Float,
        y: Float,
        actual: Pair<Float, Float>?,
    ) {
        assertNotNull(actual)
        assertEquals(x, actual.first, 0.001f)
        assertEquals(y, actual.second, 0.001f)
    }

    @Test
    fun aFingerFindsItsPlaceInTheFittedPicture() {
        assertEquals(1600f, view.fittedWidth, 0.01f)
        assertPlace(0f, 0f, view.placeAt(200f, 0f))
        assertPlace(0.5f, 0.5f, view.placeAt(1000f, 450f))
        assertNull(view.placeAt(100f, 450f))
        assertPlace(0f, 0.5f, view.nearestTo(100f, 450f))
    }

    @Test
    fun zoomingKeepsThePlaceUnderTheFingers() {
        val before = view.placeAt(700f, 300f)
        val zoomed = view.zoomed(2f, 700f, 300f)
        assertEquals(2f, zoomed.zoom)
        assertPlace(before!!.first, before.second, zoomed.placeAt(700f, 300f))
    }

    @Test
    fun thePictureIsNeverPushedOut() {
        assertEquals(view, view.moved(500f, -500f))
        val far = view.zoomed(2f, 1000f, 450f).moved(10_000f, 10_000f)
        assertEquals(600f, far.panX)
        assertEquals(450f, far.panY)
        assertPlace(0f, 0f, far.placeAt(0f, 0f))
        // Small again: back in the middle.
        val small = far.zoomed(0.01f, 0f, 0f)
        assertEquals(1f, small.zoom)
        assertEquals(0f, small.panX)
        assertEquals(PictureView.MAX_ZOOM, view.zoomed(100f, 0f, 0f).zoom)
    }

    @Test
    fun theKeyboardLeavesThePictureInReach() {
        val low = view.zoomed(2f, 1000f, 450f).moved(0f, 450f).inView(2000f, 400f)
        assertPlace(0.5f, 0f, low.placeAt(1000f, 0f))
    }

    @Test
    fun nothingIsHitBeforeThereIsASize() {
        val none = PictureView(0f, 0f, 1920f, 1080f)
        assertNull(none.placeAt(0f, 0f))
        assertEquals(0f to 0f, none.nearestTo(5f, 5f))
    }

    @Test
    fun twoFingersScrollOrZoom() {
        assertEquals(TwoFingers.UNDECIDED, TwoFingers.of(spread = 5f, way = 8f, slop = 10f))
        assertEquals(TwoFingers.SCROLL, TwoFingers.of(spread = 5f, way = 20f, slop = 10f))
        assertEquals(TwoFingers.ZOOM, TwoFingers.of(spread = -30f, way = 20f, slop = 10f))
    }

    @Test
    fun thePointerIsPushedFinerInALargerPicture() {
        val large = view.zoomed(2f, 1000f, 450f)

        assertPlace(0.57f, 0.5f, view.pushed(0.5f to 0.5f, 80f, 0f))
        assertPlace(0.535f, 0.5f, large.pushed(0.5f to 0.5f, 80f, 0f))
        assertPlace(1f, 0f, view.pushed(0.5f to 0.5f, 9000f, -9000f))
    }

    @Test
    fun theLargerPictureGoesAlongWithThePointer() {
        val large = view.zoomed(2f, 1000f, 450f)
        val shown = large.showing(0.9f to 0.5f)

        assertEquals(large, large.showing(0.5f to 0.5f))
        // At the edge of the room kept around it.
        assertPlace(0.9f, 0.5f, shown.placeAt(1700f, 450f))
        assertEquals(view, view.showing(0f to 1f))
    }
}
