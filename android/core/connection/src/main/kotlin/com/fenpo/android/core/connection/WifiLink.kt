package com.fenpo.android.core.connection

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import android.net.NetworkRequest
import android.os.Handler
import android.os.Looper
import android.util.Log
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
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.yield
import okio.ByteString.Companion.decodeHex
import kotlin.time.Duration
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/**
 * The ④ control channel over Wi-Fi: one long-lived TLS 1.3 connection to the paired PC, both
 * certificates pinned (docs/ARCHITECTURE.md). Runs while a Wi-Fi or Ethernet network is up, next to
 * the BLE link; either path alone keeps the phone connected.
 *
 * Addresses come from pairing, from the PC's `DeviceState` and, when none answers, from DNS-SD.
 */
internal class WifiLink(
    context: Context,
    private val pc: PairedPc,
    private val connector: TlsConnector,
    private val localHello: Hello,
    private val status: ConnectionStatus,
    private val pace: RetryPace,
    private val pairedPcRepository: PairedPcRepository,
    private val onOther: (Envelope, LinkPath) -> Unit,
    private val onSession: (PcSession?) -> Unit,
) {
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private val discovery = PcDiscovery(context)
    private val networks = NetworkChoice<Network>()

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
            launch { watchNetworks() }
            networks.current.collectLatest { network ->
                if (network == null) {
                    status.update { it.copy(wifi = it.wifi.ended()) }
                } else {
                    keepLinked(network)
                }
            }
        }

    private suspend fun keepLinked(network: Network) {
        while (true) {
            when (connectOnce(network)) {
                Outcome.ENDED -> {
                    pace.pause()
                }

                Outcome.UNREACHABLE -> {
                    pace.pause()
                    networks.tryNext(network)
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

    private suspend fun connectOnce(network: Network): Outcome {
        status.update { it.copy(wifi = it.wifi.trying()) }
        val (endpoint, connection) =
            open(network) ?: run {
                status.update { it.copy(wifi = it.wifi.ended()) }
                return Outcome.UNREACHABLE
            }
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
                // File transfer data connections go to the same PC address (transfer.proto).
                openData = { port ->
                    val target = if (port == 0) endpoint else Endpoint(endpoint.host, port)
                    connector.connectData(target, pin, network.socketFactory)
                },
            )
        var silent = false
        try {
            connection.send(Envelope.Body.Hello(localHello))
            return coroutineScope {
                // A blocking socket read does not see cancellation; closing the socket ends it.
                val closer = launch { awaitCancellation() }
                closer.invokeOnCompletion { connection.close() }
                launch {
                    if (session.helloWithin() == null) {
                        Log.w(TAG, "The PC did not answer over Wi-Fi")
                        silent = true
                    } else {
                        status.update { it.copy(wifi = LinkState.CONNECTED) }
                        pace.reset()
                        onSession(session)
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
    private suspend fun open(network: Network): Pair<Endpoint, EnvelopeConnection>? {
        val stored =
            pairedPcRepository.pairedPc
                .first()
                ?.addresses
                .orEmpty()
        // The PC lists every adapter; the one on the phone's own subnet answers, virtual and link-local ones time out.
        val local =
            connectivity
                .getLinkProperties(
                    network,
                )?.linkAddresses
                .orEmpty()
                .mapNotNull { it.address.hostAddress }
        val known = AddressOrder.forNetwork(stored.mapNotNull(Endpoint::parse), local)
        tryEach(known, network)?.let { opened ->
            remember(opened.first, stored)
            return opened
        }
        val discovered = discovery.find(pc.id, DISCOVERY_TIMEOUT).filter { it !in known }
        tryEach(discovered, network)?.let { opened ->
            remember(opened.first, discovered.map { it.toString() } + stored)
            return opened
        }
        return null
    }

    private suspend fun tryEach(
        endpoints: List<Endpoint>,
        network: Network,
    ): Pair<Endpoint, EnvelopeConnection>? {
        val pin = pc.certificateSha256.decodeHex()
        for (endpoint in endpoints) {
            try {
                val connection = connector.connect(endpoint, pin, network.socketFactory)
                Log.i(TAG, "Wi-Fi link open to $endpoint (${connection.protocol})")
                return endpoint to connection
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                // A different certificate means another device has this address now, not this PC.
                Log.d(TAG, "$endpoint: ${if (e.isPinMismatch()) "certificate does not match" else e.message}")
            }
        }
        return null
    }

    private suspend fun remember(
        working: Endpoint,
        candidates: List<String>,
    ) {
        val ordered = AddressOrder.withFirst(working.toString(), candidates)
        if (ordered != pairedPcRepository.pairedPc.first()?.addresses) {
            pairedPcRepository.saveAddresses(pc.pairing, ordered)
        }
    }

    /** Follows the Wi-Fi and Ethernet networks, also those without internet access, until cancelled. */
    private suspend fun watchNetworks() {
        val callback =
            object : ConnectivityManager.NetworkCallback() {
                override fun onAvailable(network: Network) {
                    pace.reset()
                    networks.onAvailable(network, linked = current != null)
                }

                override fun onLost(network: Network) = networks.onLost(network)
            }
        val request =
            NetworkRequest
                .Builder()
                .addTransportType(NetworkCapabilities.TRANSPORT_WIFI)
                .addTransportType(NetworkCapabilities.TRANSPORT_ETHERNET)
                .removeCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
                .build()
        connectivity.registerNetworkCallback(request, callback, Handler(Looper.getMainLooper()))
        try {
            awaitCancellation()
        } finally {
            connectivity.unregisterNetworkCallback(callback)
        }
    }

    private enum class Outcome { ENDED, UNREACHABLE, SILENT, NOT_PAIRED }

    private companion object {
        const val TAG = "FenpoWifi"
        val DISCOVERY_TIMEOUT = 8.seconds

        // Pings every 30 s keep traffic flowing; this only catches a socket that went silent.
        val READ_TIMEOUT: Duration = 2.minutes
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
     * the phone's own /24 first, other private IPv4, then IPv6, link-local (169.254, fe80) last.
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
                else -> OTHER_IPV4
            }
        }
    }

    private const val MAX = 8
    private const val SAME_SUBNET = 0
    private const val OTHER_IPV4 = 1
    private const val IPV6 = 2
    private const val LINK_LOCAL = 3
}
