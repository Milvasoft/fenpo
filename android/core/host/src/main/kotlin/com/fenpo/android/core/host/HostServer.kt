package com.fenpo.android.core.host

import com.fenpo.android.core.protocol.ProtocolVersion
import com.fenpo.android.core.transport.EnvelopeFraming
import com.fenpo.android.core.transport.TransferStream
import com.fenpo.android.core.transport.session.HelloNegotiation
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.android.core.transport.tls.TlsIdentity
import com.fenpo.android.core.transport.tls.sha256
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Error
import com.fenpo.protocol.v1.ErrorCode
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.PairingFailure
import com.fenpo.protocol.v1.PairingRequest
import com.fenpo.protocol.v1.PairingResult
import com.fenpo.protocol.v1.Pong
import com.fenpo.protocol.v1.TransferStreamHeader
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import okio.ByteString
import okio.ByteString.Companion.toByteString
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketTimeoutException
import java.security.SecureRandom
import java.security.cert.X509Certificate
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Semaphore
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import javax.net.ssl.X509TrustManager
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

/** What [HostServer] asks of the app around it. */
public interface HostPolicy {
    /** Whether a connection that came in at [address] of this phone is looked at. */
    public fun accepts(address: InetAddress): Boolean = true

    /** What this phone says about itself; its capabilities are what it lets others do now. */
    public suspend fun hello(): Hello

    /** The phone with this certificate, or `null` when it was never paired or was removed. */
    public suspend fun guest(certificateSha256: ByteString): Guest?

    /** Asks the user whether [name] may pair; cancelled when that takes too long. */
    public suspend fun allows(name: String): Boolean

    /** [guest] is paired from now on. One with the same id is replaced. */
    public suspend fun save(guest: Guest)

    /** Serves [session] until it is cancelled, which is when the connection ends. */
    public suspend fun serve(session: GuestSession)

    /** Carries out the data connection of a transfer. It is closed afterwards. */
    public suspend fun transfer(
        guest: Guest,
        header: TransferStreamHeader,
        data: DataConnection,
    )

    /** Writes the stream [open] names. The connection is closed afterwards. */
    public suspend fun stream(
        guest: Guest,
        open: MediaStreamOpen,
        data: DataConnection,
    )

    public fun log(message: String)
}

/**
 * The PC's side of the protocol on a phone, so that another phone can use this one as it uses a PC
 * (protocol/README, "A phone as the other side"): TLS 1.3 with both certificates, pairing with a one-time
 * token, one control connection for each guest and the data connections of transfers and streams.
 *
 * Any certificate gets through the handshake, because a phone that pairs is unknown. What a connection
 * may do is decided by its first message: without a pairing that is only `PairingRequest`.
 */
public class HostServer(
    private val identity: TlsIdentity,
    private val codes: PairingCodes,
    private val policy: HostPolicy,
    private val askLimit: Duration = 60.seconds,
    private val silence: Duration = 90.seconds,
) {
    private val sessions = ConcurrentHashMap<ByteString, GuestSession>()
    private val pairing = Mutex()

    /** A stranger can take these up only, and only until the handshake runs out. */
    private val greeting = Semaphore(MOST_GREETED)

    /** The connected guests. */
    public val connected: Collection<GuestSession> get() = sessions.values

    /** Accepts connections on [listener] until cancelled, and closes it then. */
    public suspend fun run(listener: ServerSocket): Unit =
        coroutineScope {
            val context =
                SSLContext.getInstance(TLS_1_3).apply {
                    init(arrayOf(identity.keyManager), arrayOf(DecidedLater), SecureRandom())
                }
            val closer = launch { awaitCancellation() }
            closer.invokeOnCompletion { runCatching { listener.close() } }
            try {
                while (isActive) {
                    val tcp = withContext(Dispatchers.IO) { listener.accept() }
                    if (!policy.accepts(tcp.localAddress) || !greeting.tryAcquire()) {
                        runCatching { tcp.close() }
                        continue
                    }
                    launch(Dispatchers.IO) { take(tcp, context) }
                }
            } catch (e: IOException) {
                if (isActive) throw e
            } finally {
                closer.cancel()
            }
        }

    /** Tells every guest what this phone offers now. */
    public suspend fun offerChanged() {
        val hello = policy.hello()
        for (session in sessions.values) {
            try {
                session.send(Envelope.Body.Hello(hello))
            } catch (e: IOException) {
                policy.log("Not told ${session.guest.name}: ${e.message}")
            }
        }
    }

    /** Ends what the guest with this certificate has open, after it was removed. */
    public suspend fun dismiss(certificateSha256: ByteString) {
        val session = sessions[certificateSha256] ?: return
        withTimeoutOrNull(GOODBYE) { runCatching { session.send(notPaired()) } }
        session.end()
    }

    private suspend fun take(
        tcp: Socket,
        context: SSLContext,
    ) {
        var greeted = true

        fun known() {
            if (greeted) greeting.release()
            greeted = false
        }
        try {
            coroutineScope {
                // A blocking read does not see cancellation; closing the socket ends it.
                val closer = launch { awaitCancellation() }
                closer.invokeOnCompletion { runCatching { tcp.close() } }
                val data = shakeHands(tcp, context)
                data.use { serve(it.first, it.second, ::known) }
                closer.cancel()
            }
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            policy.log("A connection ended: ${e.message}")
        } finally {
            known()
            runCatching { tcp.close() }
        }
    }

    private inline fun <T> Pair<DataConnection, ByteString>.use(block: (Pair<DataConnection, ByteString>) -> T): T =
        try {
            block(this)
        } finally {
            first.close()
        }

    private fun shakeHands(
        tcp: Socket,
        context: SSLContext,
    ): Pair<DataConnection, ByteString> {
        tcp.tcpNoDelay = true
        val host = tcp.inetAddress.hostAddress
        val socket = context.socketFactory.createSocket(tcp, host, tcp.port, true) as SSLSocket
        socket.useClientMode = false
        socket.enabledProtocols = arrayOf(TLS_1_3)
        socket.needClientAuth = true
        socket.soTimeout = GREET.inWholeMilliseconds.toInt()
        socket.startHandshake()
        val certificate = socket.session.peerCertificates.first() as X509Certificate
        return DataConnection(socket, tcp) to certificate.sha256()
    }

    /** The first message says what the connection is for. */
    private suspend fun serve(
        data: DataConnection,
        certificate: ByteString,
        known: () -> Unit,
    ) {
        val peek = data.source.peek()
        peek.skip(EnvelopeFraming.HEADER_BYTES.toLong())
        // The first field of both messages has another type: a number in Envelope, a text in the header.
        if (peek.readByte() == HEADER_TAG) {
            val guest = policy.guest(certificate) ?: return
            val header = TransferStream.readHeader(data.source)
            known()
            data.setReadTimeout(silence)
            policy.transfer(guest, header, data)
            return
        }
        when (val body = EnvelopeFraming.read(data.source)?.body) {
            is Envelope.Body.PairingRequest -> {
                val guest = pair(data, body.value, certificate) ?: return
                val answer = EnvelopeFraming.read(data.source)?.body as? Envelope.Body.Hello ?: return
                known()
                talk(data, guest, answer.value)
            }

            is Envelope.Body.Hello -> {
                val guest = policy.guest(certificate)
                if (guest == null) {
                    write(data, notPaired())
                    return
                }
                known()
                talk(data, guest, body.value)
            }

            is Envelope.Body.MediaStreamOpen -> {
                val guest = policy.guest(certificate) ?: return
                known()
                policy.stream(guest, body.value, data)
            }

            else -> {
                policy.log("Unexpected first message")
            }
        }
    }

    /** One at a time: the code is good for one phone, and the user is asked one question. */
    private suspend fun pair(
        data: DataConnection,
        request: PairingRequest,
        certificate: ByteString,
    ): Guest? =
        pairing.withLock {
            val failure =
                when (codes.take(request.token)) {
                    TokenCheck.UNKNOWN -> {
                        PairingFailure.PAIRING_FAILURE_TOKEN_INVALID
                    }

                    TokenCheck.EXPIRED -> {
                        PairingFailure.PAIRING_FAILURE_TOKEN_EXPIRED
                    }

                    TokenCheck.GOOD -> {
                        when (withTimeoutOrNull(askLimit) { policy.allows(nameOf(request.device_name)) }) {
                            true -> null
                            false -> PairingFailure.PAIRING_FAILURE_REJECTED_BY_USER
                            null -> PairingFailure.PAIRING_FAILURE_NO_ANSWER
                        }
                    }
                }
            if (failure != null) {
                // An app from before a failure was added has no text for it (pairing.proto).
                val told =
                    failure.takeIf { it.value <= maxOf(request.highest_failure, OLDEST_FAILURES.value) }
                        ?: PairingFailure.PAIRING_FAILURE_REJECTED_BY_USER
                write(data, Envelope.Body.PairingResult(PairingResult(accepted = false, failure = told)))
                return null
            }
            if (request.device_id.isBlank()) return null
            val guest = Guest(request.device_id.take(MOST_ID), nameOf(request.device_name), certificate)
            policy.save(guest)
            val hello = policy.hello()
            write(
                data,
                Envelope.Body.PairingResult(
                    PairingResult(
                        accepted = true,
                        pc_id = hello.device_id,
                        pc_name = hello.device_name,
                        // Phones do not talk over Bluetooth, but every paired side has a key.
                        ble_channel_key = ByteArray(KEY_BYTES).also(SecureRandom()::nextBytes).toByteString(),
                    ),
                ),
            )
            return guest
        }

    private suspend fun talk(
        data: DataConnection,
        guest: Guest,
        hello: Hello,
    ): Unit =
        coroutineScope {
            val session = GuestSession(guest, hello, data)
            // Known before anything is read or said: what changes from here on reaches this session too.
            // The guest opens another one when it lost this one, maybe before this side noticed.
            sessions.put(guest.certificateSha256, session)?.end()
            try {
                if (policy.guest(guest.certificateSha256) == null) {
                    session.send(notPaired())
                    return@coroutineScope
                }
                val mine = policy.hello()
                session.send(Envelope.Body.Hello(mine))
                if (HelloNegotiation.negotiate(mine, hello) == null) {
                    policy.log("No common protocol version with ${guest.name}")
                    return@coroutineScope
                }
                attend(session, data)
            } finally {
                sessions.remove(guest.certificateSha256, session)
                session.incoming.close()
            }
        }

    private suspend fun attend(
        session: GuestSession,
        data: DataConnection,
    ): Unit =
        coroutineScope {
            val serving =
                launch {
                    try {
                        policy.serve(session)
                    } catch (e: CancellationException) {
                        throw e
                    } catch (e: Exception) {
                        policy.log("Serving ${session.guest.name} failed: ${e.stackTraceToString()}")
                        // The guest connects anew; the read below would not see that nobody serves it.
                        session.end()
                    }
                }
            try {
                read(session, data)
            } finally {
                session.incoming.close()
                serving.cancel()
                coroutineContext.cancelChildren()
            }
        }

    private suspend fun CoroutineScope.read(
        session: GuestSession,
        data: DataConnection,
    ) {
        // The guest pings every 30 seconds.
        data.setReadTimeout(silence)
        while (isActive) {
            val envelope =
                try {
                    withContext(Dispatchers.IO) { EnvelopeFraming.read(data.source) } ?: return
                } catch (e: SocketTimeoutException) {
                    policy.log("${session.guest.name} went silent: ${e.message}")
                    return
                }
            when (val body = envelope.body) {
                is Envelope.Body.Ping -> session.send(Envelope.Body.Pong(Pong(nonce = body.value.nonce)), envelope.id)
                is Envelope.Body.Hello, is Envelope.Body.Pong, null -> Unit
                is Envelope.Body.SessionEnd -> return
                else -> session.incoming.send(envelope)
            }
        }
    }

    private suspend fun write(
        data: DataConnection,
        body: Envelope.Body,
    ) = withContext(Dispatchers.IO) {
        EnvelopeFraming.write(data.sink, Envelope(version = ProtocolVersion.V1, id = 1, body = body))
    }

    private fun notPaired() =
        Envelope.Body.Error(Error(code = ErrorCode.ERROR_CODE_NOT_PAIRED, message = "This phone was not paired"))

    private fun nameOf(text: String) = text.filterNot(Char::isISOControl).trim().take(MOST_NAME)

    /** The certificate is looked up after the handshake: a phone that pairs has one nobody knows. */
    private object DecidedLater : X509TrustManager {
        override fun checkClientTrusted(
            chain: Array<out X509Certificate>?,
            authType: String?,
        ) {
            if (chain.isNullOrEmpty()) throw java.security.cert.CertificateException("No client certificate")
        }

        override fun checkServerTrusted(
            chain: Array<out X509Certificate>?,
            authType: String?,
        ): Unit = throw java.security.cert.CertificateException("Only for the server side")

        override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
    }

    private companion object {
        const val TLS_1_3 = "TLSv1.3"
        const val MOST_GREETED = 16
        const val MOST_NAME = 60
        const val MOST_ID = 64
        const val KEY_BYTES = 32

        /** Field 1 as a length-delimited value, `TransferStreamHeader.transfer_id`. */
        const val HEADER_TAG: Byte = 0x0A
        val OLDEST_FAILURES = PairingFailure.PAIRING_FAILURE_PROTOCOL_MISMATCH
        val GREET = 10.seconds
        val GOODBYE = 1.seconds
    }
}
