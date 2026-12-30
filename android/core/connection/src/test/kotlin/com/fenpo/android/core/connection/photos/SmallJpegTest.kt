package com.fenpo.android.core.connection.photos

import org.junit.Test
import kotlin.test.assertEquals

class SmallJpegTest {
    @Test
    fun takesTheBestQualityThatFits() {
        assertEquals(850, SmallJpeg.fit(1000) { ByteArray(it * 10) }.size)
        assertEquals(550, SmallJpeg.fit(600) { ByteArray(it * 10) }.size)
    }

    @Test
    fun sendsNoPreviewRatherThanATooLargeOne() {
        assertEquals(0, SmallJpeg.fit(50) { ByteArray(it * 10) }.size)
    }
}
