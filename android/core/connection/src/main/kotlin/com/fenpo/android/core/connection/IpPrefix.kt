package com.fenpo.android.core.connection

import com.fenpo.android.core.transport.Endpoint
import java.net.InetAddress

/** The addresses that share the first [length] bits of [address], e.g. 192.168.42.0/24. */
internal class IpPrefix private constructor(
    private val address: ByteArray,
    val length: Int,
) {
    val isIpv4: Boolean get() = address.size == IPV4_BYTES

    /** Whether [host], an address without brackets, lies in here. */
    operator fun contains(host: String): Boolean {
        val other = bytesOf(host) ?: return false
        if (other.size != address.size) return false
        for (bit in 0 until length) {
            val mask = TOP_BIT shr (bit % Byte.SIZE_BITS)
            if ((address[bit / Byte.SIZE_BITS].toInt() xor other[bit / Byte.SIZE_BITS].toInt()) and mask !=
                0
            ) {
                return false
            }
        }
        return true
    }

    companion object {
        private const val IPV4_BYTES = 4
        private const val TOP_BIT = 0x80
        private val IPV4 = Regex("""(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})""")
        private val IPV6 = Regex("""[0-9a-fA-F:]*:[0-9a-fA-F:.]*""")

        /** @return `null` when [host] is no address or [length] does not fit it. */
        fun of(
            host: String,
            length: Int,
        ): IpPrefix? {
            val bytes = bytesOf(host) ?: return null
            return if (length in 0..bytes.size * Byte.SIZE_BITS) IpPrefix(bytes, length) else null
        }

        /** Only written addresses: a name would send the phone to a name server. */
        private fun bytesOf(host: String): ByteArray? {
            val plain = host.substringBefore('%')
            IPV4.matchEntire(plain)?.let { match ->
                val parts = match.groupValues.drop(1).map { it.toInt() }
                return if (parts.all { it <= 255 }) ByteArray(IPV4_BYTES) { parts[it].toByte() } else null
            }
            if (!IPV6.matches(plain)) return null
            return runCatching { InetAddress.getByName(plain).address }.getOrNull()
        }
    }
}

/**
 * Which of the PC's addresses lie behind the user's own VPN (Tailscale, WireGuard, ZeroTier...). Most
 * VPNs only lead to the internet; there the PC's addresses would just cost time, or reach a stranger's
 * device with the same address.
 */
internal object VpnAddresses {
    /** The range of Tailscale and of providers' own networks (RFC 6598). */
    private val SHARED = checkNotNull(IpPrefix.of("100.64.0.0", 10))
    private const val OWN_NET = 24

    /** Shorter than this a route means "everything": VPN apps write it as 0.0.0.0/0 or as two halves. */
    private const val EVERYTHING = 1

    /**
     * @param routes Where the VPN's network leads.
     * @param phoneAddresses The phone's own addresses in the VPN.
     */
    fun reachable(
        endpoints: List<Endpoint>,
        routes: List<IpPrefix>,
        phoneAddresses: List<String>,
    ): List<Endpoint> {
        val near =
            routes.filter { it.length > EVERYTHING } +
                phoneAddresses.mapNotNull { IpPrefix.of(it, OWN_NET) }.filter { it.isIpv4 } +
                listOfNotNull(SHARED.takeIf { phoneAddresses.any { address -> address in SHARED } })
        return endpoints.filter { endpoint -> near.any { endpoint.host in it } }
    }
}

/**
 * One network interface of the phone.
 *
 * @property networks The phone's addresses there, each with the length of its network.
 */
internal data class PhoneInterface(
    val name: String,
    val networks: List<Pair<String, Int>>,
    val up: Boolean = true,
    val loopback: Boolean = false,
)

/**
 * The networks the phone makes itself: a hotspot, or its internet shared over a USB cable. Android
 * reports them to no app as a `Network`; the PC is on them all the same.
 */
internal object OwnNetworks {
    private val USB = listOf("rndis", "ncm", "usb", "ecm")
    private val HOTSPOT = listOf("ap", "swlan", "softap", "wlan", "bt-pan")

    /** Mobile data, also the part of it calls use, and VPNs. */
    private val NOT_LOCAL =
        listOf(
            "rmnet",
            "r_rmnet",
            "ccmni",
            "cc2mni",
            "pdp",
            "wwan",
            "seth",
            "v4-",
            "clat",
            "epdg",
            "ipsec",
            "tun",
            "ppp",
        )
    private val LINK_LOCAL = checkNotNull(IpPrefix.of("169.254.0.0", 16))

    /** @param networkNames Interfaces of the networks Android does report: those have their own way. */
    fun of(
        interfaces: List<PhoneInterface>,
        networkNames: Set<String>,
    ): List<PhoneInterface> =
        interfaces.filter { own ->
            own.up && !own.loopback && own.name !in networkNames &&
                NOT_LOCAL.none { own.name.startsWith(it) } && own.subnets().isNotEmpty()
        }

    /** [endpoints] on one of [own], the phone's own address there left out, each with what it is. */
    fun reachable(
        endpoints: List<Endpoint>,
        own: List<PhoneInterface>,
    ): List<Pair<Endpoint, LinkKind>> =
        endpoints.mapNotNull { endpoint ->
            own
                .firstOrNull { phone ->
                    phone.networks.none { it.first == endpoint.host } && phone.subnets().any { endpoint.host in it }
                }?.let { endpoint to kindOf(it.name) }
        }

    /** What the user calls the interface [name], as far as the name tells it. */
    fun kindOf(name: String): LinkKind =
        when {
            USB.any { name.startsWith(it) } -> LinkKind.USB
            HOTSPOT.any { name.startsWith(it) } -> LinkKind.HOTSPOT
            else -> LinkKind.WIFI
        }

    /** A shared connection always has IPv4; what has none (or gave up asking for it) leads nowhere. */
    private fun PhoneInterface.subnets(): List<IpPrefix> =
        networks
            .filterNot { it.first in LINK_LOCAL }
            .mapNotNull { (address, length) -> IpPrefix.of(address, length) }
            .filter { it.isIpv4 }
}
