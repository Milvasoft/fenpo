package com.fenpo.android.feature.camera

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class PictureLimitTest {
    private val limit = PictureLimit().apply { supported = true }

    @Test
    fun fourKOnlyWhenAskedForAndSupported() {
        assertEquals(2160, limit.pick(2160))
        assertEquals(1080, limit.pick(1080))
        assertEquals(1080, limit.pick(0), "An older PC does not ask")
        limit.supported = false
        assertEquals(1080, limit.pick(2160))
        assertEquals(1080, limit.max)
        assertEquals(PictureNotice.NONE, limit.notice(2160), "The front camera has no 4K: no news")
    }

    @Test
    fun stopsWhenHotAndComesBackOnlyWhenCool() {
        assertFalse(limit.onThermalStatus(2))
        assertTrue(limit.onThermalStatus(3))
        assertEquals(1080, limit.pick(2160))
        assertEquals(PictureNotice.HOT, limit.notice(2160))
        assertEquals(PictureNotice.NONE, limit.notice(1080))
        assertFalse(limit.onThermalStatus(4))
        assertFalse(limit.onThermalStatus(2), "Not back and forth")
        assertTrue(limit.onThermalStatus(1))
        assertEquals(2160, limit.max)
    }

    @Test
    fun aFailureLastsForTheStream() {
        limit.fail()
        limit.onThermalStatus(0)
        assertEquals(1080, limit.pick(2160))
        assertEquals(PictureNotice.FAILED, limit.notice(2160))
    }
}
