package com.fenpo.android.feature.home

import org.junit.Test
import kotlin.test.assertEquals

class PcPageCardTest {
    @Test
    fun writesThePlaceInAVideo() {
        assertEquals("0:07", positionText(7_900))
        assertEquals("4:07", positionText(247_000))
        assertEquals("1:04:07", positionText(3_847_000))
    }
}
