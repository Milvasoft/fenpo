package com.fenpo.android.feature.remote.pad

import com.fenpo.android.core.connection.PcReach
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PadMode
import com.fenpo.protocol.v1.PadResult
import com.fenpo.protocol.v1.PadRumble
import com.fenpo.protocol.v1.PadStatus
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import kotlin.test.assertEquals
import kotlin.test.assertTrue

@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(RobolectricTestRunner::class)
class PadLinkTest {
    private val reach = MutableStateFlow<PcReach>(PcReach.Open(1))
    private val incoming = MutableSharedFlow<Envelope.Body?>(extraBufferCapacity = 16)
    private val sent = mutableListOf<Envelope.Body>()
    private val times = mutableListOf<Long>()
    private var takes = true

    private fun TestScope.link() =
        PadLink(backgroundScope, backgroundScope, reach, incoming) { body ->
            if (takes) {
                sent += body
                times += currentTime
            }
            takes
        }

    private fun TestScope.says(status: PadStatus) {
        incoming.tryEmit(Envelope.Body.PadStatus(status))
        runCurrent()
    }

    private val open = PadStatus(result = PadResult.PAD_RESULT_OPEN, mode = PadMode.PAD_MODE_CONTROLLER, number = 2)

    private fun TestScope.opened(): PadLink {
        val link = link()
        link.open()
        runCurrent()
        assertTrue(sent.single() is Envelope.Body.PadOpen)
        says(open)
        sent.clear()
        times.clear()
        return link
    }

    private fun states() = sent.filterIsInstance<Envelope.Body.PadState>().map { it.value }

    @Test
    fun saysWhatThePcTakesItFor() =
        runTest {
            val link = opened()
            assertEquals(PadUiState(PadPhase.OPEN, player = 2), link.state.value)
            says(
                PadStatus(
                    result = PadResult.PAD_RESULT_OPEN,
                    mode = PadMode.PAD_MODE_KEYS,
                    controller_missing = true,
                    number = 99,
                ),
            )
            assertEquals(PadUiState(PadPhase.OPEN, keys = true, controllerMissing = true), link.state.value)
            says(open.copy(number = -5))
            assertEquals(0, link.state.value.player)
        }

    @Test
    fun atMost120StatesASecondAndTheNewestWins() =
        runTest {
            val link = opened()
            repeat(1000) {
                link.hold(PadReading(leftX = (it + 1) / 1000f))
                advanceTimeBy(1)
            }
            advanceTimeBy(20)
            assertTrue(states().size in 90..121, "${states().size} in a second")
            assertEquals(1f, states().last().left_x)
        }

    @Test
    fun whatIsHeldIsSaidAgainWithinASecond() =
        runTest {
            val link = opened()
            link.hold(PadReading(buttons = 1))
            advanceTimeBy(5_000)
            assertTrue(times.zipWithNext { a, b -> b - a }.all { it <= 1_000 }, "$times")
            assertTrue(states().size in 5..7, "$times")

            link.hold(PadReading.REST)
            advanceTimeBy(20)
            val after = states().size
            assertEquals(0, states().last().buttons)
            advanceTimeBy(10_000)
            assertEquals(after, states().size, "Nothing held, nothing said")
        }

    @Test
    fun whatDidNotGoOutIsTriedAgain() =
        runTest {
            val link = opened()
            link.hold(PadReading(buttons = 1))
            advanceTimeBy(50)
            takes = false
            link.hold(PadReading.REST)
            advanceTimeBy(300)
            takes = true
            advanceTimeBy(200)
            assertEquals(0, states().last().buttons, "The PC must not go on holding it")
        }

    @Test
    fun aLostConnectionIsSaidAndOpensAgainByItself() =
        runTest {
            val link = opened()
            link.hold(PadReading(buttons = 1))
            runCurrent()
            reach.value = PcReach.Away
            runCurrent()
            assertEquals(PadPhase.LOST, link.state.value.phase)
            sent.clear()

            reach.value = PcReach.Open(2)
            runCurrent()
            assertTrue(sent.single() is Envelope.Body.PadOpen)
            says(open)
            assertEquals(PadPhase.OPEN, link.state.value.phase)
            assertEquals(1, states().single().buttons, "Still held")
        }

    @Test
    fun refusedClosedAndSilentAreToldApart() =
        runTest {
            val link = opened()
            says(PadStatus(result = PadResult.PAD_RESULT_CLOSED))
            assertEquals(PadPhase.ENDED, link.state.value.phase)
            link.hold(PadReading(buttons = 1))
            advanceTimeBy(2_000)
            assertEquals(emptyList(), states(), "Nothing goes to a closed controller")

            link.again()
            runCurrent()
            assertEquals(PadPhase.OPENING, link.state.value.phase)
            advanceTimeBy(PadLink.ANSWER_MILLIS + 1)
            assertEquals(PadPhase.FAILED, link.state.value.phase)

            link.again()
            runCurrent()
            says(PadStatus(result = PadResult.PAD_RESULT_NOT_ALLOWED))
            assertEquals(PadPhase.NOT_ALLOWED, link.state.value.phase)
            reach.value = PcReach.NotOffered
            runCurrent()
            assertEquals(PadPhase.NOT_ALLOWED, link.state.value.phase)
        }

    @Test
    fun leavingClosesItAndComingBackOpensItAfterwards() =
        runTest {
            val link = opened()
            link.hold(PadReading(buttons = 1))
            runCurrent()
            sent.clear()
            link.close()
            link.open()
            runCurrent()
            assertTrue(sent[0] is Envelope.Body.PadClose, "$sent")
            assertTrue(sent[1] is Envelope.Body.PadOpen, "$sent")
            // The answer to the goodbye is not an end of the new one.
            says(PadStatus(result = PadResult.PAD_RESULT_CLOSED))
            assertEquals(PadPhase.OPENING, link.state.value.phase)
            says(open)
            assertEquals(PadPhase.OPEN, link.state.value.phase)
            assertEquals(emptyList(), states(), "Nothing is held any more")
        }

    @Test
    fun shakingEndsWithTheController() =
        runTest {
            val link = opened()
            incoming.tryEmit(Envelope.Body.PadRumble(PadRumble(strong = 1f)))
            runCurrent()
            assertEquals(1f, link.rumble.value.first.strong)
            says(PadStatus(result = PadResult.PAD_RESULT_CLOSED))
            assertEquals(PadRumble(), link.rumble.value.first)
            incoming.tryEmit(Envelope.Body.PadRumble(PadRumble(strong = 1f)))
            runCurrent()
            assertEquals(PadRumble(), link.rumble.value.first)
        }
}
