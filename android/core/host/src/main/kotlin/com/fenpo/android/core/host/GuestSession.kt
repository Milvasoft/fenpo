package com.fenpo.android.core.host

import com.fenpo.android.core.protocol.ProtocolVersion
import com.fenpo.android.core.transport.EnvelopeFraming
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import okio.ByteString

/**
 * Another phone that may use this one.
 *
 * @property id The device id it paired with.
 * @property certificateSha256 Its TLS certificate, which is what it is known by.
 */
public data class Guest(
    val id: String,
    val name: String,
    val certificateSha256: ByteString,
)

/** The control connection of a [guest] after both said `Hello`. */
public class GuestSession internal constructor(
    public val guest: Guest,
    public val hello: Hello,
    private val data: DataConnection,
) {
    private val lock = Mutex()
    private var nextId = 1L

    /** What the guest sends, without `Hello` and `Ping`; closed with the session. */
    public val incoming: Channel<Envelope> = Channel(MOST_WAITING)

    public fun offers(capability: Capability): Boolean = capability in hello.capabilities

    /**
     * Sends [body], answering [replyTo] (0 if none).
     *
     * @throws java.io.IOException when the connection is gone.
     */
    public suspend fun send(
        body: Envelope.Body,
        replyTo: Long = 0,
    ) {
        lock.withLock {
            val envelope = Envelope(version = ProtocolVersion.V1, id = nextId++, reply_to = replyTo, body = body)
            withContext(Dispatchers.IO) { EnvelopeFraming.write(data.sink, envelope) }
        }
    }

    /** Ends the session at once. */
    public fun end(): Unit = data.abort()

    private companion object {
        /** More than that waiting holds the guest up instead of filling the memory. */
        const val MOST_WAITING = 256
    }
}
