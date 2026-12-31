package com.fenpo.android.core.connection.host

import android.content.Context
import android.net.Uri
import android.os.PowerManager
import android.util.Log
import com.fenpo.android.core.connection.clipboard.ClipboardSync
import com.fenpo.android.core.data.device.LocalDeviceRepository
import com.fenpo.android.core.data.device.PhoneControl
import com.fenpo.android.core.data.host.HostGuest
import com.fenpo.android.core.data.host.HostRepository
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.host.Guest
import com.fenpo.android.core.host.GuestSession
import com.fenpo.android.core.host.HostPolicy
import com.fenpo.android.core.host.HostServer
import com.fenpo.android.core.host.PairingCodes
import com.fenpo.android.core.pairing.PairingUri
import com.fenpo.android.core.security.IdentityProvider
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.android.core.transport.tls.sha256
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.DeviceState
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Error
import com.fenpo.protocol.v1.ErrorCode
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.TransferStreamHeader
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okio.ByteString
import okio.ByteString.Companion.decodeHex
import java.io.IOException
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.util.concurrent.ConcurrentHashMap
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.seconds

/**
 * What the settings page shows.
 *
 * @property listening Other phones can connect.
 * @property connected Certificates of the connected ones.
 * @property asking Name of a phone that wants to pair; [PhoneHost.answer] says whether it may.
 */
data class PhoneHostState(
    val listening: Boolean = false,
    val connected: Set<String> = emptySet(),
    val asking: String? = null,
)

/** What became of something for another phone. */
enum class GuestSendResult { STARTED, EMPTY, TOO_LARGE, NOT_CONNECTED, TURNED_OFF }

/**
 * This phone as something other phones use (DECISIONS #100): they pair with a code it shows, then see and
 * control its screen and exchange files and the clipboard with it. [PhoneHostService] keeps [run] alive.
 */
@Singleton
class PhoneHost
    @Inject
    internal constructor(
        @param:ApplicationContext private val context: Context,
        private val repository: HostRepository,
        private val localDevice: LocalDeviceRepository,
        private val identities: IdentityProvider,
        private val settings: SettingsRepository,
        private val control: PhoneControl,
        private val clipboard: ClipboardSync,
        private val files: GuestFiles,
        private val network: HostNetwork,
        private val screen: HostScreen,
    ) : HostPolicy {
        private val codes = PairingCodes()
        private val sessions = ConcurrentHashMap<ByteString, GuestSession>()

        @Volatile private var server: HostServer? = null

        @Volatile private var port = 0

        @Volatile private var question: CompletableDeferred<Boolean>? = null

        private val _state = MutableStateFlow(PhoneHostState())
        val state: StateFlow<PhoneHostState> = _state.asStateFlow()

        /** Lets the paired phones in until cancelled. */
        internal suspend fun run() {
            val device = localDevice.localDevice()
            val running = HostServer(identities.identity(device.id), codes, this)
            try {
                while (true) {
                    try {
                        listen(running, device.id, device.name)
                    } catch (e: IOException) {
                        log("Listening ended: ${e.message}")
                    }
                    delay(AGAIN)
                }
            } finally {
                server = null
                _state.value = PhoneHostState()
                screen.stop()
            }
        }

        private suspend fun listen(
            running: HostServer,
            id: String,
            name: String,
        ) = coroutineScope {
            val listener = withContext(Dispatchers.IO) { open(repository.settings.first().port) }
            port = listener.localPort
            repository.setPort(port)
            server = running
            log("Listening on $port")
            val end = network.announce(name, id, port)
            val offers =
                launch {
                    combine(
                        repository.settings,
                        control.available,
                        screen.ready,
                        settings.settings,
                    ) { host, on, ready, all ->
                        listOf(host.control, on, ready, all.features.clipboardSharing)
                    }.distinctUntilChanged().drop(1).collect { running.offerChanged() }
                }
            _state.update { it.copy(listening = true) }
            try {
                running.run(listener)
            } finally {
                offers.cancel()
                end()
                _state.update { it.copy(listening = false) }
            }
        }

        /** The port the others know, or another one when something has taken it. */
        private fun open(known: Int): ServerSocket {
            fun on(port: Int) =
                ServerSocket().apply {
                    try {
                        reuseAddress = true
                        bind(InetSocketAddress(port), BACKLOG)
                    } catch (e: IOException) {
                        close()
                        throw e
                    }
                }
            return try {
                on(known)
            } catch (e: IOException) {
                if (known == 0) throw e
                on(0)
            }
        }

        /** A new code to show, or `null` while nobody could reach this phone. Older ones are worth nothing then. */
        suspend fun code(): PairingUri? {
            val at = network.current()
            if (!_state.value.listening || at.isEmpty()) return null
            val device = localDevice.localDevice()
            return PairingUri(
                version = 1,
                pcId = device.id,
                pcName = device.name,
                addresses = at.endpoints(port),
                certificateSha256 = identities.identity(device.id).certificate.sha256(),
                token = codes.next(),
            )
        }

        /** The code went off the screen: it is worth nothing, and an open question is answered with no. */
        fun hideCode() {
            codes.drop()
            question?.complete(false)
        }

        /** The user's answer to [PhoneHostState.asking]. */
        fun answer(allowed: Boolean) {
            question?.complete(allowed)
        }

        suspend fun remove(guest: HostGuest) {
            repository.remove(guest.certificateSha256)
            server?.dismiss(guest.certificateSha256.decodeHex())
        }

        /** Sends the clipboard to [guest]. Only while an activity of this app has the focus, as Android wants. */
        suspend fun sendClipboard(guest: HostGuest): GuestSendResult {
            val session = sessions[guest.certificateSha256.decodeHex()] ?: return GuestSendResult.NOT_CONNECTED
            return when (val content = clipboard.forGuest()) {
                is ClipboardSync.ForGuest.Ready -> {
                    try {
                        session.send(Envelope.Body.Clipboard(content.item))
                        GuestSendResult.STARTED
                    } catch (e: IOException) {
                        log("Clipboard not sent: ${e.message}")
                        GuestSendResult.NOT_CONNECTED
                    }
                }

                ClipboardSync.ForGuest.Empty -> {
                    GuestSendResult.EMPTY
                }

                ClipboardSync.ForGuest.TooLarge -> {
                    GuestSendResult.TOO_LARGE
                }

                ClipboardSync.ForGuest.TurnedOff -> {
                    GuestSendResult.TURNED_OFF
                }
            }
        }

        fun sendFiles(
            guest: HostGuest,
            uris: List<Uri>,
        ): GuestSendResult {
            val session = sessions[guest.certificateSha256.decodeHex()] ?: return GuestSendResult.NOT_CONNECTED
            files.send(session, uris)
            return GuestSendResult.STARTED
        }

        override fun accepts(address: InetAddress): Boolean {
            if (!network.serves(address)) return false
            // The phone may sleep: long enough awake for the handshake and the first answers.
            @Suppress("WakelockTimeout")
            context
                .getSystemService(PowerManager::class.java)
                .newWakeLock(PowerManager.PARTIAL_WAKE_LOCK, "fenpo:guest")
                .acquire(GREETING.inWholeMilliseconds)
            return true
        }

        override suspend fun hello(): Hello {
            val host = repository.settings.first()
            val clipboardOn =
                settings.settings
                    .first()
                    .features.clipboardSharing
            val offered =
                buildSet {
                    add(Capability.CAPABILITY_DEVICE_STATE)
                    add(Capability.CAPABILITY_FILE_TRANSFER)
                    // Without Android's consent this phone asks its user when somebody wants to look.
                    add(Capability.CAPABILITY_PC_SCREEN_ASK)
                    if (screen.ready.value) add(Capability.CAPABILITY_PC_SCREEN)
                    if (clipboardOn) add(Capability.CAPABILITY_CLIPBOARD)
                    if (host.control && control.available.value) add(Capability.CAPABILITY_PC_INPUT)
                }
            return localDevice.localDevice().copy(capabilities = offered).hello()
        }

        override suspend fun guest(certificateSha256: ByteString): Guest? =
            repository.settings
                .first()
                .guests
                .firstOrNull { it.certificateSha256 == certificateSha256.hex() }
                ?.let { Guest(it.id, it.name, certificateSha256) }

        override suspend fun allows(name: String): Boolean {
            val answer = CompletableDeferred<Boolean>()
            question = answer
            _state.update { it.copy(asking = name) }
            try {
                return answer.await()
            } finally {
                question = null
                _state.update { it.copy(asking = null) }
            }
        }

        override suspend fun save(guest: Guest) =
            repository.add(HostGuest(guest.id, guest.name, guest.certificateSha256.hex()))

        override suspend fun serve(session: GuestSession) {
            val certificate = session.guest.certificateSha256
            sessions[certificate] = session
            files.came(session)
            _state.update { it.copy(connected = it.connected + certificate.hex()) }
            log("${session.guest.name} connected")
            try {
                coroutineScope {
                    val addresses = launch { tellAddresses(session) }
                    for (envelope in session.incoming) handle(session, envelope)
                    addresses.cancel()
                }
            } catch (e: IOException) {
                log("${session.guest.name}: ${e.message}")
            } finally {
                withContext(NonCancellable) {
                    files.left(session)
                    screen.left(session)
                }
                // Another connection of the same phone may have taken over.
                if (sessions.remove(certificate, session)) {
                    _state.update { it.copy(connected = it.connected - certificate.hex()) }
                }
                log("${session.guest.name} left")
            }
        }

        private suspend fun tellAddresses(session: GuestSession) {
            network.addresses().collect { at ->
                if (at.isEmpty()) return@collect
                val state = DeviceState(addresses = at.endpoints(port).map { it.toString() })
                session.send(Envelope.Body.DeviceState(state))
            }
        }

        private suspend fun handle(
            session: GuestSession,
            envelope: Envelope,
        ) {
            when (val body = envelope.body) {
                is Envelope.Body.Clipboard -> {
                    clipboard.fromGuest(body.value, session.guest.name)
                }

                is Envelope.Body.ClipboardRequest -> {
                    val message = "Android does not allow reading the clipboard in the background"
                    val error = Error(code = ErrorCode.ERROR_CODE_UNSUPPORTED, message = message)
                    session.send(Envelope.Body.Error(error), envelope.id)
                }

                is Envelope.Body.TransferOffer,
                is Envelope.Body.TransferAccept,
                is Envelope.Body.TransferProgress,
                is Envelope.Body.TransferCancel,
                -> {
                    files.onMessage(session, envelope)
                }

                else -> {
                    screen.onMessage(session, envelope, repository.settings.first().control)
                }
            }
        }

        override suspend fun transfer(
            guest: Guest,
            header: TransferStreamHeader,
            data: DataConnection,
        ) = files.transfer(guest, header, data)

        override suspend fun stream(
            guest: Guest,
            open: MediaStreamOpen,
            data: DataConnection,
        ) = screen.stream(guest, open, data)

        override fun log(message: String) {
            Log.i(TAG, message)
        }

        private companion object {
            const val TAG = "FenpoHost"
            const val BACKLOG = 16
            val AGAIN = 3.seconds
            val GREETING = 15.seconds
        }
    }
