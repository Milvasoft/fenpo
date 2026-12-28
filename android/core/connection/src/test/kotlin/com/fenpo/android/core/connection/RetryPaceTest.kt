package com.fenpo.android.core.connection

import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.time.Duration
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

@OptIn(ExperimentalCoroutinesApi::class)
class RetryPaceTest {
    private val pace = RetryPace(min = 5.seconds, max = 30.seconds)

    private suspend fun TestScope.waited(atLeast: Duration? = null): Duration {
        val before = currentTime
        pace.pause(atLeast)
        return (currentTime - before).milliseconds
    }

    @Test
    fun waitsDoubleUpToTheMaximumAndStartAgain() =
        runTest {
            assertEquals(listOf(5.seconds, 10.seconds, 20.seconds, 30.seconds, 30.seconds), List(5) { waited() })
            pace.reset()
            assertEquals(5.seconds, waited())
        }

    @Test
    fun hurryEndsTheWaitAndShortensTheNextOne() =
        runTest {
            repeat(3) { pace.pause() }
            launch { pace.hurry() }
            assertEquals(Duration.ZERO, waited())
            assertEquals(5.seconds, waited())
        }

    @Test
    fun slowDownWaitsTheMaximumAtOnce() =
        runTest {
            pace.slowDown()
            assertEquals(30.seconds, waited())
        }

    @Test
    fun aQuietLinkTriesRarelyButStillHurries() =
        runTest {
            pace.quiet = true
            assertEquals(RetryPace.RARELY, waited())
            pace.hurry()
            assertEquals(Duration.ZERO, waited())
        }

    @Test
    fun aSilentPcGetsALongerWait() =
        runTest { assertEquals(RetryPace.AFTER_SILENCE, waited(RetryPace.AFTER_SILENCE)) }

    @Test
    fun quietComesAfterTheLimitAndGoesWithAConnectionOrARestart() =
        runTest {
            val connected = MutableStateFlow(false)
            val restarts = MutableStateFlow(0)
            var quiet = false
            backgroundScope.launch { quietAfter(15.minutes, connected, restarts) { quiet = it } }

            runCurrent()
            advanceTimeBy(14.minutes)
            restarts.value++
            runCurrent()
            advanceTimeBy(14.minutes)
            runCurrent()
            assertEquals(false, quiet)

            advanceTimeBy(2.minutes)
            runCurrent()
            assertEquals(true, quiet)

            connected.value = true
            runCurrent()
            assertEquals(false, quiet)
            advanceTimeBy(60.minutes)
            runCurrent()
            assertEquals(false, quiet)

            connected.value = false
            runCurrent()
            advanceTimeBy(16.minutes)
            runCurrent()
            assertEquals(true, quiet)
        }
}
