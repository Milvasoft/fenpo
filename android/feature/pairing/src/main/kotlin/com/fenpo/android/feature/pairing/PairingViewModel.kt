package com.fenpo.android.feature.pairing

import android.app.Activity
import android.content.Intent
import android.content.IntentSender
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.AssociationOutcome
import com.fenpo.android.core.connection.ConnectionStarter
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.LocalNetwork
import com.fenpo.android.core.connection.PcLinkSetup
import com.fenpo.android.core.data.device.LocalDeviceRepository
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.permissions.PermissionChecker
import com.fenpo.android.core.pairing.PairingClient
import com.fenpo.android.core.pairing.PairingOutcome
import com.fenpo.android.core.pairing.PairingUri
import com.fenpo.android.core.pairing.PairingUriResult
import com.fenpo.android.core.security.IdentityProvider
import com.fenpo.android.core.transport.tls.TlsConnector
import com.fenpo.protocol.v1.DevicePlatform
import dagger.assisted.Assisted
import dagger.assisted.AssistedFactory
import dagger.assisted.AssistedInject
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlin.time.Duration.Companion.seconds

/**
 * Runs pairing for one scanned code: Wi‑Fi (TLS, `PairingRequest`, `Hello`), then the companion
 * device association, then the Bluetooth bond. Each step starts when the screen asks for it,
 * because the association needs the activity to show the system dialog. The pairing holds from the
 * Wi‑Fi step on: Bluetooth can fail, be skipped or not be allowed. Without a code it does only the
 * Bluetooth steps, for a pairing that was left before them.
 */
@HiltViewModel(assistedFactory = PairingViewModel.Factory::class)
class PairingViewModel
    @AssistedInject
    constructor(
        @Assisted private val code: String,
        private val identityProvider: IdentityProvider,
        private val localDeviceRepository: LocalDeviceRepository,
        private val pairedPcRepository: PairedPcRepository,
        private val linkSetup: PcLinkSetup,
        private val connectionStarter: ConnectionStarter,
        private val connectionStatus: ConnectionStatus,
        private val localNetwork: LocalNetwork,
        private val permissionChecker: PermissionChecker,
    ) : ViewModel() {
        private val uri: PairingUri? = (PairingUri.parse(code) as? PairingUriResult.Valid)?.uri

        private val _state =
            MutableStateFlow(
                PairingStepsState(pcName = uri?.pcName.orEmpty()).let {
                    if (uri == null && code.isNotEmpty()) it.failed(PairingProblem.UNEXPECTED) else it
                },
            )
        val state: StateFlow<PairingStepsState> = _state.asStateFlow()

        private var job: Job? = null
        private var bluetoothAllowed = true
        private var localNetworkAllowed = true

        /**
         * Starts the Wi‑Fi step once; later calls do nothing while it runs or after it succeeded.
         *
         * @param bluetoothAllowed Whether Fenpo may use Bluetooth; without it pairing ends with Wi‑Fi.
         * @param localNetworkAllowed Whether Fenpo may reach devices on the local network.
         */
        fun start(
            bluetoothAllowed: Boolean,
            localNetworkAllowed: Boolean,
        ) {
            this.bluetoothAllowed = bluetoothAllowed
            this.localNetworkAllowed = localNetworkAllowed
            if (uri == null && code.isNotEmpty()) return
            if (job?.isActive == true || _state.value.wifi == StepStatus.DONE) return
            job =
                viewModelScope.launch {
                    val pc = connectedPc(uri)
                    when {
                        // Wi‑Fi works since the pairing that was left; its code and key stay good.
                        pc != null && pc.bleAddress.isEmpty() && !pc.phone -> wifiDone(pc.name)

                        pc != null -> _state.update { it.connectedAlready() }

                        uri != null -> pair(uri)

                        else -> _state.update { it.failed(PairingProblem.UNEXPECTED) }
                    }
                }
        }

        private fun wifiDone(pcName: String) =
            _state.update { it.wifiDone(pcName, bluetoothAllowed).withPermissions(allPermissions) }

        private val allPermissions: Boolean
            get() = permissionChecker.missing().isEmpty()

        /** Pairs although the phone is connected to this PC, or again after the PC could not be reached. */
        fun pairAgain() {
            val uri = uri ?: return
            if (job?.isActive == true) return
            job = viewModelScope.launch { pair(uri) }
        }

        /**
         * The PC in use when [uri] is its code and the connection works, so the code changes nothing. Any doubt
         * means pairing again. Without a code it is the PC in use, connected or not.
         */
        private suspend fun connectedPc(uri: PairingUri?): PairedPc? {
            val pc = pairedPcRepository.pairedPc.first() ?: return null
            if (uri == null) return pc
            val same = pc.id == uri.pcId && pc.certificateSha256 == uri.certificateSha256.hex()
            return pc.takeIf { same && connectionStatus.snapshot.value.let { it.connected && it.problem == null } }
        }

        private suspend fun pair(uri: PairingUri) {
            _state.update { it.looking() }
            val device = localDeviceRepository.localDevice()
            val client = PairingClient(TlsConnector(identityProvider.identity(device.id)), device)
            var countdown: Job? = null
            val outcome =
                try {
                    client.pair(
                        uri.copy(addresses = localNetwork.order(uri.addresses)),
                        localNetwork.socketFactory(),
                        onAsked = { countdown = viewModelScope.launch { countDown() } },
                    )
                } finally {
                    countdown?.cancel()
                }
            when (outcome) {
                is PairingOutcome.Paired -> {
                    // The connection service reconnects on its own; this socket has done its job.
                    outcome.connection.close()
                    val pc = outcome.pc
                    val paired =
                        PairedPc(
                            id = pc.pcId,
                            name = pc.pcName,
                            certificateSha256 = pc.certificateSha256.hex(),
                            addresses = pc.addresses.map { it.toString() },
                            phone = pc.session.remote.platform == DevicePlatform.DEVICE_PLATFORM_ANDROID,
                        )
                    // Wi‑Fi works from here on, even if the Bluetooth steps are never finished. Another PC
                    // that was in use until now stays paired.
                    connectionStarter.changePc {
                        pairedPcRepository.save(paired, bleChannelKey = pc.bleChannelKey.toByteArray())
                    }
                    if (paired.phone) {
                        _state.update {
                            it
                                .wifiDone(pc.pcName, bluetoothAllowed = true)
                                .withoutBluetooth(WifiOnly.PHONE)
                                .withPermissions(allPermissions)
                        }
                    } else {
                        wifiDone(pc.pcName)
                    }
                }

                is PairingOutcome.Failed -> {
                    val problem = PairingProblem.of(outcome.error, localNetwork.available, localNetworkAllowed)
                    _state.update { it.failed(problem) }
                }
            }
        }

        /** Shows how long the question on the PC stays open; the PC's own answer ends it. */
        private suspend fun countDown() {
            for (left in PairingStepsState.ANSWER_SECONDS downTo 0) {
                _state.update { it.copy(secondsToAnswer = left) }
                delay(1.seconds)
            }
        }

        /**
         * Runs the association and the bond; [launch] shows the system's companion device dialog.
         * [activity] is only used while that dialog is open (Android 12 needs it).
         */
        fun linkBluetooth(
            activity: Activity,
            launch: (IntentSender) -> Unit,
        ) {
            if (job?.isActive == true || _state.value.device != StepStatus.ACTIVE) return
            _state.update { it.copy(linkError = null) }
            job =
                viewModelScope.launch {
                    if (!linkSetup.bluetoothOn) {
                        _state.update { it.copy(device = StepStatus.FAILED, linkError = LinkError.BLUETOOTH_OFF) }
                        return@launch
                    }
                    val association = linkSetup.associate(activity, launch)
                    if (association !is AssociationOutcome.Associated) {
                        _state.update { it.copy(device = StepStatus.FAILED, linkError = LinkError.NOT_ASSOCIATED) }
                        return@launch
                    }
                    _state.update { it.copy(device = StepStatus.DONE, bluetooth = StepStatus.ACTIVE) }
                    bond(association.associationId, association.address)
                }
        }

        /** The companion dialog closed; a cancel fails the step through [linkBluetooth]. */
        fun onCompanionDialogResult(
            resultCode: Int,
            data: Intent?,
        ) = linkSetup.onDialogResult(resultCode, data)

        /** Tries the failed Bluetooth steps again. */
        fun retryLink() {
            if (_state.value.linkError != null) _state.update { it.retryingLink() }
        }

        /** "Skip for now": the pairing is finished with Wi‑Fi alone. */
        fun skipBluetooth() {
            if (_state.value.wifi != StepStatus.DONE || _state.value.paired) return
            job?.cancel()
            _state.update { it.withoutBluetooth(WifiOnly.SKIPPED).withPermissions(allPermissions) }
        }

        private suspend fun bond(
            associationId: Int,
            address: String,
        ) {
            if (linkSetup.bondAndActivate(associationId, address)) {
                _state.update { it.bluetoothDone().withPermissions(allPermissions) }
            } else {
                _state.update { it.copy(bluetooth = StepStatus.FAILED, linkError = LinkError.BLUETOOTH_FAILED) }
            }
        }

        @AssistedFactory
        interface Factory {
            fun create(code: String): PairingViewModel
        }
    }
