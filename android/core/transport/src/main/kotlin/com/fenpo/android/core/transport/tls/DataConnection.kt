package com.fenpo.android.core.transport.tls

import okio.BufferedSink
import okio.BufferedSource
import okio.buffer
import okio.sink
import okio.source
import java.io.Closeable
import java.net.DatagramSocket
import java.net.Socket
import javax.net.ssl.SSLSocket
import kotlin.time.Duration

/**
 * A TLS connection that carries one file transfer: `[uint32 length][TransferStreamHeader]` from the
 * phone, then the raw bytes of every file in offer order (transfer.proto). [TransferStream] reads
 * and writes those parts.
 *
 * @param tcp The connection below [socket].
 */
public class DataConnection(
    private val socket: SSLSocket,
    private val tcp: Socket = socket,
) : Closeable {
    public val source: BufferedSource = socket.inputStream.source().buffer()
    public val sink: BufferedSink = socket.outputStream.sink().buffer()

    /** Makes a UDP socket take the same way to the PC as this connection. */
    public var bindDatagrams: (DatagramSocket) -> Unit = {}

    /** How long one read may wait before failing with a timeout. */
    public fun setReadTimeout(timeout: Duration) {
        socket.soTimeout = timeout.inWholeMilliseconds.toInt().coerceAtLeast(1)
    }

    /**
     * Ends the connection at once, from another thread and without TLS's goodbye: [close] waits for a
     * write that does not get through, which is what a PC that went away leaves behind.
     */
    public fun abort() {
        runCatching { tcp.shutdownInput() }
        runCatching { tcp.shutdownOutput() }
        runCatching { tcp.close() }
    }

    override fun close() {
        runCatching { socket.close() }
    }
}
