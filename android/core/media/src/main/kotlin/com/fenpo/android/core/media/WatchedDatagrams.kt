package com.fenpo.android.core.media

import android.os.SystemClock
import android.util.Log
import com.fenpo.android.core.transport.media.DatagramReceiver
import com.fenpo.android.core.transport.media.DatagramSeal
import com.fenpo.protocol.v1.MediaDatagrams
import com.fenpo.protocol.v1.StreamPacket
import okio.ByteString.Companion.toByteString
import java.io.Closeable
import java.io.IOException
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetSocketAddress
import java.net.SocketAddress
import java.net.SocketTimeoutException
import java.security.SecureRandom
import kotlin.concurrent.thread

/**
 * Takes the PC's pictures as datagrams (protocol/README "Pictures as datagrams"), on a thread of its own.
 *
 * @param show Gets pictures in the form of the media connection.
 */
internal class WatchedDatagrams private constructor(
    private val socket: DatagramSocket,
    show: (StreamPacket) -> Unit,
) : Closeable {
    private val key = ByteArray(DatagramSeal.KEY_BYTES).also { SecureRandom().nextBytes(it) }
    private val began = System.nanoTime()
    private val receiver = DatagramReceiver(key, { (System.nanoTime() - began) / 1_000_000 }, show, ::answer)
    private var from: SocketAddress? = null

    /** What the first frame of the media connection says about it. */
    val offer = MediaDatagrams(port = socket.localPort, key = key.toByteString())

    init {
        thread(name = "FenpoDatagrams", block = ::run)
    }

    override fun close() = socket.close()

    private fun run() {
        val packet = DatagramPacket(ByteArray(LARGEST), LARGEST)
        while (!socket.isClosed) {
            try {
                packet.length = LARGEST
                socket.receive(packet)
                if (receiver.take(packet.data, packet.length)) from = packet.socketAddress
            } catch (_: SocketTimeoutException) {
                // Time to look for what is missing.
            } catch (e: IOException) {
                if (socket.isClosed) return
                Log.d(TAG, "Datagram not received: ${e.message}")
                SystemClock.sleep(TICK_MS.toLong())
            }
            receiver.tick()
        }
    }

    private fun answer(datagram: ByteArray) {
        val to = from ?: return
        try {
            socket.send(DatagramPacket(datagram, datagram.size, to))
        } catch (e: IOException) {
            // Lost, like any other datagram may be.
            if (!socket.isClosed) Log.d(TAG, "Report not sent: ${e.message}")
        }
    }

    companion object {
        private const val TAG = "FenpoMedia"
        private const val LARGEST = 2048
        private const val TICK_MS = 5
        private const val WAITING_BYTES = 2 * 1024 * 1024

        /**
         * Listens on a free port.
         *
         * @param bind Puts the socket on the network of the media connection.
         * @return `null` when that is not possible: the pictures then come on the connection.
         */
        fun open(
            bind: (DatagramSocket) -> Unit,
            show: (StreamPacket) -> Unit,
        ): WatchedDatagrams? {
            val socket =
                try {
                    DatagramSocket(null as SocketAddress?)
                } catch (e: IOException) {
                    Log.i(TAG, "No datagrams: ${e.message}")
                    return null
                }
            return try {
                bind(socket)
                socket.receiveBufferSize = WAITING_BYTES
                socket.soTimeout = TICK_MS
                socket.bind(InetSocketAddress(0))
                WatchedDatagrams(socket, show)
            } catch (e: IOException) {
                Log.i(TAG, "No datagrams on this network: ${e.message}")
                socket.close()
                null
            }
        }
    }
}
