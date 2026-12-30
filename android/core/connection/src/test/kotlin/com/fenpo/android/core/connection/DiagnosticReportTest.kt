package com.fenpo.android.core.connection

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.notifications.NotificationMirror
import com.fenpo.android.core.connection.photos.PhotoBackupTest
import com.fenpo.android.core.data.notifications.NotificationAppSettings
import com.fenpo.android.core.data.notifications.NotificationAppsRepository
import com.fenpo.android.core.data.notifications.QuietHours
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.android.core.data.pc.WakeAddress
import com.fenpo.android.core.data.permissions.AppPermission
import com.fenpo.android.core.data.permissions.PermissionChecker
import com.fenpo.android.core.data.transfer.TransferHistory
import com.fenpo.android.core.data.transfer.TransferOutcome
import com.fenpo.android.core.data.transfer.TransferRecord
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Hello
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import okio.ByteString.Companion.decodeHex
import org.junit.Test
import org.junit.runner.RunWith
import java.time.Instant
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class DiagnosticReportTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val status = ConnectionStatus()
    private val current =
        listOf(Capability.CAPABILITY_PC_COMMANDS, Capability.CAPABILITY_PHOTO_BACKUP, Capability.CAPABILITY_NOTES)

    @Test
    fun saysHowThingsAreButNotWhoseTheyAre() =
        runTest {
            val pcs = FakePairedPc()
            pcs.pairedPc.value =
                PairedPc(
                    id = "secret-id",
                    name = "SECRET-PC",
                    certificateSha256 = "secret-cert",
                    addresses = listOf("192.168.7.7:5000"),
                    bleAddress = "AA:BB:CC:DD:EE:FF",
                    pairing = "secret-pairing",
                    wakeAddresses = listOf(WakeAddress("11:22:33:44:55:66", "192.168.7.7", "192.168.7.255")),
                )
            val history =
                object : TransferHistory {
                    override val records =
                        flowOf(
                            listOf(
                                TransferRecord("t", "secret.pdf", 1, true, Instant.EPOCH, 5, TransferOutcome.COMPLETED),
                            ),
                        )

                    override suspend fun add(record: TransferRecord) = Unit
                }
            val settings = FakeSettings()
            val permissions =
                object : PermissionChecker {
                    override fun isGranted(permission: AppPermission) = permission == AppPermission.CAMERA
                }
            val mirror = NotificationMirror(context, PcMessenger(), NoApps, settings)
            val report =
                DiagnosticReport(context, status, settings, pcs, permissions, history, PhotoBackupTest.Stored(), mirror)
            backgroundScope.launch { report.follow() }
            runCurrent()
            status.update {
                val hello =
                    Hello(
                        device_id = "secret-id",
                        device_name = "SECRET-PC",
                        app_version = "1.4.0",
                        os_version = "Windows 11 26300",
                        capabilities = current,
                    )
                it.copy(wifi = LinkState.CONNECTED, remote = hello)
            }
            runCurrent()

            val text = report.text()
            for (line in listOf(
                "Fenpo on the PC: 1.4.0",
                "System: Windows 11 26300",
                "Known addresses: 1",
                "Wi-Fi: CONNECTED over WIFI",
                "Permission CAMERA: yes",
                "Permission BATTERY: no",
                "Received, COMPLETED: 1",
            )) {
                assertTrue(line in text.lines(), "$line in\n$text")
            }
            assertEquals(2, text.lines().count { "Bluetooth OFF, Wi-Fi" in it })
            for (secret in listOf("secret", "192.168", "AA:BB", "11:22")) {
                assertFalse(text.contains(secret, ignoreCase = true), secret)
            }
        }

    @Test
    fun knowsWhichSideIsOlder() {
        assertEquals(VersionGap.NONE, Hello(capabilities = current).versionGap())
        assertEquals(VersionGap.PC_OLDER, Hello(capabilities = current.take(1)).versionGap())
        assertEquals(VersionGap.PC_OLDER, Hello(capabilities = current.dropLast(1)).versionGap())
        // Capability 99, which does not exist yet.
        val newer = Hello.ADAPTER.decode(Hello(capabilities = current).encode() + "3063".decodeHex().toByteArray())
        assertEquals(VersionGap.PHONE_OLDER, newer.versionGap())
    }

    private object NoApps : NotificationAppsRepository {
        override val settings = flowOf(NotificationAppSettings())

        override suspend fun setMirrorNewApps(enabled: Boolean) = Unit

        override suspend fun setAppEnabled(
            appId: String,
            enabled: Boolean,
        ) = Unit

        override suspend fun setHideText(
            appId: String,
            hide: Boolean,
        ) = Unit

        override suspend fun setDuringQuietHours(
            appId: String,
            allowed: Boolean,
        ) = Unit

        override suspend fun setQuietHours(quietHours: QuietHours) = Unit

        override suspend fun recordSeen(
            appId: String,
            name: String,
            replyable: Boolean,
        ) = Unit
    }
}
