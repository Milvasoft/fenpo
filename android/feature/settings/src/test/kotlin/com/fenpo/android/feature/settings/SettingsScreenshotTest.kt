package com.fenpo.android.feature.settings

import androidx.compose.foundation.layout.padding
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.phonefolders.PickedFolder
import com.fenpo.android.core.connection.photos.PhotoBackupStatus
import com.fenpo.android.core.data.host.HostGuest
import com.fenpo.android.core.data.hotspot.HotspotDetails
import com.fenpo.android.core.data.notifications.NotificationApp
import com.fenpo.android.core.data.notifications.NotificationAppSettings
import com.fenpo.android.core.data.notifications.QuietHours
import com.fenpo.android.core.data.permissions.PhotoLibraryAccess
import com.fenpo.android.core.designsystem.component.FenpoPanes
import com.fenpo.android.core.designsystem.component.PcChangeDialog
import com.fenpo.android.core.designsystem.component.PcChoice
import com.fenpo.android.core.designsystem.component.ReadableBox
import com.fenpo.android.core.designsystem.component.paneListWidth
import com.fenpo.android.core.testing.TABLET
import com.fenpo.android.core.testing.captureScreenVariants
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.GraphicsMode
import java.time.Instant

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class SettingsScreenshotTest {
    /** The state drawn in the design: defaults, two permissions missing. */
    private val state = SettingsUiState(missingPermissions = 2, mirroredApps = 12)

    @Test
    fun settings() =
        captureScreenVariants("settings") {
            SettingsScreen(
                state = state,
                systemLanguageName = "Türkçe",
                onThemeModeChange = {},
                onLanguageChange = {},
                onFeatureChange = { _, _ -> },
                onOpenPermissions = {},
            )
        }

    @Test
    fun disconnectAlert() =
        captureScreenVariants("settings_disconnect_alert") {
            SettingsScreen(
                state = state.copy(pcName = "BUGRA-PC", pcs = pcs.take(1), disconnectAlertMinutes = 5),
                systemLanguageName = "Türkçe",
                onThemeModeChange = {},
                onLanguageChange = {},
                onFeatureChange = { _, _ -> },
                onOpenPermissions = {},
                showAlertDialog = true,
            )
        }

    private val pcs =
        listOf(
            PcChoice("a", "BUGRA-PC", inUse = true),
            PcChoice("b", "BUGRA-LAPTOP", inUse = false),
            PcChoice("c", "OFIS-MASAUSTU", inUse = false),
        )

    /** Only this card: the list is far down the page. */
    @Test
    fun severalPcs() =
        captureScreenVariants("settings_pcs") {
            PcList(pcs = pcs, onUse = {}, onForget = {}, onAdd = {}, modifier = Modifier.padding(16.dp))
        }

    @Test
    fun changePc() =
        captureScreenVariants("settings_pc_change") {
            PcChangeDialog(pcName = "BUGRA-LAPTOP", onDismiss = {}, onChange = {})
        }

    @Test
    fun languageDialog() =
        captureScreenVariants("settings_language") {
            SettingsScreen(
                state = state,
                systemLanguageName = "Türkçe",
                onThemeModeChange = {},
                onLanguageChange = {},
                onFeatureChange = { _, _ -> },
                onOpenPermissions = {},
                showLanguageDialog = true,
            )
        }

    private val notificationApps =
        NotificationAppSettings(
            apps =
                listOf(
                    NotificationApp("sms", "Mesajlar", replyable = true, enabled = true),
                    NotificationApp("wa", "WhatsApp", replyable = true, enabled = true),
                    NotificationApp("tg", "Telegram", replyable = true, enabled = true, hideText = true),
                    NotificationApp("cal", "Takvim", replyable = false, enabled = true),
                    NotificationApp("mail", "E-posta", replyable = false, enabled = true),
                    NotificationApp("bank", "Banka", replyable = false, enabled = false),
                ),
            quietHours = QuietHours(enabled = true),
        )

    @Test
    fun notificationApps() =
        captureScreenVariants("settings_notification_apps") {
            NotificationAppsScreen(
                settings = notificationApps,
                onBack = {},
                onMirrorNewApps = {},
                onAppEnable = { _, _ -> },
            )
        }

    @Test
    fun notificationAppRules() =
        captureScreenVariants("settings_notification_rules") {
            NotificationAppsScreen(
                settings = notificationApps,
                onBack = {},
                onMirrorNewApps = {},
                onAppEnable = { _, _ -> },
                openRules = "tg",
            )
        }

    private fun photoBackup(
        name: String,
        state: PhotoBackupUiState,
        access: PhotoLibraryAccess = PhotoLibraryAccess.FULL,
    ) = captureScreenVariants(name) {
        PhotoBackupScreen(state = state, access = access, onBack = {}, onEnable = {}, onVideos = {})
    }

    @Test
    fun photoBackupOff() = photoBackup("settings_photo_backup_off", PhotoBackupUiState())

    @Test
    fun photoBackupSending() =
        photoBackup(
            "settings_photo_backup_sending",
            PhotoBackupUiState(enabled = true, videos = true, status = PhotoBackupStatus.Sending(3)),
            PhotoLibraryAccess.LIMITED,
        )

    @Test
    fun photoBackupNotSaved() =
        photoBackup(
            "settings_photo_backup_not_saved",
            PhotoBackupUiState(enabled = true, status = PhotoBackupStatus.NotSaved(4)),
        )

    @Test
    fun photoBackupUpToDate() {
        val now = Instant.parse("2026-12-29T10:00:00Z")
        val state = PhotoBackupUiState(true, false, PhotoBackupStatus.UpToDate, now.minusSeconds(600), now = now)
        photoBackup("settings_photo_backup_done", state)
    }

    private fun phoneFolders(
        name: String,
        state: PhoneFoldersUiState,
    ) = captureScreenVariants(name) {
        PhoneFoldersScreen(state = state, onBack = {}, onAdd = {}, onRemove = {}, onChanges = {})
    }

    @Test
    fun phoneFoldersNone() = phoneFolders("settings_phone_folders_none", PhoneFoldersUiState(pcTooOld = true))

    @Test
    fun phoneFolders() =
        phoneFolders(
            "settings_phone_folders",
            PhoneFoldersUiState(
                folders = listOf(PickedFolder("a", "Belgeler"), PickedFolder("b", "DCIM"), PickedFolder("c", null)),
                changes = true,
            ),
        )

    @Test
    fun problemReport() =
        captureScreenVariants("settings_report") {
            val text =
                """
                Fenpo problem report
                Written: 2026-12-29T10:00:00Z
                Fenpo: 1.0.4 (5)

                Connection
                Bluetooth: OFF
                Wi-Fi: CONNECTED
                Problem: none
                """.trimIndent()
            ProblemReportScreen(text = text, onBack = {}, onShare = {}, onCopy = {})
        }

    @Test
    fun connectionWays() =
        captureScreenVariants("settings_ways") { ConnectionWaysScreen(overVpn = true, onBack = {}, onOverVpn = {}) }

    @Test
    fun fromPc() =
        captureScreenVariants("settings_from_pc") {
            FromPcScreen(
                brightnessAllowed = true,
                silenceAllowed = false,
                onBack = {},
                onBrightness = {},
                onSilence = {},
            )
        }

    @Test
    fun openPage() =
        captureScreenVariants("settings_open_page") {
            OpenPageScreen(
                OpenPageState(allowed = true, service = false),
                onBack = {},
                onAllow = {},
                onOpenPcControl = {},
            )
        }

    private val shared =
        SharePhoneState(
            on = true,
            control = true,
            guests =
                listOf(
                    SharedWith(HostGuest("a", "Lenovo Tab P12", "aa"), connected = true),
                    SharedWith(HostGuest("b", "Pixel 9 Pro XL", "bb"), connected = false),
                ),
        )
    private val pairingCode =
        "fenpo://pair?v=1&id=5b1f6c1e-0f7a-4c6e-9d0b-2a7f1f1f9a10&name=Test&addr=192.168.1.15:41234" +
            "&fp=" + "3f".repeat(32) + "&token=" + "a7".repeat(16)

    @Test
    fun sharePhone() = captureScreenVariants("settings_share_phone") { SharePhoneScreen(shared, pairingCode, {}) }

    @Test
    fun sharePhoneOff() =
        captureScreenVariants("settings_share_phone_off") {
            SharePhoneScreen(SharePhoneState(), null, {})
        }

    @Test
    fun sharePhoneAsks() =
        captureScreenVariants("settings_share_phone_asks") {
            SharePhoneScreen(
                shared.copy(
                    guests = emptyList(),
                    service = true,
                    screenReady = true,
                    asking = "Lenovo Tab P12",
                ),
                pairingCode,
                {
                },
            )
        }

    @Test
    fun whatsNew() = captureScreenVariants("settings_news") { WhatsNewScreen(onBack = {}) }

    @Test
    fun hotspot() =
        captureScreenVariants("settings_hotspot") {
            HotspotScreen(
                state = HotspotUiState(HotspotDetails(ssid = "Buğra’nın telefonu", passphrase = "kayısı-2026")),
                onBack = {},
                onSave = { _, _ -> },
                onClear = {},
            )
        }

    private fun onATablet(
        name: String,
        chosen: Boolean,
    ) = captureScreenVariants(name, size = TABLET) {
        FenpoPanes(
            listWidth = paneListWidth(1176.dp),
            detail = if (chosen) Unit else null,
            list = {
                SettingsScreen(
                    state = state,
                    systemLanguageName = "Türkçe",
                    onThemeModeChange = {},
                    onLanguageChange = {},
                    onFeatureChange = { _, _ -> },
                    onOpenPermissions = {},
                )
            },
            content = {
                ReadableBox {
                    HotspotScreen(
                        state = HotspotUiState(HotspotDetails(ssid = "Buğra’nın telefonu", passphrase = "kayısı-2026")),
                        onBack = {},
                        onSave = { _, _ -> },
                        onClear = {},
                    )
                }
            },
        )
    }

    @Test
    fun aSettingBesideTheList() = onATablet("settings_tablet", chosen = true)

    @Test
    fun nothingChosenYet() = onATablet("settings_tablet_empty", chosen = false)
}
