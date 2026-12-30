package com.fenpo.android.core.connection

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import com.fenpo.android.core.transport.Endpoint
import dagger.hilt.android.qualifiers.ApplicationContext
import java.net.DatagramSocket
import javax.inject.Inject
import javax.net.SocketFactory

/**
 * The Wi-Fi or Ethernet network the phone is on now, for one-time connections like pairing. Without
 * it a phone on a Wi-Fi without internet would look for the PC over mobile data. The running
 * connection follows networks itself ([WifiLink]).
 */
class LocalNetwork
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
    ) {
        private val connectivity: ConnectivityManager = context.getSystemService(ConnectivityManager::class.java)

        /** Whether the phone is on a Wi-Fi or Ethernet network. */
        val available: Boolean get() = current() != null

        /** Makes sockets on the local network; the system's default ones when there is none (the phone's own hotspot). */
        fun socketFactory(): SocketFactory = current()?.socketFactory ?: SocketFactory.getDefault()

        /**
         * Makes [socket] use the local network.
         *
         * @return `false` when the phone is on none.
         */
        fun bind(socket: DatagramSocket): Boolean = current()?.bindSocket(socket) != null

        /** [endpoints] with the ones on the phone's own subnet first: the others of a PC only cost time. */
        fun order(endpoints: List<Endpoint>): List<Endpoint> {
            val addresses =
                current()
                    ?.let(connectivity::getLinkProperties)
                    ?.linkAddresses
                    .orEmpty()
                    .mapNotNull { it.address.hostAddress }
            return AddressOrder.forNetwork(endpoints, addresses)
        }

        @Suppress("DEPRECATION") // The callback that replaces it answers later; pairing asks once.
        private fun current(): Network? =
            connectivity.allNetworks.firstOrNull { network ->
                val capabilities = connectivity.getNetworkCapabilities(network) ?: return@firstOrNull false
                !capabilities.hasTransport(NetworkCapabilities.TRANSPORT_VPN) &&
                    (
                        capabilities.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) ||
                            capabilities.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET)
                    )
            }
    }
