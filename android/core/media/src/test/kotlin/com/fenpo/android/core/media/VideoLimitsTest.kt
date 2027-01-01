package com.fenpo.android.core.media

import org.junit.Test
import kotlin.test.assertEquals

class VideoLimitsTest {
    /** A decoder that does [pixels] pixels a second and sides up to [side]. */
    private fun decoder(
        side: Int,
        pixels: Long,
    ) = { width: Int, height: Int, fps: Int -> width <= side && width.toLong() * height * fps <= pixels }

    private val strong = decoder(4096, 3840L * 2400 * 60)

    @Test
    fun `a sharp tablet sees every monitor in its own size`() {
        assertEquals(VideoLimits(3840, 120), VideoLimits.choose(2944, 120, strong))
    }

    @Test
    fun `a smaller display does not ask for 4K`() {
        assertEquals(VideoLimits(2560, 120), VideoLimits.choose(2340, 120, strong))
    }

    @Test
    fun `sharp goes before 120 pictures a second`() {
        assertEquals(VideoLimits(2560, 60), VideoLimits.choose(2944, 120, decoder(2560, 2560L * 1600 * 60)))
    }

    @Test
    fun `a weak decoder gets what it always got`() {
        assertEquals(VideoLimits(1920, 60), VideoLimits.choose(2340, 60, decoder(1920, 1920L * 1200 * 60)))
    }
}
