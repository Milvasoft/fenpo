package com.fenpo.android.feature.home

import org.junit.Test
import kotlin.test.assertEquals

class PcLoadCardTest {
    @Test
    fun sizesAreCountedAsWindowsDoes() {
        val gigabyte = 1024L * 1024 * 1024
        assertEquals(16.0 to false, binarySize(16 * gigabyte))
        assertEquals(1.5 to true, binarySize(1536 * gigabyte))
        assertEquals(0.0 to false, binarySize(0))
    }
}
