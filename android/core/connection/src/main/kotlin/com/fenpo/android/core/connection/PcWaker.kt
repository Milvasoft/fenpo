package com.fenpo.android.core.connection

import android.util.Log
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.pc.WakeAddress
import com.fenpo.protocol.v1.WakeTarget
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext
import okio.ByteString
import okio.ByteString.Companion.decodeHex
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import javax.inject.Inject
import kotlin.time.Duration.Companion.milliseconds

/**
 * Wakes the paired PC from sleep with a magic packet on the local network (protocol/README, "Waking
 * the PC"). The PC said while it was connected which of its network adapters Windows lets wake it.
 */
class PcWaker
    @Inject
    constructor(
        private val pairedPcRepository: PairedPcRepository,
        private val localNetwork: LocalNetwork,
    ) {
        /**
         * Sends the wake signal to every adapter the PC named.
         *
         * @return `false` when nothing could be sent, e.g. without Wi-Fi. Nobody confirms a packet that
         *   was sent: the PC simply appears.
         */
        suspend fun wake(): Boolean =
            withContext(Dispatchers.IO) {
                val targets =
                    pairedPcRepository.pairedPc
                        .first()
                        ?.wakeAddresses
                        .orEmpty()
                try {
                    DatagramSocket().use { socket ->
                        if (!localNetwork.bind(socket)) return@withContext false
                        socket.broadcast = true
                        val packets = targets.flatMap(WakePacket::datagrams)
                        var sent = false
                        repeat(REPEATS) { round ->
                            // Wi-Fi does not repeat a lost broadcast.
                            if (round > 0) delay(PAUSE)
                            if (WakePacket.sendAll(packets, socket::send)) sent = true
                        }
                        Log.i(TAG, "Wake signal for ${targets.size} adapter(s) ${if (sent) "sent" else "not sent"}")
                        sent
                    }
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    Log.w(TAG, "The wake signal was not sent: ${e.message}")
                    false
                }
            }

        private companion object {
            const val TAG = "FenpoWake"
            const val REPEATS = 3
            val PAUSE = 200.milliseconds
        }
    }

/** The magic packet and where it goes. */
internal object WakePacket {
    private const val PORT = 9
    private const val MAC_BYTES = 6
    private const val REPEATS = 16
    private val IPV4 = Regex("""(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})""")

    /** 6 bytes FF, then the adapter's address 16 times. */
    fun bytes(mac: ByteString): ByteArray {
        val address = mac.toByteArray()
        return ByteArray(MAC_BYTES) { -1 } + ByteArray(MAC_BYTES * REPEATS) { address[it % MAC_BYTES] }
    }

    /** The PC's own address reaches it while the router still knows it, the broadcast otherwise. */
    fun datagrams(target: WakeAddress): List<DatagramPacket> {
        val packet = bytes(target.mac.decodeHex())
        return listOf(target.broadcast, target.address)
            .filter { it.isNotEmpty() }
            .map { DatagramPacket(packet, packet.size, InetAddress.getByName(it), PORT) }
    }

    /**
     * Sends all [packets]; an address without a route must not keep the others back.
     *
     * @return whether at least one went out.
     */
    fun sendAll(
        packets: List<DatagramPacket>,
        send: (DatagramPacket) -> Unit,
    ): Boolean = packets.count { runCatching { send(it) }.isSuccess } > 0

    /** What to keep of the PC's list: only whole adapter addresses and plain IPv4 addresses. */
    fun valid(targets: List<WakeTarget>): List<WakeAddress> =
        targets
            .filter { it.mac.size == MAC_BYTES }
            .map { WakeAddress(it.mac.hex(), it.address.orNothing(), it.broadcast.orNothing()) }
            .filter { it.address.isNotEmpty() || it.broadcast.isNotEmpty() }

    private fun String.orNothing(): String =
        takeIf { text ->
            IPV4
                .matchEntire(text)
                ?.groupValues
                ?.drop(1)
                ?.all { it.toInt() <= 255 } == true
        }.orEmpty()
}
