package com.fenpo.android.core.connection.transfer

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.time.Duration
import kotlin.time.Duration.Companion.minutes
import kotlin.time.TestTimeSource

class TransferResumeTest {
    @Test
    fun findsTheFileAByteLiesIn() {
        val sizes = listOf(100L, 0L, 50L)
        assertEquals(FilePosition(0, 0), FilePosition.of(0, sizes))
        assertEquals(FilePosition(0, 99), FilePosition.of(99, sizes))
        // An empty file has no bytes to send, so its turn is over at once.
        assertEquals(FilePosition(2, 0), FilePosition.of(100, sizes))
        assertEquals(FilePosition(2, 49), FilePosition.of(149, sizes))
        assertEquals(FilePosition(3, 0), FilePosition.of(150, sizes))
    }

    @Test
    fun refusesPositionsOutsideTheTransfer() {
        assertNull(FilePosition.of(151, listOf(100L, 50L)))
        assertNull(FilePosition.of(-1, listOf(100L)))
    }

    @Test
    fun onlyNewBytesKeepATransferAlive() {
        val time = TestTimeSource()
        val clock = ResumeClock(10.minutes, time)
        clock.onBytes(500)
        time += 9.minutes
        clock.onBytes(300)
        assertEquals(1.minutes, clock.left, "Bytes sent again after a restart do not count")
        clock.onBytes(501)
        assertEquals(10.minutes, clock.left)
        time += 11.minutes
        assertEquals(Duration.ZERO, clock.left)
    }
}
