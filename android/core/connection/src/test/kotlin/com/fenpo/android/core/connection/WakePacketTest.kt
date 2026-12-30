package com.fenpo.android.core.connection

import com.fenpo.android.core.data.pc.WakeAddress
import com.fenpo.protocol.v1.WakeTarget
import okio.ByteString.Companion.decodeHex
import org.junit.Test
import java.io.IOException
import java.net.DatagramPacket
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class WakePacketTest {
    private val mac = "0a1b2c3d4e5f"

    @Test
    fun isSixTimesFfAndSixteenTimesTheAddress() {
        assertContentEquals(
            ("ff".repeat(6) + mac.repeat(16)).decodeHex().toByteArray(),
            WakePacket.bytes(mac.decodeHex()),
        )
    }

    @Test
    fun goesToTheBroadcastAndToThePc() {
        val packets = WakePacket.datagrams(WakeAddress(mac, "192.168.1.20", "192.168.1.255"))
        assertEquals(listOf("192.168.1.255", "192.168.1.20"), packets.map { it.address.hostAddress })
        assertEquals(listOf(9, 9), packets.map { it.port })
        assertEquals(102, packets.first().length)
    }

    @Test
    fun anAddressWithoutARouteDoesNotKeepTheOthersBack() {
        val packets = WakePacket.datagrams(WakeAddress(mac, "192.168.1.20", "10.9.9.255"))
        val sent = mutableListOf<String?>()
        val send = { packet: DatagramPacket ->
            if (packet.address.hostAddress == "10.9.9.255") throw IOException("Network is unreachable")
            sent += packet.address.hostAddress
            Unit
        }
        assertTrue(WakePacket.sendAll(packets, send))
        assertEquals(listOf<String?>("192.168.1.20"), sent)
        assertFalse(WakePacket.sendAll(packets.take(1), send))
    }

    @Test
    fun keepsOnlyWhatCanBeUsed() {
        val good = WakeTarget(mac = mac.decodeHex(), address = "192.168.1.20", broadcast = "192.168.1.255")
        val targets =
            listOf(
                good,
                good.copy(mac = "0a1b".decodeHex()),
                good.copy(address = "example.com", broadcast = "192.168.1.999"),
                good.copy(address = "pc.local"),
            )
        assertEquals(
            listOf(
                WakeAddress(mac, "192.168.1.20", "192.168.1.255"),
                WakeAddress(mac, "", "192.168.1.255"),
            ),
            WakePacket.valid(targets),
        )
    }
}
