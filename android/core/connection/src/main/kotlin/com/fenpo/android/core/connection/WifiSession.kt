package com.fenpo.android.core.connection

import android.util.Log
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.SessionEnd
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.IOException
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TimeMark
import kotlin.time.TimeSource

/** One connection below a [WifiSession]. */
internal interface WifiConnection {
    /** Writes [envelope] as it is. */
    suspend fun send(envelope: Envelope)

    /** Ends it at once, also a write that hangs. */
    fun abort()
}

/**
 * The app's Wi-Fi session with the PC. It outlives its connections when the PC knows how (protocol/README,
 * "A session that goes on"): the [PcSession] the features know stays the same while the connection below it
 * is replaced, what is sent meanwhile waits, and nothing arrives twice. With an older PC it ends with its
 * connection. All but [send] is for the main thread.
 *
 * @param scope Outlives the connections; ends the session when none came in time.
 * @param make Makes what the features see; again when the PC could not go on, as they then start over.
 * @param announce Called with a session that is ready, and with `null` once it is over.
 */
internal class WifiSession<C : WifiConnection>(
    private val scope: CoroutineScope,
    private val ledger: SessionLedger,
    private val make: (WifiSession<C>) -> PcSession,
    private val announce: (PcSession?) -> Unit,
    private val time: TimeSource = TimeSource.Monotonic,
) {
    private val lock = Mutex()
    private val _line = MutableStateFlow(SessionLine(open = false))
    private var brokeAt: TimeMark? = null
    private var patience: Job? = null
    private var announced = false
    private var leaving = false

    /** What the phone last said on a new connection. */
    private var said: Hello? = null

    /** The connection the PC's messages are taken from. */
    private var listening: C? = null

    /** The connection in use. */
    @Volatile var connection: C? = null
        private set

    val line: StateFlow<SessionLine> = _line.asStateFlow()

    /** What the features see. */
    var session: PcSession = make(this)
        private set

    /** The connection broke, and another one may go on with the session. */
    val waits: Boolean get() = announced && line.value.run { !open && !over }

    val over: Boolean get() = line.value.over

    /** Whether the session outlives its connection. */
    val goesOn: Boolean get() = ledger.goesOn && !leaving

    /** How long the PC still waits for the next connection. */
    val timeLeft: Duration get() = GRACE - (brokeAt?.elapsedNow() ?: Duration.ZERO)

    /** Sends [body] on the connection there is, or keeps it for the next one. */
    suspend fun send(
        body: Envelope.Body,
        replyTo: Long = 0,
    ): Long =
        lock.withLock {
            if (over) throw IOException("The session is over")
            // Numbered under the lock: the PC ignores an id that comes after a higher one.
            val envelope = ledger.next(body, replyTo)
            val now = connection
            if (now == null) {
                Log.d(TAG, "${body.javaClass.simpleName} waits for the next connection")
                return envelope.id
            }
            try {
                withContext(NonCancellable) { now.send(envelope) }
            } catch (e: Exception) {
                if (!goesOn) throw e
                // Its reader notices; the message is kept.
                Log.d(TAG, "Not sent, the connection broke: ${e.message}")
                now.abort()
            }
            envelope.id
        }

    /** Says `Hello` on [new]. From here on nothing is taken from the connection before. */
    suspend fun greet(
        new: C,
        local: Hello,
    ) {
        val hello = ledger.next(Envelope.Body.Hello(local))
        listening = new
        said = local
        session.said(local)
        new.send(hello)
    }

    /** Whether [envelope] from [from] is new, so that something may be done with it. */
    fun take(
        from: C,
        envelope: Envelope,
    ): Boolean = from === listening && ledger.take(envelope)

    /**
     * The PC's [answer] to [greet] came: [new] is the connection from now on. The session goes on, or the
     * features get a new one.
     */
    suspend fun goOn(
        new: C,
        answer: Envelope,
    ) {
        val hello = (answer.body as Envelope.Body.Hello).value
        if (over) throw IOException("The PC answered too late")
        patience?.cancel()
        // The PC closed it. A write that still hangs there holds the lock.
        connection?.takeIf { it !== new }?.abort()
        val same =
            lock.withLock {
                val next = ledger.goOn(hello)
                next.again.forEach { new.send(it) }
                connection = new
                if (next.again.isNotEmpty()) Log.i(TAG, "Sent ${next.again.size} message(s) again")
                if (next.lost) Log.i(TAG, "The PC missed something for good")
                // What the PC missed for good the features tell it again, as in any new session.
                (next.same && !next.lost && announced).also { if (!it && announced) renew() }
            }
        brokeAt = null
        session.onEnvelope(answer)
        _line.value = SessionLine(number = _line.value.number + 1, open = true)
        if (same) return
        announced = true
        announce(session)
    }

    private fun renew() {
        session = make(this).also { fresh -> said?.let(fresh::said) }
    }

    /** [lost] is no more. The session waits for the next connection, unless there is one already. */
    fun broke(lost: C) {
        lost.abort()
        if (lost !== connection && lost !== listening) return
        if (over) return
        if (lost === listening) listening = null
        // Nothing is taken from it any more when the PC was greeted on another one.
        connection?.abort()
        connection = null
        if (!goesOn || !announced) {
            end()
            return
        }
        if (line.value.open) _line.value = SessionLine(number = line.value.number + 1, open = false)
        if (brokeAt == null) brokeAt = time.markNow()
        patience?.cancel()
        patience =
            scope.launch {
                delay(timeLeft)
                Log.i(TAG, "No other connection came in time")
                end()
            }
    }

    /** Tells the PC not to wait for the phone. */
    suspend fun leave() {
        if (goesOn && line.value.open) {
            try {
                withTimeoutOrNull(LEAVE_LIMIT) { send(Envelope.Body.SessionEnd(SessionEnd())) }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                Log.d(TAG, "The PC does not know that the phone leaves: ${e.message}")
            }
        }
        leaves()
    }

    /** One of the two sides leaves on purpose: the session ends with this connection. */
    fun leaves() {
        leaving = true
        if (waits) end()
    }

    fun end() {
        if (over) return
        connection?.abort()
        connection = null
        listening = null
        _line.value = SessionLine(number = line.value.number + 1, open = false, over = true)
        announce(null)
        // Last, as this may run in it.
        patience?.cancel()
    }

    /** The connection in use, or the next one; `null` when the session ended. */
    suspend fun nextConnection(): C? {
        line.first { it.open || it.over }
        return connection
    }

    companion object {
        private const val TAG = "FenpoWifi"

        /** As long as each side waits for the other after a break. */
        val GRACE = 12.seconds
        private val LEAVE_LIMIT = 1.seconds
    }
}
