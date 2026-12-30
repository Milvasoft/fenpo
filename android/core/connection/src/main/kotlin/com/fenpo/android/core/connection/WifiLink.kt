package com.fenpo.android.core.connection

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.net.ConnectivityManager
import android.net.LinkProperties
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.Handler
import android.os.Looper
import android.util.Log
import androidx.core.content.ContextCompat
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.transport.Endpoint
import com.fenpo.android.core.transport.tls.EnvelopeConnection
import com.fenpo.android.core.transport.tls.TlsConnector
import com.fenpo.android.core.transport.tls.isPinMismatch
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.ErrorCode
import com.fenpo.protocol.v1.Hello
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.yield
import okio.ByteString.Companion.decodeHex
import java.net.NetworkInterface
import java.net.SocketException
import javax.net.SocketFactory
import kotlin.time.Duration
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/**
 * The ④ control channel over Wi-Fi: one long-lived TLS 1.3 connection to the paired PC, both
 * certificates pinned (docs/ARCHITECTURE.md). Runs while the phone has a [Route] to the PC, next to
 * the BLE link; either path alone keeps the phone connected.
 *
 * Addresses come from pairing, from the PC's `DeviceState` and, when none answers, from DNS-SD.
 *
 * @param localHello What the phone says about itself now.
 * @param vpnAllowed Whether the user lets Fenpo use their VPN.
 * @param onMetered Called when the traffic to the PC starts or stops costing mobile data.
 */
internal class WifiLink(
    private val context: Context,
    private val pc: PairedPc,
    private val connector: TlsConnector,
    private val localHello: () -> Hello,
    private val status: ConnectionStatus,
    private val pace: RetryPace,
    private val pairedPcRepository: PairedPcRepository,
    private val vpnAllowed: Flow<Boolean>,
    private val onMetered: (Boolean) -> Unit,
    private val onOther: (Envelope, LinkPath) -> Unit,
    private val onHelloAgain: () -> Unit,
    private val onSession: (PcSession?) -> Unit,
) {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private val discovery = PcDiscovery(context)
    private val networks = NetworkChoice<Route>(Route::rank)

    @Volatile private var current: EnvelopeConnection? = null

    /**
     * The PC says it has no Wi-Fi channel to this phone (`WifiWanted`): a connection the phone
     * still holds is dead on the PC's side, so drop it and connect again at once.
     */
    fun reconnectNow() {
        current?.let {
            Log.i(TAG, "The PC lost the Wi-Fi link; reconnecting")
            it.close()
        }
        pace.hurry()
    }

    /** Runs until cancelled. */
    suspend fun run(): Unit =
        coroutineScope {
            launch { watch(LOCAL, Route::Local) }
            launch { vpnAllowed.distinctUntilChanged().collectLatest { if (it) watch(VPN, Route::Vpn) } }
            launch { watchOwnNetworks() }
            networks.current.collectLatest { route ->
                if (route == null) {
                    status.update { it.copy(wifi = it.wifi.ended()) }
                } else {
                    keepLinked(route)
                }
            }
        }

    private suspend fun keepLinked(route: Route) {
        while (true) {
            when (connectOnce(route)) {
                Outcome.ENDED -> {
                    pace.pause()
                }

                Outcome.UNREACHABLE -> {
                    // Wait only when every way was tried.
                    if (networks.isLast(route)) pace.pause()
                    networks.tryNext(route)
                    // Lets a changed network end this loop before the next attempt.
                    yield()
                }

                Outcome.SILENT -> {
                    status.update { it.copy(wifi = LinkState.NO_ANSWER) }
                    pace.pause(RetryPace.AFTER_SILENCE)
                }

                Outcome.NOT_PAIRED -> {
                    // The PC forgot this phone; only pairing again helps, and that starts a new link.
                    Log.w(TAG, "The PC does not know this phone any more")
                    status.update { it.copy(wifi = LinkState.NOT_PAIRED) }
                    pace.pause(RetryPace.RARELY)
                }
            }
        }
    }

    private suspend fun connectOnce(route: Route): Outcome {
        val opened =
            open(route) ?: run {
                status.update { it.copy(wifi = it.wifi.ended()) }
                return Outcome.UNREACHABLE
            }
        val (endpoint, connection, kind) = opened
        val sockets = route.sockets()
        current = connection
        val pin = pc.certificateSha256.decodeHex()
        val session =
            PcSession(
                LinkPath.WIFI,
                status,
                transport = { body, replyTo -> connection.send(body, replyTo) },
                onAddresses = { addresses ->
                    pairedPcRepository.saveAddresses(pc.pairing, addresses)
                },
                onOther = onOther,
                onHelloAgain = onHelloAgain,
                // File transfer data connections go to the same PC address (transfer.proto).
                openData = { port ->
                    val target = if (port == 0) endpoint else Endpoint(endpoint.host, port)
                    connector.connectData(target, pin, sockets)
                },
            )
        var silent = false
        try {
            session.sayHello(localHello())
            return coroutineScope {
                // A blocking socket read does not see cancellation; closing the socket ends it.
                val closer = launch { awaitCancellation() }
                closer.invokeOnCompletion { connection.close() }
                launch {
                    if (session.helloWithin() == null) {
                        Log.w(TAG, "The PC did not answer over Wi-Fi")
                        silent = true
                    } else {
                        followMetering(route)
                        status.update { it.copy(wifi = LinkState.CONNECTED, wifiKind = kind) }
                        pace.reset()
                        onSession(session)
                        this@coroutineScope.launch { lookForBetter(route) }
                        session.heartbeat.run()
                        Log.w(TAG, "PC stopped answering Ping over Wi-Fi, reconnecting")
                    }
                    connection.close()
                }
                val outcome = read(connection, session)
                coroutineContext.cancelChildren()
                if (silent) Outcome.SILENT else outcome
            }
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Log.i(TAG, "Wi-Fi link ended: ${e.message}")
            return if (silent) Outcome.SILENT else Outcome.ENDED
        } finally {
            current = null
            onSession(null)
            onMetered(false)
            connection.close()
            status.update { it.copy(wifi = it.wifi.ended()) }
        }
    }

    private suspend fun read(
        connection: EnvelopeConnection,
        session: PcSession,
    ): Outcome {
        while (true) {
            val envelope = connection.receive(READ_TIMEOUT)
            if (envelope == null) {
                Log.i(TAG, "The PC closed the Wi-Fi link")
                return Outcome.ENDED
            }
            val error = (envelope.body as? Envelope.Body.Error)?.value
            if (error?.code == ErrorCode.ERROR_CODE_NOT_PAIRED) return Outcome.NOT_PAIRED
            session.onEnvelope(envelope)
        }
    }

    /** Tries the stored addresses, then whatever DNS-SD finds; remembers the one that answered first. */
    private suspend fun open(route: Route): Opened? {
        val stored = storedAddresses()
        val known = reachable(route, stored.mapNotNull(Endpoint::parse))
        // DNS-SD does not cross a VPN; it would only find what the other networks find.
        if (known.isEmpty() && route is Route.Vpn) return null
        status.update { it.copy(wifi = it.wifi.trying()) }
        tryEach(known, route)?.let { opened ->
            remember(opened.endpoint, stored)
            return opened
        }
        if (route is Route.Vpn) return null
        val found = discovery.find(pc.id, DISCOVERY_TIMEOUT).filter { new -> known.none { it.first == new } }
        val discovered = reachable(route, found)
        tryEach(discovered, route)?.let { opened ->
            remember(opened.endpoint, discovered.map { it.first.toString() } + stored)
            return opened
        }
        return null
    }

    private suspend fun storedAddresses(): List<String> =
        pairedPcRepository.pairedPc
            .first()
            ?.takeIf { it.pairing == pc.pairing }
            ?.addresses
            .orEmpty()

    /** The ones of [endpoints] worth trying on [route], best first, with what the user calls the way there. */
    private fun reachable(
        route: Route,
        endpoints: List<Endpoint>,
    ): List<Pair<Endpoint, LinkKind>> =
        when (route) {
            // The PC lists every adapter; the one on the phone's own subnet answers, others time out.
            is Route.Local -> {
                AddressOrder.forNetwork(endpoints, addressesOn(route.network)).map { it to LinkKind.WIFI }
            }

            is Route.Vpn -> {
                val routes =
                    connectivity
                        .getLinkProperties(route.network)
                        ?.routes
                        .orEmpty()
                        .mapNotNull {
                            IpPrefix.of(
                                it.destination.address.hostAddress
                                    .orEmpty(),
                                it.destination.prefixLength,
                            )
                        }
                VpnAddresses.reachable(endpoints, routes, addressesOn(route.network)).map { it to LinkKind.VPN }
            }

            Route.Own -> {
                OwnNetworks.reachable(endpoints, ownNetworks())
            }
        }

    private fun addressesOn(network: Network): List<String> =
        connectivity
            .getLinkProperties(network)
            ?.linkAddresses
            .orEmpty()
            .mapNotNull { it.address.hostAddress }

    private suspend fun tryEach(
        endpoints: List<Pair<Endpoint, LinkKind>>,
        route: Route,
    ): Opened? {
        val pin = pc.certificateSha256.decodeHex()
        for ((endpoint, kind) in endpoints) {
            try {
                val connection = connector.connect(endpoint, pin, route.sockets())
                Log.i(TAG, "$kind link open (${connection.protocol})")
                return Opened(endpoint, connection, kind)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                // A different certificate means another device has this address now, not this PC.
                Log.d(TAG, "$endpoint: ${if (e.isPinMismatch()) "certificate does not match" else e.message}")
            }
        }
        return null
    }

    /**
     * While the PC is reached over a VPN or the phone's own network: looks whether a Wi-Fi leads to it
     * as well, and moves there once it does. Just being on some Wi-Fi is no reason to give up a link.
     */
    private suspend fun lookForBetter(route: Route) {
        while (networks
                .betterThan(
                    route,
                ).isEmpty()
        ) {
            networks.available.first { networks.betterThan(route).isNotEmpty() }
        }
        while (true) {
            for (better in networks.betterThan(route)) {
                val there =
                    tryEach(reachable(better, storedAddresses().mapNotNull(Endpoint::parse)), better) ?: continue
                there.connection.close()
                Log.i(TAG, "The PC is on the Wi-Fi too, moving there")
                networks.prefer(better)
                return
            }
            val seen = networks.available.value
            withTimeoutOrNull(LOOK_AGAIN) { networks.available.first { it != seen } }
        }
    }

    private suspend fun remember(
        working: Endpoint,
        candidates: List<String>,
    ) {
        val ordered = AddressOrder.withFirst(working.toString(), candidates)
        if (ordered != storedAddresses()) {
            pairedPcRepository.saveAddresses(pc.pairing, ordered)
        }
    }

    /** Follows the networks [request] asks for, also those without internet access, until cancelled. */
    private suspend fun watch(
        request: NetworkRequest,
        route: (Network) -> Route,
    ) {
        val seen = mutableSetOf<Network>()
        val callback =
            object : ConnectivityManager.NetworkCallback() {
                override fun onAvailable(network: Network) {
                    seen += network
                    pace.reset()
                    networks.onAvailable(route(network), linked = current != null)
                }

                override fun onLost(network: Network) {
                    seen -= network
                    networks.onLost(route(network))
                }

                override fun onCapabilitiesChanged(
                    network: Network,
                    networkCapabilities: NetworkCapabilities,
                ) {
                    if (current != null && networks.current.value == route(network)) followMetering(route(network))
                }

                override fun onLinkPropertiesChanged(
                    network: Network,
                    linkProperties: LinkProperties,
                ) {
                    // A VPN often learns its routes only after it is up.
                    if (current == null) pace.hurry()
                }
            }
        connectivity.registerNetworkCallback(request, callback, Handler(Looper.getMainLooper()))
        try {
            awaitCancellation()
        } finally {
            connectivity.unregisterNetworkCallback(callback)
            seen.forEach { networks.onLost(route(it)) }
        }
    }

    /**
     * Notices when the phone shares its internet. No public message says so: the system's own one is
     * only a hint here, and without a link the phone's interfaces are looked at now and then.
     */
    private suspend fun watchOwnNetworks() {
        val hints = Channel<Unit>(Channel.CONFLATED)
        val receiver =
            object : BroadcastReceiver() {
                override fun onReceive(
                    context: Context,
                    intent: Intent,
                ) {
                    hints.trySend(Unit)
                }
            }
        // Comes from the network module, which is not the system's own uid.
        val filter = IntentFilter(TETHER_STATE_CHANGED)
        ContextCompat.registerReceiver(context, receiver, filter, ContextCompat.RECEIVER_EXPORTED)
        try {
            while (true) {
                val there = withContext(Dispatchers.IO) { ownNetworks().isNotEmpty() }
                val known = Route.Own in networks.available.value
                if (there && !known) {
                    pace.reset()
                    networks.onAvailable(Route.Own, linked = current != null)
                } else if (!there && known) {
                    networks.onLost(Route.Own)
                }
                val wait = if (pace.quiet || (current != null && !there)) LOOK_RARELY else LOOK_OFTEN
                withTimeoutOrNull(wait) { hints.receive() }
            }
        } finally {
            context.unregisterReceiver(receiver)
            networks.onLost(Route.Own)
        }
    }

    private fun ownNetworks(): List<PhoneInterface> {
        @Suppress("DEPRECATION") // All of them now, not one after the other.
        val reported =
            connectivity.allNetworks.mapNotNull { connectivity.getLinkProperties(it)?.interfaceName }.toSet()
        return OwnNetworks.of(phoneInterfaces(), reported)
    }

    private fun phoneInterfaces(): List<PhoneInterface> =
        try {
            NetworkInterface.getNetworkInterfaces()?.toList().orEmpty().map { own ->
                PhoneInterface(
                    name = own.name,
                    networks =
                        own.interfaceAddresses.mapNotNull { address ->
                            address.address?.hostAddress?.let { it to address.networkPrefixLength.toInt() }
                        },
                    up = own.isUp,
                    loopback = own.isLoopback,
                )
            }
        } catch (e: SocketException) {
            // One of them went away while it was read.
            Log.d(TAG, "Interfaces not read: ${e.message}")
            emptyList()
        }

    /** A VPN takes over what its own network costs; the way to a PC in the same house costs nothing. */
    private fun followMetering(route: Route) {
        val capabilities = (route as? Route.Vpn)?.let { connectivity.getNetworkCapabilities(it.network) }
        onMetered(
            route is Route.Vpn &&
                capabilities?.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_METERED) != true,
        )
    }

    /** Makes sockets for [this] way; the phone's own networks are none that a socket could be bound to. */
    private fun Route.sockets(): SocketFactory =
        when (this) {
            is Route.Local -> network.socketFactory
            is Route.Vpn -> network.socketFactory
            Route.Own -> SocketFactory.getDefault()
        }

    private data class Opened(
        val endpoint: Endpoint,
        val connection: EnvelopeConnection,
        val kind: LinkKind,
    )

    /** A way to the PC. */
    private sealed interface Route {
        /** 0 for the ways to prefer. */
        val rank: Int

        /** Wi-Fi or Ethernet. */
        data class Local(
            val network: Network,
        ) : Route {
            override val rank get() = 0
        }

        /** The user's own VPN, from anywhere. */
        data class Vpn(
            val network: Network,
        ) : Route {
            override val rank get() = 1
        }

        /** The phone's hotspot or USB cable, see [OwnNetworks]. */
        data object Own : Route {
            override val rank get() = 1
        }
    }

    private enum class Outcome { ENDED, UNREACHABLE, SILENT, NOT_PAIRED }

    private companion object {
        const val TAG = "FenpoWifi"
        val DISCOVERY_TIMEOUT = 8.seconds

        // Pings every 30 s keep traffic flowing; this only catches a socket that went silent.
        val READ_TIMEOUT: Duration = 2.minutes

        /** While on a VPN: how often to look for the PC on the Wi-Fi the phone is on too. */
        val LOOK_AGAIN = 2.minutes
        val LOOK_OFTEN = 10.seconds
        val LOOK_RARELY = 2.minutes
        const val TETHER_STATE_CHANGED = "android.net.conn.TETHER_STATE_CHANGED"

        val LOCAL: NetworkRequest =
            NetworkRequest
                .Builder()
                .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                .addTransportType(NetworkCapabilities.TRANSPORT_ETHERNET)
                .removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                .build()

        val VPN: NetworkRequest =
            NetworkRequest
                .Builder()
                .addTransportType(NetworkCapabilities.TRANSPORT_VPN)
                .removeCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
                .removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                .build()
    }
}

/** Order of the PC's stored addresses. */
internal object AddressOrder {
    /** [working] first, then the other [candidates] without duplicates, at most [MAX] in all. */
    fun withFirst(
        working: String,
        candidates: List<String>,
    ): List<String> = (listOf(working) + candidates).distinct().take(MAX)

    /**
     * [endpoints] in the order worth trying from a network where the phone has [phoneAddresses]:
     * the phone's own /24 first, other private IPv4, then IPv6, a VPN's (100.64.0.0/10) and link-local
     * (169.254, fe80) last.
     */
    fun forNetwork(
        endpoints: List<Endpoint>,
        phoneAddresses: List<String>,
    ): List<Endpoint> {
        val subnets = phoneAddresses.filter { '.' in it && ':' !in it }.map { it.substringBeforeLast('.') }.toSet()
        return endpoints.sortedBy { endpoint ->
            val host = endpoint.host
            when {
                host.startsWith("169.254.") || host.lowercase().startsWith("fe80") -> LINK_LOCAL
                ':' in host -> IPV6
                host.substringBeforeLast('.') in subnets -> SAME_SUBNET
                host in SHARED -> VPN
                else -> OTHER_IPV4
            }
        }
    }

    private const val MAX = 8
    private const val SAME_SUBNET = 0
    private const val OTHER_IPV4 = 1
    private const val IPV6 = 2
    private const val VPN = 3
    private const val LINK_LOCAL = 4
    private val SHARED = checkNotNull(IpPrefix.of("100.64.0.0", 10))
}
