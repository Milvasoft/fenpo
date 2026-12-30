package com.fenpo.android.core.connection

import com.fenpo.android.core.protocol.ProtocolVersion
import com.fenpo.android.core.transport.EnvelopeFraming
import com.fenpo.android.core.transport.FrameTooLargeException
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.PcClickKind
import com.fenpo.protocol.v1.PcInput
import com.fenpo.protocol.v1.PcKeyPhase
import com.fenpo.protocol.v1.PhoneInput
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

/**
 * The books of one Wi-Fi session that goes on over several connections (protocol/README, "A session that
 * goes on"): it numbers the messages, keeps what the PC has not confirmed, and knows what has arrived.
 * With a PC that does not know such sessions it only numbers. Safe from any thread.
 *
 * @param id Made up for this session, the same for all its connections.
 * @param now A clock that also runs while the phone sleeps.
 */
internal class SessionLedger(
    private val id: String,
    private val now: () -> Duration,
) {
    private class Kept(
        val envelope: Envelope,
        val bytes: Int,
        val at: Duration,
    )

    /**
     * How a new connection goes on.
     *
     * @property same The PC goes on with the session.
     * @property lost Something the PC never got is too old to be sent again or was forgotten.
     * @property again What to send again, in this order, before anything new.
     */
    class Next(
        val same: Boolean,
        val lost: Boolean,
        val again: List<Envelope>,
    )

    private val kept = ArrayDeque<Kept>()
    private var keptBytes = 0L
    private var nextId = 1L

    /** The highest id that was dropped before the PC confirmed it. */
    private var forgotten = 0L

    /** The highest id the PC sent in this session, its `Hello`s not counted. */
    @get:Synchronized
    var received = 0L
        private set

    /** Both sides go on with this session after a break. */
    @get:Synchronized
    var goesOn = false
        private set

    /** The next message to write; it is kept when it has to arrive even if the connection breaks now. */
    @Synchronized
    fun next(
        body: Envelope.Body,
        replyTo: Long = 0,
    ): Envelope {
        val envelope =
            Envelope(version = ProtocolVersion.V1, id = nextId, reply_to = replyTo, body = body.withSession())
        val bytes = Envelope.ADAPTER.encodedSize(envelope)
        // Not kept: it would break the next connection as well.
        if (bytes > EnvelopeFraming.MAX_ENVELOPE_BYTES) throw FrameTooLargeException(bytes.toLong())
        nextId++
        if (goesOn && mustArrive(body)) keep(Kept(envelope, bytes, now()))
        return envelope
    }

    private fun Envelope.Body.withSession(): Envelope.Body =
        when (this) {
            is Envelope.Body.Hello -> Envelope.Body.Hello(value.copy(session_id = id, received = received))
            is Envelope.Body.Ping -> if (goesOn) Envelope.Body.Ping(value.copy(received = received)) else this
            is Envelope.Body.Pong -> if (goesOn) Envelope.Body.Pong(value.copy(received = received)) else this
            else -> this
        }

    private fun keep(message: Kept) {
        kept += message
        keptBytes += message.bytes
        while (kept.size > MAX_MESSAGES || keptBytes > MAX_BYTES) forgotten = drop().envelope.id
    }

    private fun drop(): Kept = kept.removeFirst().also { keptBytes -= it.bytes }

    /**
     * Notes that [envelope] arrived.
     *
     * @return `false` when it did before, so nothing may be done with it.
     */
    @Synchronized
    fun take(envelope: Envelope): Boolean {
        if (envelope.body is Envelope.Body.Hello) return true
        if (goesOn && envelope.id <= received) return false
        received = maxOf(received, envelope.id)
        when (val body = envelope.body) {
            is Envelope.Body.Ping -> confirm(body.value.received)
            is Envelope.Body.Pong -> confirm(body.value.received)
            else -> Unit
        }
        return true
    }

    private fun confirm(id: Long) {
        while (kept.isNotEmpty() && kept.first().envelope.id <= id) drop()
    }

    /** The PC's first [answer] on a connection says whether and from where it goes on. */
    @Synchronized
    fun goOn(answer: Hello): Next {
        goesOn = Capability.CAPABILITY_SESSION_RESUME in answer.capabilities
        if (!goesOn || !answer.resumed) {
            // Whatever was before is lost for both. The ids still count on, so no old answer fits a new question.
            kept.clear()
            keptBytes = 0
            forgotten = 0
            received = 0
            return Next(same = false, lost = false, again = emptyList())
        }
        confirm(answer.received)
        var lost = forgotten > answer.received
        val oldest = now() - MAX_AGE
        while (kept.isNotEmpty() && kept.first().at < oldest) {
            forgotten = drop().envelope.id
            lost = true
        }
        return Next(same = true, lost = lost, again = kept.map { it.envelope })
    }

    companion object {
        const val MAX_MESSAGES = 512
        const val MAX_BYTES = 8L * 1024 * 1024
        val MAX_AGE = 15.seconds

        /**
         * Whether [body] is sent again after a break. Not what is true only at the moment, and no input: a click
         * must not come seconds late. Letting go is the exception, so that nothing stays held on the PC.
         */
        fun mustArrive(body: Envelope.Body): Boolean =
            when (body) {
                is Envelope.Body.Hello,
                is Envelope.Body.Ping,
                is Envelope.Body.Pong,
                is Envelope.Body.PeerInput,
                is Envelope.Body.ScreenInput,
                is Envelope.Body.PadState,
                is Envelope.Body.PadRumble,
                is Envelope.Body.PcLoad,
                is Envelope.Body.PcLoadRequest,
                is Envelope.Body.RequestKeyFrame,
                -> false

                is Envelope.Body.PcInput -> letsGo(body.value.action)

                is Envelope.Body.PhoneInput -> (body.value.action as? PhoneInput.Action.Button)?.value?.down == false

                else -> true
            }

        private fun letsGo(action: PcInput.Action?): Boolean =
            when (action) {
                is PcInput.Action.Click -> action.value.kind == PcClickKind.PC_CLICK_KIND_RELEASE

                is PcInput.Action.Key -> action.value.phase == PcKeyPhase.PC_KEY_PHASE_UP

                // The dot would stay on the PC's screen.
                is PcInput.Action.Laser -> !action.value.active

                // Said once and true until the next one, so it is no input like the others.
                is PcInput.Action.KeepAwake -> true

                else -> false
            }
    }
}
