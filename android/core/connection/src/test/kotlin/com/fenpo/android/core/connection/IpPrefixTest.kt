package com.fenpo.android.core.connection

import com.fenpo.android.core.transport.Endpoint
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class IpPrefixTest {
    private val pc =
        listOf(
            "192.168.1.14:5000",
            "10.8.0.2:5000",
            "100.101.7.3:5000",
            "[fd7a:115c::3]:5000",
        ).mapNotNull(Endpoint::parse)

    private fun prefix(text: String) =
        checkNotNull(IpPrefix.of(text.substringBefore('/'), text.substringAfter('/').toInt()))

    private fun overVpn(
        routes: List<String>,
        phone: List<String>,
    ) = VpnAddresses.reachable(pc, routes.map(::prefix), phone).map { it.host }

    @Test
    fun aPrefixHoldsItsAddresses() {
        assertTrue("192.168.1.200" in prefix("192.168.1.14/24"))
        assertFalse("192.168.2.1" in prefix("192.168.1.14/24"))
        assertTrue("172.20.10.9" in prefix("172.20.10.1/28"))
        assertFalse("172.20.10.17" in prefix("172.20.10.1/28"))
        assertTrue("fe80::2%wlan0" in prefix("fe80::1/64"))
        assertFalse("::1" in prefix("0.0.0.0/0"))
    }

    @Test
    fun namesAndNonsenseAreNoAddresses() {
        assertNull(IpPrefix.of("pc.local", 24))
        assertNull(IpPrefix.of("300.1.1.1", 24))
        assertNull(IpPrefix.of("10.0.0.1", 33))
        assertFalse("pc.local" in prefix("0.0.0.0/0"))
    }

    @Test
    fun aVpnThatOnlyLeadsToTheInternetIsNoWayToThePc() {
        assertEquals(emptyList(), overVpn(listOf("0.0.0.0/0", "::/0"), listOf("172.16.5.2")))
        assertEquals(emptyList(), overVpn(listOf("0.0.0.0/1", "128.0.0.0/1"), listOf("172.16.5.2")))
    }

    @Test
    fun aVpnLeadsToItsRoutesAndItsOwnNet() {
        assertEquals(listOf("192.168.1.14"), overVpn(listOf("0.0.0.0/0", "192.168.1.0/24"), listOf("172.16.5.2")))
        assertEquals(listOf("10.8.0.2"), overVpn(listOf("0.0.0.0/0"), listOf("10.8.0.6")))
        assertEquals(listOf("fd7a:115c::3"), overVpn(listOf("fd7a:115c::/48"), listOf("fd7a:115c::9")))
    }

    @Test
    fun tailscaleAddressesReachEachOther() {
        assertEquals(listOf("100.101.7.3"), overVpn(listOf("0.0.0.0/0"), listOf("100.64.1.1")))
        assertEquals(emptyList(), overVpn(listOf("0.0.0.0/0"), listOf("100.1.1.1")))
    }

    @Test
    fun thePhonesOwnNetworksAreFound() {
        val usb = PhoneInterface("rndis0", listOf("192.168.42.129" to 24, "fe80::1" to 64))
        val interfaces =
            listOf(
                PhoneInterface("lo", listOf("127.0.0.1" to 8), loopback = true),
                PhoneInterface("wlan0", listOf("192.168.1.6" to 24)),
                PhoneInterface("rmnet_data0", listOf("10.20.30.40" to 30)),
                PhoneInterface("tun0", listOf("10.8.0.6" to 24)),
                PhoneInterface("ap0", listOf("192.168.43.1" to 24), up = false),
                PhoneInterface("p2p0", listOf("169.254.3.4" to 16)),
                PhoneInterface("dummy0", listOf("fe80::2" to 64)),
                usb,
            )
        assertEquals(listOf(usb), OwnNetworks.of(interfaces, setOf("wlan0")))
    }

    @Test
    fun onlyAddressesOnTheOwnNetworkAreTried() {
        val own =
            listOf(
                PhoneInterface("rndis0", listOf("192.168.42.129" to 24)),
                PhoneInterface("swlan0", listOf("192.168.43.1" to 24)),
            )
        val addresses =
            listOf("192.168.1.14:5000", "192.168.42.10:5000", "192.168.43.1:5000", "192.168.43.77:5000")
                .mapNotNull(Endpoint::parse)
        assertEquals(
            listOf("192.168.42.10" to LinkKind.USB, "192.168.43.77" to LinkKind.HOTSPOT),
            OwnNetworks.reachable(addresses, own).map { (endpoint, kind) -> endpoint.host to kind },
        )
    }

    @Test
    fun theNameTellsWhatAnInterfaceIs() {
        assertEquals(LinkKind.USB, OwnNetworks.kindOf("ncm0"))
        assertEquals(LinkKind.HOTSPOT, OwnNetworks.kindOf("softap0"))
        assertEquals(LinkKind.HOTSPOT, OwnNetworks.kindOf("wlan1"))
        assertEquals(LinkKind.WIFI, OwnNetworks.kindOf("br0"))
    }
}
