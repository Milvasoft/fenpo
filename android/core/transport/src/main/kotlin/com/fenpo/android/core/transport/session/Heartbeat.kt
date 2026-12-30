package com.fenpo.android.core.transport.session

import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Ping
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.delay
import kotlinx.coroutines.withTimeoutOrNull
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong
import kotlin.random.Random
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

/**
 * Application-level liveness check with `Ping`/`Pong` (hello.proto). A BLE link can stay up while
 * nothing on the PC listens any more (device test A2: the GATT link survived the service being
 * removed, Android reused its cached GATT table), so only an answered `Ping` proves the other side.
 *
 * @param send Sends one message body on the channel being checked.
 */
public class Heartbeat(
    private val interval: Duration = 30.seconds,
    private val timeout: Duration = 10.seconds,
    private val send: suspend (Envelope.Body) -> Unit,
) {
    private val waiting = ConcurrentHashMap<Long, CompletableDeferred<Unit>>()
    private val nonces = AtomicLong(Random.nextLong())

    /**
     * Pings every [interval]. A `Ping` that goes unanswered for [timeout] is followed by a second one
     * at once, because a sleeping phone or a busy network loses one now and then; returns when that
     * one stays unanswered too.
     */
    public suspend fun run() {
        do {
            delay(interval)
        } while (isAnswered())
    }

    /** A late answer to the first `Ping` counts as well: it proves the other side is there. */
    private suspend fun isAnswered(): Boolean {
        val answered = CompletableDeferred<Unit>()
        val sent = mutableListOf<Long>()
        try {
            repeat(ATTEMPTS) {
                val nonce = nonces.incrementAndGet()
                sent += nonce
                waiting[nonce] = answered
                send(Envelope.Body.Ping(Ping(nonce = nonce)))
                if (withTimeoutOrNull(timeout) { answered.await() } != null) return true
            }
            return false
        } finally {
            sent.forEach { waiting.remove(it) }
        }
    }

    /** Call for every `Pong` received on the channel. */
    public fun onPong(nonce: Long) {
        waiting[nonce]?.complete(Unit)
    }

    private companion object {
        const val ATTEMPTS = 2
    }
}
