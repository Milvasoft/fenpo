package com.fenpo.android.core.transport.session

import com.fenpo.protocol.v1.Envelope
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.seconds

class HeartbeatTest {
    @Test
    fun keepsRunningWhilePongsArrive() =
        runTest {
            lateinit var heartbeat: Heartbeat
            var pings = 0
            heartbeat =
                Heartbeat(interval = 30.seconds, timeout = 10.seconds) { body ->
                    pings++
                    heartbeat.onPong((body as Envelope.Body.Ping).value.nonce)
                }
            val job = launch { heartbeat.run() }

            advanceTimeBy(5 * 30_000L + 1)

            assertEquals(5, pings)
            assertTrue(job.isActive)
            job.cancel()
        }

    @Test
    fun returnsWhenTwoPingsGoUnanswered() =
        runTest {
            var pings = 0
            val heartbeat = Heartbeat(interval = 30.seconds, timeout = 10.seconds) { pings++ }
            val job = launch { heartbeat.run() }

            advanceTimeBy(30_000L + 11_000L)
            assertTrue(job.isActive, "one miss is not enough")
            assertEquals(2, pings, "the second try follows at once")

            advanceTimeBy(8_000L)
            assertTrue(job.isActive, "still within the second timeout")

            advanceTimeBy(2_000L)
            assertFalse(job.isActive, "gave up after two misses")
            assertEquals(2, pings)
        }

    @Test
    fun oneLostPingDoesNotEndTheLink() =
        runTest {
            lateinit var heartbeat: Heartbeat
            var pings = 0
            heartbeat =
                Heartbeat(interval = 30.seconds, timeout = 10.seconds) { body ->
                    pings++
                    if (pings != 1) heartbeat.onPong((body as Envelope.Body.Ping).value.nonce)
                }
            val job = launch { heartbeat.run() }

            advanceTimeBy(30_000L + 10_000L + 30_000L + 1)

            assertTrue(job.isActive)
            assertEquals(3, pings)
            job.cancel()
        }

    @Test
    fun aLateAnswerToTheFirstPingCounts() =
        runTest {
            val nonces = mutableListOf<Long>()
            val heartbeat =
                Heartbeat(interval = 30.seconds, timeout = 10.seconds) { body ->
                    nonces += (body as Envelope.Body.Ping).value.nonce
                }
            val job = launch { heartbeat.run() }

            advanceTimeBy(45_000L)
            heartbeat.onPong(nonces.first())
            advanceTimeBy(20_000L)

            assertTrue(job.isActive)
            job.cancel()
        }

    @Test
    fun ignoresPongForAnotherNonce() =
        runTest {
            lateinit var heartbeat: Heartbeat
            heartbeat = Heartbeat(interval = 30.seconds, timeout = 10.seconds) { heartbeat.onPong(-1) }
            val job = launch { heartbeat.run() }

            advanceTimeBy(51_000L)

            assertFalse(job.isActive)
        }
}
