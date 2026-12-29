package com.fenpo.android.core.media

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull

class SoundBufferTest {
    private val buffer = SoundBuffer(mostMs = 100, startMs = 40)

    private fun ms(
        count: Int,
        value: Int = 0,
    ) = ByteArray(count * SoundBuffer.BYTES_PER_MS) { value.toByte() }

    @Test
    fun waitsForALittleSoundBeforeItPlays() {
        buffer.put(ms(20, 1), nowMs = 0)
        assertNull(buffer.take(5))
        buffer.put(ms(20, 2), nowMs = 20)
        assertEquals(1, buffer.take(20)?.first())
        assertEquals(2, buffer.take(20)?.first())
        assertNull(buffer.take(20))
    }

    @Test
    fun aShortSoundPlaysAfterTheWait() {
        buffer.put(ms(20), nowMs = 0)
        assertNull(buffer.take(39))
        assertNotNull(buffer.take(40))
    }

    @Test
    fun onceItPlaysTheNextPacketDoesNotWait() {
        repeat(2) { buffer.put(ms(20), nowMs = 0) }
        buffer.take(0)
        buffer.take(0)
        // Ran dry: from here it waits again.
        assertNull(buffer.take(1))
        buffer.put(ms(20), nowMs = 10)
        assertNull(buffer.take(10))
    }

    @Test
    fun theOldestGoesWhenThePhoneFallsBehind() {
        for (i in 1..8) buffer.put(ms(20, i), nowMs = 0)
        assertEquals(listOf<Byte?>(4, 5, 6, 7, 8), List(5) { buffer.take(0)?.first() })
        assertNull(buffer.take(0))
    }

    @Test
    fun halfAFrameAndHugePacketsDoNoHarm() {
        buffer.put(ByteArray(3), nowMs = 0)
        assertNull(buffer.take(100))
        buffer.put(ms(500) + ByteArray(2), nowMs = 0)
        assertEquals(100 * SoundBuffer.BYTES_PER_MS, buffer.take(100)?.size)
    }
}
