package com.fenpo.android.core.connection

import com.fenpo.android.core.transport.FrameTooLargeException
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.ClipboardItem
import com.fenpo.protocol.v1.DeviceState
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.PadState
import com.fenpo.protocol.v1.PcClick
import com.fenpo.protocol.v1.PcClickKind
import com.fenpo.protocol.v1.PcInput
import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyPhase
import com.fenpo.protocol.v1.PcLaser
import com.fenpo.protocol.v1.PcPointerMove
import com.fenpo.protocol.v1.Ping
import com.fenpo.protocol.v1.Pong
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

class SessionLedgerTest {
    private var now = Duration.ZERO
    private val ledger = SessionLedger("session", now = { now })

    private fun answer(
        resumed: Boolean,
        received: Long = 0,
    ) = Hello(
        capabilities = listOf(Capability.CAPABILITY_SESSION_RESUME),
        resumed = resumed,
        received = received,
    )

    private fun begin() = ledger.goOn(answer(resumed = false))

    private fun state(percent: Int) = Envelope.Body.DeviceState(DeviceState(battery_percent = percent))

    private fun input(action: PcInput.Action) = Envelope.Body.PcInput(PcInput(action = action))

    private fun click(kind: PcClickKind) = input(PcInput.Action.Click(PcClick(kind = kind)))

    private fun again(received: Long) = ledger.goOn(answer(resumed = true, received)).again.map { it.id }

    @Test
    fun helloCarriesTheSessionAndWhatCame() {
        val first = (ledger.next(Envelope.Body.Hello(Hello(device_name = "Phone"))).body as Envelope.Body.Hello).value
        assertEquals("session" to 0L, first.session_id to first.received)
        assertEquals("Phone", first.device_name)
        begin()
        ledger.take(Envelope(id = 4, body = state(1)))

        val second = (ledger.next(Envelope.Body.Hello(Hello())).body as Envelope.Body.Hello).value
        assertEquals("session" to 4L, second.session_id to second.received)
    }

    @Test
    fun idsCountOnAndTheRestIsSentAgainInOrder() {
        begin()
        val ids = List(4) { ledger.next(state(it)).id }
        assertEquals(listOf(1L, 2L, 3L, 4L), ids)

        val next = ledger.goOn(answer(resumed = true, received = 2))
        assertTrue(next.same)
        assertFalse(next.lost)
        assertEquals(listOf(3L, 4L), next.again.map { it.id })
        assertEquals(state(2), next.again.first().body)
        assertEquals(5, ledger.next(state(5)).id)
        // Still not confirmed.
        assertEquals(listOf(3L, 4L, 5L), again(2))
    }

    @Test
    fun aDuplicateIsIgnored() {
        begin()
        assertTrue(ledger.take(Envelope(id = 7, body = state(1))))
        assertFalse(ledger.take(Envelope(id = 7, body = state(1))))
        assertFalse(ledger.take(Envelope(id = 6, body = state(1))))
        assertTrue(ledger.take(Envelope(id = 1, body = Envelope.Body.Hello(Hello()))), "Hello does not count")
        assertEquals(7, ledger.received)
    }

    @Test
    fun pingAndPongConfirm() {
        begin()
        repeat(4) { ledger.next(state(it)) }
        ledger.take(Envelope(id = 1, body = Envelope.Body.Ping(Ping(nonce = 1, received = 2))))
        assertEquals(listOf(3L, 4L), again(0))
        ledger.take(Envelope(id = 2, body = Envelope.Body.Pong(Pong(nonce = 1, received = 3))))
        assertEquals(listOf(4L), again(0))

        val pong = ledger.next(Envelope.Body.Pong(Pong(nonce = 9))).body as Envelope.Body.Pong
        assertEquals(Pong(nonce = 9, received = 2), pong.value)
        assertEquals(listOf(4L), again(0), "Pong is not kept")
    }

    @Test
    fun whatIsTooOldIsLost() {
        begin()
        ledger.next(state(1))
        now += 10.seconds
        ledger.next(state(2))
        now += 6.seconds

        val next = ledger.goOn(answer(resumed = true, received = 0))
        assertEquals(listOf(2L), next.again.map { it.id })
        assertTrue(next.lost)
        // The PC has it after all: nothing is lost then.
        assertFalse(ledger.goOn(answer(resumed = true, received = 1)).lost)
    }

    @Test
    fun keepsAtMost512Messages() {
        begin()
        repeat(SessionLedger.MAX_MESSAGES + 3) { ledger.next(state(1)) }
        assertTrue(ledger.goOn(answer(resumed = true, received = 2)).lost)
        val next = ledger.goOn(answer(resumed = true, received = 3))
        assertFalse(next.lost)
        assertEquals(SessionLedger.MAX_MESSAGES, next.again.size)
        assertEquals(4, next.again.first().id)
    }

    @Test
    fun keepsAtMost8Megabytes() {
        begin()
        val big = Envelope.Body.Clipboard(ClipboardItem(content = ClipboardItem.Content.Text("x".repeat(1_000_000))))
        repeat(12) { ledger.next(big) }
        val next = ledger.goOn(answer(resumed = true, received = 0))
        assertEquals(8, next.again.size)
        assertTrue(next.lost)
    }

    @Test
    fun aMessageTooLargeToSendIsNotKept() {
        begin()
        val huge = Envelope.Body.Clipboard(ClipboardItem(content = ClipboardItem.Content.Text("x".repeat(1_100_000))))
        assertFailsWith<FrameTooLargeException> { ledger.next(huge) }
        assertEquals(1, ledger.next(state(1)).id)
        assertEquals(listOf(1L), again(0))
    }

    @Test
    fun startingOverForgetsBothSides() {
        begin()
        ledger.take(Envelope(id = 9, body = state(1)))
        ledger.next(state(1))

        val next = ledger.goOn(answer(resumed = false))
        assertFalse(next.same)
        assertTrue(next.again.isEmpty())
        assertEquals(0, ledger.received)
        assertTrue(ledger.take(Envelope(id = 1, body = state(1))), "The PC counts from the start")
        assertEquals(2, ledger.next(state(2)).id)
    }

    @Test
    fun anOlderPcChangesNothing() {
        ledger.goOn(Hello())
        assertFalse(ledger.goesOn)
        ledger.next(state(1))
        assertTrue(ledger.take(Envelope(id = 5, body = state(1))))
        assertTrue(ledger.take(Envelope(id = 4, body = state(1))))
        val ping = ledger.next(Envelope.Body.Ping(Ping(nonce = 3))).body as Envelope.Body.Ping
        assertEquals(Ping(nonce = 3), ping.value)
    }

    @Test
    fun noInputComesLateButLettingGoArrives() {
        val kept =
            listOf(
                click(PcClickKind.PC_CLICK_KIND_CLICK),
                click(PcClickKind.PC_CLICK_KIND_PRESS),
                click(PcClickKind.PC_CLICK_KIND_RELEASE),
                input(PcInput.Action.Move(PcPointerMove(dx = 1f))),
                input(PcInput.Action.Text("a")),
                input(PcInput.Action.Key(PcKey(phase = PcKeyPhase.PC_KEY_PHASE_DOWN))),
                input(PcInput.Action.Key(PcKey(phase = PcKeyPhase.PC_KEY_PHASE_UP))),
                input(PcInput.Action.Laser(PcLaser(active = true))),
                input(PcInput.Action.Laser(PcLaser(active = false))),
                Envelope.Body.PadState(PadState()),
                state(1),
            ).map(SessionLedger::mustArrive)
        assertEquals(listOf(false, false, true, false, false, false, true, false, true, false, true), kept)
    }
}
