package com.fenpo.android.core.connection

import android.content.Context
import android.os.Build
import android.os.PowerManager
import com.fenpo.android.core.connection.notifications.NotificationMirror
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.permissions.AppPermission
import com.fenpo.android.core.data.permissions.PermissionChecker
import com.fenpo.android.core.data.photobackup.PhotoBackupRepository
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.data.transfer.TransferHistory
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import java.time.Instant
import java.time.temporal.ChronoUnit
import javax.inject.Inject
import javax.inject.Singleton

/** One change of the connection, for the report: states only, no names or addresses. */
private data class ConnectionChange(
    val bluetooth: LinkState,
    val wifi: LinkState,
    val problem: ConnectionProblem?,
    val waiting: Boolean,
)

/**
 * What helps to find out why something does not work, as text the user reads and shares. It is put
 * together from the values named here and never from logs or stored data, so it cannot contain
 * message or clipboard text, file, app or device names, keys, phone numbers or network addresses.
 */
@Singleton
class DiagnosticReport
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val status: ConnectionStatus,
        private val settingsRepository: SettingsRepository,
        private val pairedPcRepository: PairedPcRepository,
        private val permissionChecker: PermissionChecker,
        private val transferHistory: TransferHistory,
        private val photoBackup: PhotoBackupRepository,
        private val notificationMirror: NotificationMirror,
    ) {
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
        private val changes = ArrayDeque<Pair<Instant, ConnectionChange>>()

        /** Call once when the process starts: remembers the last connection changes until it ends. */
        fun watch() {
            scope.launch { follow() }
        }

        internal suspend fun follow() {
            status.snapshot
                .map { ConnectionChange(it.bluetooth, it.wifi, it.problem, it.quiet) }
                .distinctUntilChanged()
                .collect { change ->
                    synchronized(changes) {
                        if (changes.size == MAX_CHANGES) changes.removeFirst()
                        changes.addLast(Instant.now() to change)
                    }
                }
        }

        /** The report, in English for whoever helps. */
        suspend fun text(): String =
            buildString {
                val now = Instant.now()
                section("Fenpo problem report")
                line("Written", now.short())
                app()
                phone()
                pc()
                connection()
                settings()
                transfers()
                section("Connection changes since the app started")
                val seen = synchronized(changes) { changes.toList() }
                seen.forEach { (at, change) ->
                    val waiting = if (change.waiting) ", waiting" else ""
                    val problem = change.problem?.let { ", $it" }.orEmpty()
                    appendLine("${at.short()} Bluetooth ${change.bluetooth}, Wi-Fi ${change.wifi}$problem$waiting")
                }
            }.trim()

        private fun StringBuilder.app() {
            val info = context.packageManager.getPackageInfo(context.packageName, 0)
            line("Fenpo", "${info.versionName} (${info.longVersionCode})")
            line("Installed", Instant.ofEpochMilli(info.firstInstallTime).short())
            line("Updated", Instant.ofEpochMilli(info.lastUpdateTime).short())
        }

        private fun StringBuilder.phone() {
            section("Phone")
            line("Model", "${Build.MANUFACTURER} ${Build.MODEL}")
            line(
                "Android",
                "${Build.VERSION.RELEASE} (${Build.VERSION.SDK_INT}), patch ${Build.VERSION.SECURITY_PATCH}",
            )
            line(
                "Language",
                context.resources.configuration.locales[0]
                    .toLanguageTag(),
            )
            line("Battery saver", context.getSystemService(PowerManager::class.java).isPowerSaveMode)
            AppPermission.shown.forEach { line("Permission $it", permissionChecker.isGranted(it)) }
        }

        private suspend fun StringBuilder.pc() {
            section("PC")
            val pc = pairedPcRepository.pairedPc.first()
            line("Paired", pc != null)
            line("Paired PCs", pairedPcRepository.pcs.first().size)
            if (pc != null) {
                line("Known over Bluetooth", pc.bleAddress.isNotEmpty())
                line("Known addresses", pc.addresses.size)
                line("Can be woken", pc.wakeAddresses.isNotEmpty())
            }
            val hello = status.snapshot.value.remote
            if (hello == null) {
                line("Last answer", "none since the app started")
            } else {
                line("Fenpo on the PC", hello.app_version)
                line("System", hello.os_version)
                line("Offers", hello.capabilities.joinToString { it.name.removePrefix("CAPABILITY_") })
                line("Compared with this phone", hello.versionGap())
            }
        }

        private fun StringBuilder.connection() {
            section("Connection")
            val now = status.snapshot.value
            line("Bluetooth", "${now.bluetooth}${now.rssi?.let { ", $it dBm" }.orEmpty()}")
            line("Wi-Fi", if (now.wifi == LinkState.CONNECTED) "${now.wifi} over ${now.wifiKind}" else now.wifi)
            line("Problem", now.problem ?: "none")
            line("Waiting for the PC", now.quiet)
            line("Background service", ConnectionService.inForeground)
            line("Notification listener", notificationMirror.listening.value)
        }

        private suspend fun StringBuilder.settings() {
            section("Settings")
            val settings = settingsRepository.settings.first()
            with(settings.features) {
                line("Notifications to the PC", notificationMirroring)
                line("Messages", messageSync)
                line("Clipboard", clipboardSharing)
                line("Screenshots", screenshotSharing)
                line("Do Not Disturb", doNotDisturbSync)
                line("PC notifications", pcNotifications)
                line("Photo library", photoLibrary)
            }
            line("Photo backup", photoBackup.settings.first().enabled)
            line("May use a VPN", settings.connectOverVpn)
            line("Disconnected by the user", settings.connectionPaused)
        }

        private suspend fun StringBuilder.transfers() {
            section("Last transfers")
            val counts =
                transferHistory.records
                    .first()
                    .groupingBy { "${if (it.incoming) "Received" else "Sent"}, ${it.outcome}" }
                    .eachCount()
            if (counts.isEmpty()) appendLine("none")
            counts.toSortedMap().forEach { (what, count) -> line(what, count) }
        }

        private fun StringBuilder.section(title: String) {
            if (isNotEmpty()) appendLine()
            appendLine(title)
        }

        private fun StringBuilder.line(
            name: String,
            value: Any?,
        ) {
            val text =
                when (value) {
                    true -> "yes"
                    false -> "no"
                    else -> value.toString()
                }
            appendLine("$name: $text")
        }

        private fun Instant.short() = truncatedTo(ChronoUnit.SECONDS).toString()

        private companion object {
            const val MAX_CHANGES = 60
        }
    }
