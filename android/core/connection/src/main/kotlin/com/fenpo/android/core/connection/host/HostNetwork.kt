package com.fenpo.android.core.connection.host

import android.content.Context
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.net.nsd.NsdManager
import android.net.nsd.NsdServiceInfo
import android.util.Log
import com.fenpo.android.core.transport.Endpoint
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.channels.trySendBlocking
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.distinctUntilChanged
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import javax.inject.Inject

/** Where other phones reach this one: Wi-Fi, its own hotspot and a VPN, never the mobile network. */
internal class HostNetwork
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
    ) {
        private val connectivity = context.getSystemService(ConnectivityManager::class.java)
        private val nsd = context.getSystemService(NsdManager::class.java)

        /** This phone's addresses now and whenever they change. */
        fun addresses(): Flow<List<InetAddress>> =
            callbackFlow {
                val callback =
                    object : ConnectivityManager.NetworkCallback() {
                        override fun onAvailable(network: Network) = tell()

                        override fun onLost(network: Network) = tell()

                        override fun onLinkPropertiesChanged(
                            network: Network,
                            linkProperties: LinkProperties,
                        ) = tell()

                        private fun tell() {
                            trySendBlocking(current())
                        }
                    }
                // Without the restriction it leaves out by default, a VPN counts too.
                val every =
                    NetworkRequest.Builder().removeCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build()
                connectivity.registerNetworkCallback(every, callback)
                send(current())
                awaitClose { connectivity.unregisterNetworkCallback(callback) }
            }.conflate().distinctUntilChanged()

        fun current(): List<InetAddress> {
            val mobile = mobileInterfaces()
            val interfaces = runCatching { NetworkInterface.getNetworkInterfaces()?.toList() }.getOrNull().orEmpty()
            return interfaces
                .filter { runCatching { it.isUp && !it.isLoopback }.getOrDefault(false) }
                // "v4-…" stands on a mobile interface that has IPv6 only.
                .filter { it.name.removePrefix("v4-") !in mobile }
                .flatMap { it.inetAddresses.toList() }
                .filter { it is Inet4Address && !it.isLoopbackAddress && !it.isLinkLocalAddress }
                .sortedBy { it.hostAddress }
        }

        /** Whether a connection came in at an address other phones are told. */
        fun serves(address: InetAddress): Boolean = address.isLoopbackAddress || address in current()

        @Suppress("DEPRECATION") // The callback that replaces it answers later.
        private fun mobileInterfaces(): Set<String> =
            connectivity.allNetworks
                .filter {
                    val capabilities = connectivity.getNetworkCapabilities(it) ?: return@filter false
                    capabilities.hasTransport(NetworkCapabilities.TRANSPORT_CELLULAR) &&
                        !capabilities.hasTransport(NetworkCapabilities.TRANSPORT_VPN)
                }.mapNotNull { connectivity.getLinkProperties(it)?.interfaceName }
                .toSet()

        /**
         * Tells the local network that this phone listens on [port], so that a paired phone finds it at another
         * address (docs/ARCHITECTURE.md, "Keşif"). Without the PCs' `pc` entry, so that no PC lists it.
         *
         * @return Ends it.
         */
        fun announce(
            name: String,
            id: String,
            port: Int,
        ): () -> Unit {
            val service =
                NsdServiceInfo().apply {
                    serviceName = name.take(MOST_NAME)
                    serviceType = SERVICE_TYPE
                    setPort(port)
                    setAttribute("id", id)
                    setAttribute("v", "1")
                }
            val listener =
                object : NsdManager.RegistrationListener {
                    override fun onServiceRegistered(serviceInfo: NsdServiceInfo) = Unit

                    override fun onServiceUnregistered(serviceInfo: NsdServiceInfo) = Unit

                    override fun onRegistrationFailed(
                        serviceInfo: NsdServiceInfo,
                        errorCode: Int,
                    ) {
                        Log.w(TAG, "Not announced: $errorCode")
                    }

                    override fun onUnregistrationFailed(
                        serviceInfo: NsdServiceInfo,
                        errorCode: Int,
                    ) = Unit
                }
            try {
                nsd.registerService(service, NsdManager.PROTOCOL_DNS_SD, listener)
            } catch (e: RuntimeException) {
                // Its known addresses still work.
                Log.w(TAG, "Not announced: ${e.message}")
                return {}
            }
            return { runCatching { nsd.unregisterService(listener) } }
        }

        private companion object {
            const val TAG = "FenpoHost"
            const val SERVICE_TYPE = "_fenpo._tcp"
            const val MOST_NAME = 40
        }
    }

/** [this] as the endpoints of [port]. */
internal fun List<InetAddress>.endpoints(port: Int): List<Endpoint> = map { Endpoint(it.hostAddress.orEmpty(), port) }
