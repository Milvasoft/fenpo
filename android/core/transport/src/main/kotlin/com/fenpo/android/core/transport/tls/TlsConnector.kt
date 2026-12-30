package com.fenpo.android.core.transport.tls

import com.fenpo.android.core.transport.Endpoint
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okio.ByteString
import java.net.InetSocketAddress
import java.net.Socket
import java.security.SecureRandom
import java.util.concurrent.atomic.AtomicBoolean
import javax.net.SocketFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLSocket
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

/**
 * Opens the phone's side of the data channel (④): TLS 1.3 only, this device's certificate as the
 * client certificate, and the PC's certificate pinned by its SHA-256 (docs/ARCHITECTURE.md,
 * "Eşleşme ve güvenlik").
 */
public class TlsConnector(
    private val identity: TlsIdentity,
    private val connectTimeout: Duration = 5.seconds,
    private val handshakeTimeout: Duration = 10.seconds,
) {
    /**
     * Connects to [endpoint] and completes the handshake, for the control connection.
     *
     * @param pinnedCertificateSha256 Expected SHA-256 of the PC certificate.
     * @param socketFactory Makes the TCP socket, e.g. one bound to the Wi-Fi network.
     * @throws java.io.IOException on network failures; [Throwable.isPinMismatch] tells a wrong
     *   certificate apart.
     */
    public suspend fun connect(
        endpoint: Endpoint,
        pinnedCertificateSha256: ByteString,
        socketFactory: SocketFactory = SocketFactory.getDefault(),
    ): EnvelopeConnection {
        val (socket, tcp) = handshake(endpoint, pinnedCertificateSha256, socketFactory)
        return EnvelopeConnection(socket, tcp)
    }

    /**
     * Connects to [endpoint] for a file transfer data connection (transfer.proto): the same pinned
     * TLS as the control connection, then a stream header and raw bytes.
     */
    public suspend fun connectData(
        endpoint: Endpoint,
        pinnedCertificateSha256: ByteString,
        socketFactory: SocketFactory = SocketFactory.getDefault(),
    ): DataConnection {
        val (socket, tcp) = handshake(endpoint, pinnedCertificateSha256, socketFactory)
        return DataConnection(socket, tcp)
    }

    /**
     * Cancelling it ends it at once: several of these may race, and the others must not hold up the winner.
     *
     * @return the TLS socket and the TCP socket below it.
     */
    private suspend fun handshake(
        endpoint: Endpoint,
        pinnedCertificateSha256: ByteString,
        socketFactory: SocketFactory,
    ): Pair<SSLSocket, Socket> =
        coroutineScope {
            val raw = withContext(Dispatchers.IO) { socketFactory.createSocket() }
            val done = AtomicBoolean()
            // A blocking connect or read does not see cancellation; closing the socket ends it.
            val closer = launch { awaitCancellation() }
            closer.invokeOnCompletion { if (!done.get()) runCatching { raw.close() } }
            try {
                val socket = withContext(Dispatchers.IO) { shakeHands(raw, endpoint, pinnedCertificateSha256) }
                done.set(true)
                socket to raw
            } finally {
                closer.cancel()
            }
        }

    private fun shakeHands(
        raw: Socket,
        endpoint: Endpoint,
        pinnedCertificateSha256: ByteString,
    ): SSLSocket {
        val context = SSLContext.getInstance(TLS_1_3)
        context.init(
            arrayOf(identity.keyManager),
            arrayOf(PinnedTrustManager(pinnedCertificateSha256)),
            SecureRandom(),
        )
        raw.tcpNoDelay = true
        raw.connect(InetSocketAddress(endpoint.host, endpoint.port), connectTimeout.inWholeMilliseconds.toInt())
        val socket = context.socketFactory.createSocket(raw, endpoint.host, endpoint.port, true) as SSLSocket
        socket.enabledProtocols = arrayOf(TLS_1_3)
        socket.useClientMode = true
        socket.soTimeout = handshakeTimeout.inWholeMilliseconds.toInt()
        socket.startHandshake()
        return socket
    }

    private companion object {
        const val TLS_1_3 = "TLSv1.3"
    }
}
