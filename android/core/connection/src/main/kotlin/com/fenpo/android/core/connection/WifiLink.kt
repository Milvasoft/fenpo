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
import android.os.SystemClock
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
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import kotlinx.coroutines.yield
import okio.ByteString.Companion.decodeHex
import java.io.IOException
import java.net.DatagramSocket
import java.net.NetworkInterface
import java.net.SocketException
import java.net.SocketTimeoutException
import java.util.UUID
import javax.net.SocketFactory
import kotlin.time.Duration
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TimeSource

/**
 * The ④ control channel over Wi-Fi: one long-lived TLS 1.3 connection to the paired PC, both
 * certificates pinned (docs/ARCHITECTURE.md). Runs while the phone has a [Route] to the PC, next to
 * the BLE link; either path alone keeps the phone connected.
 *
 * With a PC that knows how, the session goes on when the connection breaks or a better one is there
 * ([WifiSession]): the next one is then opened on every network at once.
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

    /** Lives as long as [run]; a session outlives its connections in it. */
    private lateinit var scope: CoroutineScope

    /** The connection being used or tried. */
    @Volatile private var current: EnvelopeConnection? = null

    private var session: WifiSession<Opened>? = null

    /** A connection on a network that is about to become the current one. */
    private var ready: Opened? = null

    /** Runs while the PC is greeted on another connection; meanwhile it closes the one before. */
    private var moving: Job? = null

    /** A new network does not take over from a connection, nor from the search for the next one. */
    private val linked get() = current != null || session?.waits == true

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
            scope = this
            launch { watch(LOCAL, Route::Local) }
            launch { vpnAllowed.distinctUntilChanged().collectLatest { if (it) watch(VPN, Route::Vpn) } }
            launch { watchOwnNetworks() }
            try {
                networks.current.collectLatest { route ->
                    if (route != null) {
                        keepLinked(route)
                    } else if (session?.waits != true) {
                        status.update { it.copy(wifi = it.wifi.ended()) }
                    }
                }
            } finally {
                ready?.abort()
                session?.end()
            }
        }

    private suspend fun keepLinked(route: Route) {
        while (true) {
            val outcome = connectOnce(route)
            if (session?.waits == true) {
                // The PC waits for the phone now, so nothing here does.
                delay(AGAIN)
                continue
            }
            when (outcome) {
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

                Outcome.AGAIN -> {
                    yield()
                }
            }
        }
    }

    private suspend fun connectOnce(route: Route): Outcome {
        val opened =
            readyOn(route)
                ?: session?.takeIf { it.waits }?.let { openAnywhere(it) ?: return Outcome.AGAIN }
                ?: open(route)
                ?: run {
                    status.update { it.copy(wifi = it.wifi.ended()) }
                    return Outcome.UNREACHABLE
                }
        if (opened.route != route) {
            // Goes on in the loop of that network; this one ends, unless that network is gone again.
            ready = opened
            networks.prefer(opened.route)
            yield()
            return Outcome.AGAIN
        }
        return talk(opened, session?.takeUnless { it.over } ?: newSession())
    }

    /** What was opened for [route] on another network's behalf. */
    private fun readyOn(route: Route): Opened? {
        val opened = ready ?: return null
        ready = null
        if (opened.route == route) return opened
        opened.abort()
        session?.broke(opened)
        return null
    }

    private fun newSession(): WifiSession<Opened> =
        WifiSession<Opened>(
            scope,
            SessionLedger(UUID.randomUUID().toString(), now = { SystemClock.elapsedRealtime().milliseconds }),
            make = { going ->
                PcSession(
                    LinkPath.WIFI,
                    status,
                    transport = going::send,
                    onAddresses = { addresses -> pairedPcRepository.saveAddresses(pc.pairing, addresses) },
                    onOther = onOther,
                    onHelloAgain = onHelloAgain,
                    // File transfer data connections go to the same PC address (transfer.proto).
                    openData = { port ->
                        val now = going.nextConnection() ?: throw IOException("The PC is gone")
                        val target = if (port == 0) now.endpoint else Endpoint(now.endpoint.host, port)
                        connector
                            .connectData(target, pc.certificateSha256.decodeHex(), now.route.sockets())
                            .apply { bindDatagrams = { now.route.bind(it) } }
                    },
                    line = going.line,
                    onLeave = going::leave,
                )
            },
            announce = { announced ->
                onSession(announced)
                if (announced == null) {
                    onMetered(false)
                    status.update { it.copy(wifi = it.wifi.ended()) }
                }
            },
        ).also { session = it }

    /** Uses [opened] until it ends; the session may go on after it. */
    private suspend fun talk(
        opened: Opened,
        going: WifiSession<Opened>,
    ): Outcome {
        val connection = opened.connection
        current = connection
        try {
            return closedAtTheEnd(opened, going) {
                val refused = if (opened.greeted) null else greet(opened, going)
                refused ?: live(opened, going)
            }
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            Log.i(TAG, "Wi-Fi link ended: ${e.message}")
            return Outcome.ENDED
        } finally {
            if (current === connection) current = null
            going.broke(opened)
        }
    }

    /**
     * Says `Hello` on [opened] and waits for the PC's. The session is on this connection then.
     *
     * @return `null`, or why there is no session on it.
     */
    private suspend fun greet(
        opened: Opened,
        going: WifiSession<Opened>,
    ): Outcome? {
        going.greet(opened, localHello())
        val limit = if (going.waits) minOf(HELLO_LIMIT, going.timeLeft) else HELLO_LIMIT
        val asked = TimeSource.Monotonic.markNow()
        val early = mutableListOf<Envelope>()
        while (true) {
            val envelope =
                try {
                    opened.connection.receive((limit - asked.elapsedNow()).coerceAtLeast(1.milliseconds))
                } catch (e: SocketTimeoutException) {
                    Log.w(TAG, "The PC did not answer over Wi-Fi: ${e.message}")
                    return Outcome.SILENT
                }
            when {
                envelope == null -> {
                    Log.i(TAG, "The PC closed the Wi-Fi link")
                    return Outcome.ENDED
                }

                envelope.isNotPaired() -> {
                    going.end()
                    return Outcome.NOT_PAIRED
                }

                envelope.body is Envelope.Body.Hello -> {
                    going.goOn(opened, envelope)
                    opened.greeted = true
                    early.forEach { if (going.take(opened, it)) going.session.onEnvelope(it) }
                    return null
                }

                early.size < MAX_EARLY -> {
                    early += envelope
                }
            }
        }
    }

    private suspend fun live(
        opened: Opened,
        going: WifiSession<Opened>,
    ): Outcome =
        coroutineScope {
            followMetering(opened.route)
            status.update { it.copy(wifi = LinkState.CONNECTED, wifiKind = opened.kind) }
            pace.reset()
            launch { lookForBetter(opened.route, going) }
            launch {
                going.session.heartbeat.run()
                Log.w(TAG, "PC stopped answering Ping over Wi-Fi, reconnecting")
                opened.endFor(going)
            }
            val outcome =
                try {
                    read(opened, going)
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    Log.i(TAG, "Wi-Fi link ended: ${e.message}")
                    Outcome.ENDED
                }
            // The PC closes this connection before it answers on the other one.
            moving?.join()
            coroutineContext.cancelChildren()
            outcome
        }

    private suspend fun read(
        opened: Opened,
        going: WifiSession<Opened>,
    ): Outcome {
        while (true) {
            val envelope = opened.connection.receive(READ_TIMEOUT)
            if (envelope == null) {
                Log.i(TAG, "The PC closed the Wi-Fi link")
                return Outcome.ENDED
            }
            if (!going.take(opened, envelope)) continue
            if (envelope.isNotPaired()) {
                going.end()
                return Outcome.NOT_PAIRED
            }
            if (envelope.body is Envelope.Body.SessionEnd) {
                Log.i(TAG, "The PC leaves")
                going.leaves()
                return Outcome.ENDED
            }
            going.session.onEnvelope(envelope)
        }
    }

    private fun Envelope.isNotPaired() = (body as? Envelope.Body.Error)?.value?.code == ErrorCode.ERROR_CODE_NOT_PAIRED

    /** A blocking socket read does not see cancellation; closing the socket ends it. */
    private suspend fun <T> closedAtTheEnd(
        opened: Opened,
        going: WifiSession<Opened>,
        block: suspend () -> T,
    ): T =
        coroutineScope {
            val closer = launch { awaitCancellation() }
            closer.invokeOnCompletion { opened.endFor(going) }
            block().also { closer.cancel() }
        }

    /** The PC knows what a session lacks that goes on, so nothing has to get through any more. */
    private fun Opened.endFor(going: WifiSession<Opened>) = if (going.goesOn) abort() else connection.close()

    /**
     * The next connection for a session whose connection broke: every way there is at once, again and again
     * for as long as the PC waits. The first one that answers is taken.
     */
    @OptIn(ExperimentalCoroutinesApi::class)
    private suspend fun openAnywhere(going: WifiSession<Opened>): Opened? {
        val found = CompletableDeferred<Opened>()
        var taken: Opened? = null
        try {
            taken =
                withTimeoutOrNull(going.timeLeft) {
                    coroutineScope {
                        launch {
                            val tries = HashMap<Route, Job>()
                            networks.available.collect { routes ->
                                (tries.keys - routes).forEach { tries.remove(it)?.cancel() }
                                (routes - tries.keys).forEach { tries[it] = launch { keepTrying(it, found) } }
                            }
                        }
                        found.await().also { coroutineContext.cancelChildren() }
                    }
                }
            taken?.let { remember(it.endpoint, storedAddresses()) }
            return taken
        } finally {
            if (taken == null) runCatching { found.getCompleted() }.getOrNull()?.abort()
        }
    }

    private suspend fun keepTrying(
        route: Route,
        found: CompletableDeferred<Opened>,
    ): Unit =
        coroutineScope {
            val tried = mutableSetOf<Endpoint>()

            fun tryAll(endpoints: List<Endpoint>) =
                reachable(route, endpoints).filter { tried.add(it.first) }.forEach { way ->
                    launch {
                        while (true) {
                            val opened = tryOne(way, route)
                            if (opened != null && !found.complete(opened)) opened.abort()
                            delay(AGAIN)
                        }
                    }
                }
            // The PC may have another address on this network. DNS-SD does not cross a VPN.
            if (route !is Route.Vpn) launch { tryAll(discovery.find(pc.id, DISCOVERY_TIMEOUT)) }
            val stored = storedAddresses().mapNotNull(Endpoint::parse)
            while (true) {
                // The phone may get its own address only a moment after the network is there.
                tryAll(stored)
                delay(LOOK_AT_ADDRESSES)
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
    ): Opened? = endpoints.firstNotNullOfOrNull { tryOne(it, route) }

    private suspend fun tryOne(
        way: Pair<Endpoint, LinkKind>,
        route: Route,
    ): Opened? {
        val (endpoint, kind) = way
        return try {
            val connection = connector.connect(endpoint, pc.certificateSha256.decodeHex(), route.sockets())
            Log.i(TAG, "$kind link open (${connection.protocol})")
            Opened(endpoint, connection, kind, route)
        } catch (e: CancellationException) {
            throw e
        } catch (e: Exception) {
            // A different certificate means another device has this address now, not this PC.
            Log.d(TAG, "$endpoint: ${if (e.isPinMismatch()) "certificate does not match" else e.message}")
            null
        }
    }

    /**
     * While the PC is reached over a VPN or the phone's own network: looks whether a Wi-Fi leads to it
     * as well, and moves there once it does. Just being on some Wi-Fi is no reason to give up a link. A
     * session that goes on moves to a newer Wi-Fi too, as the phone is about to leave the older one.
     */
    private suspend fun lookForBetter(
        route: Route,
        going: WifiSession<Opened>,
    ) {
        fun better(): List<Route> =
            networks.betterThan(route) +
                if (going.goesOn) networks.newerThan(route).filter { it !is Route.Vpn } else emptyList()
        while (true) {
            networks.available.first { better().isNotEmpty() }
            for (other in better()) {
                val there =
                    tryEach(reachable(other, storedAddresses().mapNotNull(Endpoint::parse)), other) ?: continue
                Log.i(TAG, "The PC is on another network too, moving there")
                if (going.goesOn) {
                    move(there, going)
                } else {
                    there.connection.close()
                    networks.prefer(other)
                }
                return
            }
            val seen = networks.available.value
            withTimeoutOrNull(LOOK_AGAIN) { networks.available.first { it != seen } }
        }
    }

    /** Greets the PC on [there] while the connection before still works, so that the session has no gap. */
    private suspend fun move(
        there: Opened,
        going: WifiSession<Opened>,
    ) {
        val done = Job()
        moving = done
        try {
            openWhenGreeted(there) { greet(there, going) }
        } catch (e: IOException) {
            Log.i(TAG, "Not moved: ${e.message}")
        } finally {
            if (there.greeted) {
                ready = there
                networks.prefer(there.route)
            } else {
                // The PC may have left the connection before by now, so the session looks for a new one.
                going.broke(there)
            }
            moving = null
            done.complete()
        }
    }

    /** Like [closedAtTheEnd], but [opened] stays open for its use when [block] got through. */
    private suspend fun openWhenGreeted(
        opened: Opened,
        block: suspend () -> Outcome?,
    ) = coroutineScope {
        var through = false
        val closer = launch { awaitCancellation() }
        closer.invokeOnCompletion { if (!through) opened.abort() }
        through = block() == null
        closer.cancel()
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
                    networks.onAvailable(route(network), linked = linked)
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
                    networks.onAvailable(Route.Own, linked = linked)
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

    private fun Route.bind(socket: DatagramSocket) =
        when (this) {
            is Route.Local -> network.bindSocket(socket)
            is Route.Vpn -> network.bindSocket(socket)
            Route.Own -> Unit
        }

    /** @property greeted The PC answered on it, and a session runs on it. */
    private class Opened(
        val endpoint: Endpoint,
        val connection: EnvelopeConnection,
        val kind: LinkKind,
        val route: Route,
    ) : WifiConnection {
        var greeted = false

        override suspend fun send(envelope: Envelope) = connection.send(envelope)

        override fun abort() = connection.abort()
    }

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

    private enum class Outcome {
        ENDED,
        UNREACHABLE,
        SILENT,
        NOT_PAIRED,

        /** Nothing was wrong with this network: look again what to do. */
        AGAIN,
    }

    private companion object {
        const val TAG = "FenpoWifi"
        val DISCOVERY_TIMEOUT = 8.seconds

        // Pings every 30 s keep traffic flowing; this only catches a socket that went silent.
        val READ_TIMEOUT: Duration = 2.minutes

        val HELLO_LIMIT = 15.seconds

        /** Messages before the PC's `Hello` that wait for it. */
        const val MAX_EARLY = 64

        /** Between two attempts at the same address while the PC waits for the phone. */
        val AGAIN = 500.milliseconds
        val LOOK_AT_ADDRESSES = 1.seconds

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
