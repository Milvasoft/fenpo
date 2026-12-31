package com.fenpo.android.core.connection

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.SystemClock
import android.util.Log
import androidx.core.content.ContextCompat
import com.fenpo.android.core.ble.BleCounterStore
import com.fenpo.android.core.connection.clipboard.ClipboardSync
import com.fenpo.android.core.connection.media.MediaBridge
import com.fenpo.android.core.connection.notifications.NotificationMirror
import com.fenpo.android.core.connection.remote.LinkOpener
import com.fenpo.android.core.connection.remote.RingPlayer
import com.fenpo.android.core.connection.transfer.PcShareShortcut
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.device.LocalDeviceRepository
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.security.IdentityProvider
import com.fenpo.android.core.transport.ble.BleChannelCrypto
import com.fenpo.android.core.transport.session.LocalDevice
import com.fenpo.android.core.transport.tls.TlsConnector
import com.fenpo.android.core.transport.tls.TlsIdentity
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineExceptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableSharedFlow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.mapNotNull
import kotlinx.coroutines.flow.onStart
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.supervisorScope
import kotlinx.coroutines.withTimeoutOrNull
import okio.ByteString
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/**
 * The connection to the paired PC: the Fenpo BLE channel (③, [BleLink]) and the Wi-Fi TLS channel
 * (④, [WifiLink]) side by side, either one keeps the phone connected, and the features that use
 * them. The phone's [PhoneState] goes on the best open path.
 *
 * [ConnectionService] normally hosts it; without the permission that service needs it runs only
 * while the app is open ([ConnectionStarter]). It follows the stored pairing: pairing again ends the
 * links with the old key and starts new ones. All public members are for the main thread.
 */
@Singleton
class PcConnection
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val pairedPcRepository: PairedPcRepository,
        private val localDeviceRepository: LocalDeviceRepository,
        private val identityProvider: IdentityProvider,
        private val status: ConnectionStatus,
        private val messenger: PcMessenger,
        private val settingsRepository: SettingsRepository,
        private val clipboardSync: ClipboardSync,
        private val ringPlayer: RingPlayer,
        private val linkOpener: LinkOpener,
        private val transferManager: TransferManager,
        private val notificationMirror: NotificationMirror,
        private val mediaBridge: MediaBridge,
        private val features: Set<@JvmSuppressWildcards PcFeature>,
    ) {
        // A failure in one feature must not take the app or the links down.
        private val scope =
            CoroutineScope(
                SupervisorJob() + Dispatchers.Main.immediate +
                    CoroutineExceptionHandler { _, e -> Log.w(TAG, "Connection task failed: ${e.message}") },
            )
        private var job: Job? = null

        // A PC that restarts is back within seconds; a connect attempt on the local network is cheap.
        private val wifiPace = RetryPace(min = 5.seconds, max = 30.seconds)
        private val blePace = RetryPace(min = 1.seconds, max = 60.seconds)

        /** Counts [hurry]; each one starts the wait before the quiet mode again. */
        private val hurries = MutableStateFlow(0)

        /** BLE needs the "Nearby devices" permission; it can come while Wi-Fi already runs. */
        private val nearbyAllowed = MutableStateFlow(false)
        private var bleKeys: BleKeys? = null

        /** What the phone says about itself now; a session that began with something else hears it again. */
        private var localHello: Hello? = null
        private val offerChanges = MutableSharedFlow<Unit>(extraBufferCapacity = 1)

        val running: Boolean get() = job?.isActive == true

        /**
         * Starts the links, or hurries them when they already run.
         *
         * @param nearbyAllowed Whether the "Nearby devices" permission is granted.
         */
        fun start(nearbyAllowed: Boolean) {
            this.nearbyAllowed.value = nearbyAllowed
            status.update { it.copy(nearbyDevicesOff = !nearbyAllowed) }
            if (running) {
                hurry()
                return
            }
            val previous = job
            job =
                scope.launch {
                    previous?.join()
                    run()
                }
        }

        /** Ends the transfers and tells the PC, before [stop] for good: the user disconnects or removes it. */
        suspend fun leave() {
            transferManager.leave()
            messenger.leave()
        }

        /**
         * Ends everything with the PC in use, so that nothing meant for it can reach the next one: streams,
         * transfers, what waits for it and what is known of it. Then another one may be stored as in use.
         */
        suspend fun leavePc() {
            features.forEach { feature ->
                try {
                    feature.leavePc()
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    Log.w(TAG, "${feature.javaClass.simpleName} did not let go of the PC: ${e.message}")
                }
            }
            clipboardSync.leavePc()
            transferManager.leavePc()
            messenger.leave()
            val running = job
            stop()
            // What still stores something about this PC gets to the end of it.
            withTimeoutOrNull(LEAVE_TIMEOUT) { running?.join() }
        }

        fun stop() {
            job?.cancel()
            messenger.clear()
            status.update { ConnectionSnapshot() }
        }

        /** The PC appeared or the user opened Fenpo: try both paths now instead of after the wait. */
        fun hurry() {
            hurries.update { it + 1 }
            retryNow()
        }

        /** Something outside the settings changed what the phone offers, e.g. the accessibility service. */
        fun offerChanged() {
            offerChanges.tryEmit(Unit)
        }

        /** The PC's advertisement went away. Only a hint, so Wi-Fi goes on and Bluetooth just waits longer. */
        fun slowBluetooth() = blePace.slowDown()

        private fun retryNow() {
            wifiPace.hurry()
            blePace.hurry()
        }

        private suspend fun run() =
            supervisorScope {
                launch { watchScreen() }
                launch {
                    quietAfter(QUIET_AFTER, status.snapshot.map { it.connected }, hurries) { quiet ->
                        if (quiet) Log.i(TAG, "No path to the PC for a long time, waiting quietly")
                        wifiPace.quiet = quiet
                        blePace.quiet = quiet
                        status.update { it.copy(quiet = quiet) }
                    }
                }
                // Not in a job of its own: when it fails, all of this ends and the next start tries again.
                pairedPcRepository.pairedPc.forEachPairing { pc ->
                    try {
                        runLinks(pc)
                    } finally {
                        // "Not paired" is about this pairing, not about the next one.
                        status.update { it.copy(bluetooth = LinkState.OFF, wifi = LinkState.OFF) }
                    }
                }
            }

        private suspend fun runLinks(pc: PairedPc) =
            supervisorScope {
                Log.i(TAG, "Starting the links to ${pc.name}")
                PcShareShortcut.publish(context, pc.name)
                launch { reportPhoneState() }
                launch { clipboardSync.run() }
                launch { ringPlayer.run(ConnectionService.stopRingIntent(context)) }
                launch { linkOpener.run() }
                pc.name.takeIf { pc.phone }.let {
                    transferManager.phone = it
                    clipboardSync.phone = it
                }
                transferManager.cancelIntentFor = { id -> ConnectionService.cancelTransferIntent(context, id) }
                transferManager.pauseIntentFor = { id, paused ->
                    ConnectionService.pauseTransferIntent(context, id, paused)
                }
                launch { transferManager.run() }
                launch { notificationMirror.run() }
                launch { mediaBridge.run() }
                features.forEach { feature -> launch { feature.run() } }
                launch { reportMedia() }
                launch { rememberWakeAddresses(pc) }

                launch { rememberName(pc) }
                launch { keepPaths(pc) }
                Unit
            }

        /**
         * Runs the two paths. A switch in Settings can change what the phone offers, and only a new `Hello`
         * tells the PC: in the running session where the PC takes it, else with a new connection.
         */
        private suspend fun keepPaths(pc: PairedPc) =
            supervisorScope {
                var paths: Job? = null
                var identity: TlsIdentity? = null
                combine(settingsRepository.settings, hurries, offerChanges.onStart { emit(Unit) }) { _, _, _ ->
                    localDeviceRepository.localDevice()
                }.distinctUntilChanged().collect { local ->
                    val hello = local.hello().also { localHello = it }
                    val open = messenger.sessions.value.values
                    if (paths?.isActive == true && open.isNotEmpty() && open.all { it.takesHelloAgain }) {
                        open.forEach { session -> launch { sayHello(session) } }
                        return@collect
                    }
                    paths?.cancelAndJoin()
                    val tls = identity ?: identityProvider.identity(local.id).also { identity = it }
                    paths = launch { runPaths(pc, TlsConnector(tls)) { localHello ?: hello } }
                }
            }

        private suspend fun sayHello(session: PcSession) {
            val hello = localHello ?: return
            try {
                session.sayHello(hello)
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                Log.d(TAG, "Hello not sent on ${session.path}: ${e.message}")
            }
        }

        /** The two paths; [hello] is what the phone says about itself. */
        private suspend fun runPaths(
            pc: PairedPc,
            connector: TlsConnector,
            hello: () -> Hello,
        ) = supervisorScope {
            val wifi =
                WifiLink(
                    context,
                    pc,
                    connector,
                    hello,
                    status,
                    wifiPace,
                    pairedPcRepository,
                    vpnAllowed = settingsRepository.settings.map { it.connectOverVpn },
                    onMetered = messenger::setMetered,
                    onOther = messenger::deliver,
                    onHelloAgain = messenger::readCapabilities,
                ) { onSession(LinkPath.WIFI, it) }
            launch { wifi.run() }
            launch { runBluetooth(pc, hello, wifi) }
            Unit
        }

        /** The PC may have been renamed since it was paired. */
        private suspend fun rememberName(pc: PairedPc) {
            status.snapshot
                .mapNotNull { it.remote?.device_name }
                .distinctUntilChanged()
                .collect { name -> if (PcName.isUsable(name)) pairedPcRepository.saveName(pc.pairing, name) }
        }

        /** Keeps how the PC can be woken, for when it sleeps; its last word counts. */
        private suspend fun rememberWakeAddresses(pc: PairedPc) {
            status.snapshot
                .mapNotNull { it.pcStatus?.wake_targets }
                .distinctUntilChanged()
                .collect { pairedPcRepository.saveWakeAddresses(pc.pairing, WakePacket.valid(it)) }
        }

        /** Runs the BLE link once pairing stored the PC's Bluetooth address, and again when that changes. */
        private suspend fun runBluetooth(
            pc: PairedPc,
            hello: () -> Hello,
            wifi: WifiLink,
        ) {
            val stored =
                pairedPcRepository.pairedPc.map { now ->
                    now?.takeIf { it.pairing == pc.pairing }?.bleAddress.orEmpty()
                }
            combine(stored, nearbyAllowed) { address, allowed -> if (allowed) address else "" }
                .distinctUntilChanged()
                .collectLatest { address ->
                    val keys = if (address.isEmpty()) null else keysOf(pc.pairing)
                    if (keys == null) {
                        Log.i(TAG, "No BLE link yet, Wi-Fi only")
                        return@collectLatest
                    }
                    BleLink(
                        context,
                        pc.id,
                        address,
                        keys,
                        hello,
                        status,
                        blePace,
                        onAddresses = { addresses ->
                            pairedPcRepository.saveAddresses(pc.pairing, addresses)
                            wifiPace.hurry()
                        },
                        onWifiWanted = wifi::reconnectNow,
                        onOther = messenger::deliver,
                        onHelloAgain = messenger::readCapabilities,
                        onWrongPc = { ConnectionNotifications.askToPairAgain(context, pc.name) },
                    ) { onSession(LinkPath.BLUETOOTH, it) }.run()
                }
        }

        /** The one [BleKeys] of [pairing]; read from storage only the first time. */
        private suspend fun keysOf(pairing: String): BleKeys? {
            bleKeys?.let { if (it.pairing == pairing) return it }
            val secrets =
                try {
                    pairedPcRepository.bleSecrets(pairing)
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    Log.w(TAG, "The BLE key cannot be read: ${e.message}")
                    null
                } ?: return null
            val crypto =
                BleChannelCrypto(
                    secrets.key,
                    BleChannelCrypto.Sender.PHONE,
                    secrets.counters.nextSend,
                    secrets.counters.lastReceived,
                )
            val store =
                object : BleCounterStore {
                    override suspend fun saveSendCounter(nextSendCounter: Long) =
                        pairedPcRepository.saveBleSendCounter(pairing, nextSendCounter)

                    override suspend fun saveReceivedCounter(lastReceivedCounter: Long) =
                        pairedPcRepository.saveBleReceivedCounter(pairing, lastReceivedCounter)
                }
            return BleKeys(pairing, crypto, store).also { bleKeys = it }
        }

        /** Someone picked the phone up: a good moment for an attempt, also in the quiet mode. */
        private suspend fun watchScreen() {
            val receiver =
                object : BroadcastReceiver() {
                    override fun onReceive(
                        context: Context,
                        intent: Intent,
                    ) = retryNow()
                }
            val filter = IntentFilter(Intent.ACTION_SCREEN_ON)
            ContextCompat.registerReceiver(context, receiver, filter, ContextCompat.RECEIVER_NOT_EXPORTED)
            try {
                awaitCancellation()
            } finally {
                context.unregisterReceiver(receiver)
            }
        }

        /** Keeps the sessions that finished `Hello`; what the PC said goes once no path is left. */
        private fun onSession(
            path: LinkPath,
            session: PcSession?,
        ) {
            val now = messenger.onSession(path, session)
            // What the phone offers may have changed since this session began.
            if (session != null && session.takesHelloAgain) scope.launch { sayHello(session) }
            if (now.isEmpty()) status.update { it.copy(remote = null, pcStatus = null) }
        }

        /** Sends battery, charging, Do Not Disturb and storage on the best open path: Wi-Fi, else Bluetooth. */
        private suspend fun reportPhoneState() {
            // "Sync Do Not Disturb" off: the PC does not learn about it.
            val dnd = settingsRepository.settings.map { it.features.doNotDisturbSync }.distinctUntilChanged()
            val rssi = rssiReports().onStart { emit(null) }
            val states =
                combine(PhoneState.states(context), PhoneStorage.changes(context)) { phone, storage ->
                    storage?.addTo(phone) ?: phone
                }
            combine(states, dnd, rssi, bestSession()) { phone, syncDnd, dbm, session ->
                (if (syncDnd) phone else phone.copy(focus_active = null)).copy(ble_rssi_dbm = dbm) to session
            }.collect { (state, session) ->
                if (session == null) return@collect
                if (Capability.CAPABILITY_DEVICE_STATE !in session.awaitHello().capabilities) return@collect
                try {
                    session.send(Envelope.Body.DeviceState(state))
                    Log.d(
                        TAG,
                        "DeviceState on ${session.path}: ${state.battery_percent}%, charging ${state.charging}, " +
                            "focus ${state.focus_active}",
                    )
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    Log.d(TAG, "DeviceState not sent on ${session.path}: ${e.message}")
                }
            }
        }

        /** The PC's signal as this phone measures it, for the proximity lock (protocol/README "Proximity"). */
        private fun rssiReports(): Flow<Int?> {
            val gate = RssiGate()
            return flow {
                while (true) {
                    val dbm = status.snapshot.value.rssi
                    if (dbm != null && gate.accept(dbm, SystemClock.elapsedRealtime())) emit(dbm)
                    delay(RSSI_INTERVAL)
                }
            }
        }

        /** Now playing on the best open path; artwork only on Wi-Fi, so a move to Wi-Fi sends it again. */
        private suspend fun reportMedia() {
            combine(mediaBridge.states(), bestSession(), ::Pair).collect { (state, session) ->
                Log.d(TAG, "Media: ${if (state.active) "${state.app_id}, playing ${state.playing}" else "nothing"}")
                if (session == null) return@collect
                if (Capability.CAPABILITY_MEDIA !in session.awaitHello().capabilities) return@collect
                val body = if (session.path == LinkPath.WIFI) state else state.copy(artwork_jpeg = ByteString.EMPTY)
                try {
                    session.send(Envelope.Body.MediaState(body))
                } catch (e: CancellationException) {
                    throw e
                } catch (e: Exception) {
                    Log.d(TAG, "MediaState not sent on ${session.path}: ${e.message}")
                }
            }
        }

        private fun bestSession(): Flow<PcSession?> =
            messenger.sessions.map { it[LinkPath.WIFI] ?: it[LinkPath.BLUETOOTH] }.distinctUntilChanged()

        private companion object {
            const val TAG = "FenpoConnection"
            val LEAVE_TIMEOUT = 1.seconds
            val RSSI_INTERVAL = 5.seconds
            val QUIET_AFTER = 15.minutes
        }
    }

/**
 * Runs [links] for the stored pairing. A new pairing (also with the same PC: new key, perhaps a new
 * certificate) or a forgotten PC ends them, and the new ones start only when the old ones are gone.
 * Changed Wi-Fi addresses, the name or the Bluetooth address do not.
 */
internal suspend fun Flow<PairedPc?>.forEachPairing(links: suspend (PairedPc) -> Unit) =
    distinctUntilChanged { old, new -> old?.identity() == new?.identity() }
        .collectLatest { pc -> if (pc != null) links(pc) }

private fun PairedPc.identity() = Triple(pairing, id, certificateSha256)
