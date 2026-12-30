package com.fenpo.android.core.connection

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.ble.TooLargeForBleException
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.ClipboardItem
import com.fenpo.protocol.v1.DeviceState
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.FolderListRequest
import com.fenpo.protocol.v1.FolderListing
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.RingDevice
import kotlinx.coroutines.async
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import java.io.IOException
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotSame
import kotlin.test.assertNull
import kotlin.test.assertSame
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.seconds

/** A session that goes on over several connections, with a PC that is only played. */
@RunWith(AndroidJUnit4::class)
class WifiSessionTest {
    private val messenger = PcMessenger()
    private val status = ConnectionStatus()
    private val announced = mutableListOf<PcSession?>()

    private class Line : WifiConnection {
        val sent = mutableListOf<Envelope>()
        var dead = false

        override suspend fun send(envelope: Envelope) {
            if (dead) throw IOException("dead")
            sent += envelope
        }

        override fun abort() {
            dead = true
        }

        val states get() = sent.mapNotNull { (it.body as? Envelope.Body.DeviceState)?.value?.battery_percent }
        val hello get() = (sent.first().body as Envelope.Body.Hello).value
    }

    private fun TestScope.session() =
        WifiSession<Line>(
            backgroundScope,
            SessionLedger("one", now = { testScheduler.currentTime.milliseconds }),
            make = { going ->
                PcSession(
                    LinkPath.WIFI,
                    status,
                    going::send,
                    onAddresses = {},
                    onOther = messenger::deliver,
                    onHelloAgain = messenger::readCapabilities,
                    line = going.line,
                    onLeave = going::leave,
                )
            },
            announce = {
                announced += it
                messenger.onSession(LinkPath.WIFI, it)
            },
            time = testScheduler.timeSource,
        )

    private fun hello(
        resumed: Boolean = false,
        received: Long = 0,
        vararg more: Capability,
    ) = Envelope(
        id = 100,
        body =
            Envelope.Body.Hello(
                Hello(
                    capabilities = listOf(Capability.CAPABILITY_SESSION_RESUME, *more),
                    resumed = resumed,
                    received = received,
                ),
            ),
    )

    private suspend fun WifiSession<Line>.open(answer: Envelope = hello()): Line =
        Line().also {
            greet(it, Hello(device_name = "Phone"))
            goOn(it, answer)
        }

    private fun state(percent: Int) = Envelope.Body.DeviceState(DeviceState(battery_percent = percent))

    private fun bluetooth(sent: MutableList<Envelope.Body>) =
        PcSession(
            LinkPath.BLUETOOTH,
            status,
            transport = { body, _ ->
                if (body is Envelope.Body.Clipboard) throw TooLargeForBleException(5000)
                sent += body
                1L
            },
            onAddresses = {},
        )

    @Test
    fun theFeaturesDoNotNoticeABreak() =
        runTest {
            val going = session()
            val first = going.open()
            val seen = messenger.sessions.value[LinkPath.WIFI]
            messenger.send(state(1))
            going.broke(first)

            assertTrue(going.waits)
            assertTrue(messenger.wifiOpen)
            assertTrue(messenger.send(state(2)))
            advanceTimeBy(11.seconds)
            // The Hello had id 1, so the PC got the first state.
            val second = going.open(hello(resumed = true, received = 2))

            assertSame(seen, messenger.sessions.value[LinkPath.WIFI])
            assertEquals(1, announced.size)
            assertEquals(listOf(2), second.states)
            messenger.send(state(3))
            assertEquals(listOf(2, 3), second.states)
            assertEquals(
                second.sent
                    .drop(1)
                    .map { it.id }
                    .sorted(),
                second.sent.drop(1).map { it.id },
            )
            advanceTimeBy(60.seconds)
            assertFalse(going.over)
        }

    @Test
    fun aRequestIsAnsweredOnTheNextConnection() =
        runTest {
            val going = session()
            val folders = Capability.CAPABILITY_FILE_PROVIDER
            val first = going.open(hello(false, 0, folders))
            val answer = async { messenger.request(Envelope.Body.FolderListRequest(FolderListRequest()), folders) }
            runCurrent()
            val asked = first.sent.last()
            going.broke(first)
            val second = going.open(hello(true, asked.id, folders))

            val listing = Envelope(id = 1, reply_to = asked.id, body = Envelope.Body.FolderListing(FolderListing()))
            assertTrue(going.take(second, listing))
            going.session.onEnvelope(listing)
            assertEquals(listing, answer.await())
        }

    @Test
    fun itIsOverWhenNoConnectionComesInTime() =
        runTest {
            val going = session()
            going.broke(going.open())
            advanceTimeBy(12.seconds + 1.milliseconds)
            assertTrue(going.over)
            assertNull(announced.last())
            assertFalse(messenger.wifiOpen)
            assertNull(messenger.openWifiLine())
        }

    @Test
    fun brokenAgainItDoesNotWaitLonger() =
        runTest {
            val going = session()
            going.broke(going.open())
            advanceTimeBy(8.seconds)
            val failed = Line()
            going.greet(failed, Hello())
            going.broke(failed)
            advanceTimeBy(4.seconds + 1.milliseconds)
            assertTrue(going.over)
        }

    @Test
    fun movesWithoutAGap() =
        runTest {
            val going = session()
            val old = going.open()
            val lines = mutableListOf<WifiLine?>()
            backgroundScope.launch { messenger.wifiLine.collect { lines += it } }
            runCurrent()
            val new = Line()
            going.greet(new, Hello())

            // The old one still carries what the phone says, but nothing is taken from it.
            messenger.send(state(1))
            assertEquals(listOf(1), old.states)
            assertFalse(going.take(old, Envelope(id = 1, body = state(1))))
            going.goOn(new, hello(resumed = true, received = 1))
            going.broke(old)
            runCurrent()

            assertTrue(old.dead)
            assertEquals(listOf(1), new.states, "The PC did not get it on the old one")
            assertFalse(going.waits)
            assertEquals(listOf(true, true), lines.map { it?.open })
        }

    @Test
    fun aPcThatForgotTheSessionGetsANewOne() =
        runTest {
            val going = session()
            val first = going.open()
            val seen = going.session
            going.broke(first)
            messenger.send(state(1))
            val second = going.open(hello(resumed = false))

            assertEquals("one", second.hello.session_id)
            assertTrue(second.states.isEmpty())
            assertNotSame(seen, messenger.sessions.value[LinkPath.WIFI])
            assertEquals(2, announced.size)
            assertTrue(announced.all { it != null })
        }

    @Test
    fun whatThePcMissedForGoodTheFeaturesTellAgain() =
        runTest {
            val going = session()
            val first = going.open()
            val seen = going.session
            // Lost on a dead connection long before anyone noticed.
            messenger.send(state(1))
            advanceTimeBy(20.seconds)
            going.broke(first)
            val second = going.open(hello(resumed = true, received = 1))

            assertTrue(second.states.isEmpty())
            assertNotSame(seen, messenger.sessions.value[LinkPath.WIFI])
        }

    @Test
    fun changedOffersAreHeardWithoutANewSession() =
        runTest {
            val going = session()
            val seen = going.apply { broke(open()) }.session
            going.open(hello(true, 1, Capability.CAPABILITY_OPEN_ITEM))
            assertTrue(Capability.CAPABILITY_OPEN_ITEM in messenger.capabilities.value)
            assertSame(seen, going.session)
            assertEquals(1, announced.size)
        }

    @Test
    fun anOlderPcEndsWithItsConnection() =
        runTest {
            val going = session()
            val line = going.open(Envelope(id = 1, body = Envelope.Body.Hello(Hello())))
            going.broke(line)
            assertTrue(going.over)
            assertFalse(messenger.wifiOpen)
            assertNull(announced.last())
        }

    @Test
    fun leavingSaysSoAndNobodyWaits() =
        runTest {
            val going = session()
            val line = going.open()
            messenger.leave()
            assertTrue(line.sent.last().body is Envelope.Body.SessionEnd)
            going.broke(line)
            assertTrue(going.over)
        }

    @Test
    fun inTheGapBluetoothCarriesWhatFits() =
        runTest {
            val going = session()
            val first = going.open()
            val small = mutableListOf<Envelope.Body>()
            messenger.onSession(LinkPath.BLUETOOTH, bluetooth(small))
            messenger.send(state(1))
            assertTrue(small.isEmpty())
            going.broke(first)

            val clip = Envelope.Body.Clipboard(ClipboardItem(content = ClipboardItem.Content.Text("long")))
            messenger.send(state(2))
            messenger.send(clip)
            // The question came on Wi-Fi, so its answer waits for it.
            messenger.send(state(3), replyTo = 42)
            messenger.deliver(Envelope(id = 43, body = Envelope.Body.Ring(RingDevice())), LinkPath.BLUETOOTH)
            messenger.send(state(4), replyTo = 43)
            assertEquals(listOf<Envelope.Body>(state(2), state(4)), small)

            val second = going.open(hello(resumed = true, received = 2))
            assertEquals(listOf(clip, state(3)), second.sent.drop(1).map { it.body })
            assertEquals(true, messenger.wifiLine.first()?.open)
        }
}
