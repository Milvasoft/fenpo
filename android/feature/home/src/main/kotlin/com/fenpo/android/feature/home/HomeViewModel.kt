package com.fenpo.android.feature.home

import android.net.Uri
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.ConnectionStarter
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.LinkState
import com.fenpo.android.core.connection.LocalNetwork
import com.fenpo.android.core.connection.PcWaker
import com.fenpo.android.core.connection.VersionGap
import com.fenpo.android.core.connection.clipboard.ClipboardSync
import com.fenpo.android.core.connection.notifications.NotificationMirror
import com.fenpo.android.core.connection.transfer.SendResult
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.connection.versionGap
import com.fenpo.android.core.data.entitlements.InstallRecord
import com.fenpo.android.core.data.notifications.NotificationAppsRepository
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.permissions.AppPermission
import com.fenpo.android.core.data.permissions.PermissionChecker
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.data.transfer.TransferHistory
import com.fenpo.android.core.data.transfer.TransferOutcome
import com.fenpo.android.core.designsystem.component.PcChoice
import com.fenpo.protocol.v1.DevicePlatform
import com.fenpo.protocol.v1.Hello
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import java.time.Instant
import javax.inject.Inject

/**
 * State for the home and PC screens: the paired PC, the live connection paths and the last
 * clipboard items each way, recent transfers and the notification mirroring summary.
 */
@HiltViewModel
class HomeViewModel
    @Inject
    constructor(
        pairedPcRepository: PairedPcRepository,
        connectionStatus: ConnectionStatus,
        private val clipboardSync: ClipboardSync,
        private val transferManager: TransferManager,
        transferHistory: TransferHistory,
        notificationMirror: NotificationMirror,
        notificationApps: NotificationAppsRepository,
        private val settingsRepository: SettingsRepository,
        private val permissionChecker: PermissionChecker,
        private val connectionStarter: ConnectionStarter,
        private val localNetwork: LocalNetwork,
        private val pcWaker: PcWaker,
        private val installRecord: InstallRecord,
    ) : ViewModel() {
        private val granted = MutableStateFlow(readPermissions())

        /** Permissions the home screen reminds of; "Nearby devices" has its own text on the PC card. */
        private val missingPermissions =
            combine(granted, settingsRepository.settings) { granted, settings ->
                (REMINDED - granted - settings.skippedPermissions).size
            }

        /** "Notifications go to your PC": shown while mirroring is on and Android lets Fenpo read them. */
        private val mirroring =
            combine(
                settingsRepository.settings,
                notificationApps.settings,
                notificationMirror.last,
                granted,
            ) { settings, apps, last, granted ->
                if (!settings.features.notificationMirroring || AppPermission.NOTIFICATION_ACCESS !in granted) {
                    null
                } else {
                    MirroringSummary(apps.apps.count { it.enabled }, last?.sender, last?.at)
                }
            }

        val uiState: StateFlow<HomeUiState> =
            combine(
                pairedPcRepository.pairedPc,
                connectionStatus.snapshot,
                clipboardSync.toPc,
                clipboardSync.fromPc,
                transferHistory.records,
            ) { pc, connection, toPc, fromPc, records ->
                HomeUiState(
                    pc =
                        pc?.let {
                            PcCardState(
                                id = it.id,
                                name = it.name,
                                osLabel = connection.remote?.osLabel(),
                                connected = connection.connected,
                                bluetooth = connection.bluetooth == LinkState.CONNECTED,
                                wifi = connection.wifi == LinkState.CONNECTED,
                                wifiKind = connection.wifiKind,
                                problem = connection.problem,
                                searching =
                                    connection.bluetooth == LinkState.CONNECTING ||
                                        connection.wifi == LinkState.CONNECTING,
                                phoneOnWifi = connection.wifi == LinkState.CONNECTED || localNetwork.available,
                                versionGap =
                                    connection.remote?.takeIf { connection.connected }?.versionGap()
                                        ?: VersionGap.NONE,
                                canWake = it.wakeAddresses.isNotEmpty() && localNetwork.available,
                            )
                        },
                    phoneClipboardPreview = toPc,
                    pcClipboardPreview = fromPc,
                    transfers =
                        records
                            .filter { it.outcome == TransferOutcome.COMPLETED }
                            .take(RECENT_TRANSFERS)
                            .map { TransferItem(it.id, it.fileName, it.incoming, it.at) },
                    now = Instant.now(),
                )
            }.combine(settingsRepository.settings) { state, settings ->
                state.copy(
                    pc = state.pc?.copy(paused = settings.connectionPaused),
                    layout = settings.homeLayout,
                )
            }.combine(mirroring) { state, summary -> state.copy(mirroring = summary) }
                .combine(missingPermissions) { state, missing -> state.copy(missingPermissions = missing) }
                .combine(installRecord.hasNews) { state, news -> state.copy(hasNews = news) }
                .combine(pairedPcRepository.pcs) { state, pcs ->
                    state.copy(pcs = pcs.map { PcChoice(it.id, it.name, it.id == state.pc?.id) })
                }.combine(transferManager.active) { state, active -> state.copy(transferring = active.isNotEmpty()) }
                .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), HomeUiState(ready = false))

        /** Permissions can change while the screen is away. */
        fun refresh() {
            granted.value = readPermissions()
        }

        /** "Connect now": both paths try at once instead of after their wait. */
        fun connectNow() = connectionStarter.connectNow()

        fun usePc(id: String) = connectionStarter.usePc(id)

        /** "Disconnect": stays so until "Connect now". */
        fun disconnect() = connectionStarter.disconnect()

        fun closeNews() {
            viewModelScope.launch { installRecord.markNewsRead() }
        }

        /** Sends the wake signal and looks for the PC at once; `false` when it could not be sent. */
        suspend fun wake(): Boolean = pcWaker.wake().also { if (it) connectionStarter.connectNow() }

        /** The user does not want to be reminded of what is missing now. */
        fun skipMissingPermissions() {
            val missing = REMINDED - granted.value
            viewModelScope.launch { settingsRepository.setSkippedPermissions(missing) }
        }

        private fun readPermissions() = AppPermission.shown.filter(permissionChecker::isGranted).toSet()

        /** "Paste from PC": asks the PC for its clipboard; a text that says why it cannot be asked, or `null`. */
        suspend fun requestPcClipboard(): Int? = clipboardSync.requestFromPc()

        /** "Send photos" with what the photo picker returned. */
        suspend fun sendPhotos(uris: List<Uri>): SendResult = transferManager.send(uris)

        /** "Windows 11 26300" from Hello; just "Windows" from a PC that does not send the version yet. */
        private fun Hello.osLabel(): String? =
            os_version.ifBlank { if (platform == DevicePlatform.DEVICE_PLATFORM_WINDOWS) WINDOWS else null }

        private companion object {
            const val WINDOWS = "Windows"
            const val RECENT_TRANSFERS = 3
            val REMINDED =
                setOf(
                    AppPermission.POST_NOTIFICATIONS,
                    AppPermission.NOTIFICATION_ACCESS,
                    AppPermission.BATTERY,
                )
        }
    }
