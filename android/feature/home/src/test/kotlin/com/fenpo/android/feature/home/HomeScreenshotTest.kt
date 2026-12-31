package com.fenpo.android.feature.home

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.IntrinsicSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.VersionGap
import com.fenpo.android.core.connection.openitem.PcPage
import com.fenpo.android.core.connection.pcload.PcLoadState
import com.fenpo.android.core.data.settings.HomeLayout
import com.fenpo.android.core.data.settings.HomeSection
import com.fenpo.android.core.data.settings.QuickAction
import com.fenpo.android.core.data.settings.move
import com.fenpo.android.core.data.settings.show
import com.fenpo.android.core.designsystem.component.BottomBarItem
import com.fenpo.android.core.designsystem.component.FenpoBottomBar
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoRail
import com.fenpo.android.core.designsystem.component.LocalBottomBarSpace
import com.fenpo.android.core.designsystem.component.PcChoice
import com.fenpo.android.core.designsystem.component.RailSpace
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.media.MicPermissionDialog
import com.fenpo.android.core.media.MicPlace
import com.fenpo.android.core.media.PcSoundState
import com.fenpo.android.core.media.PhoneMicPhase
import com.fenpo.android.core.media.PhoneMicState
import com.fenpo.android.core.testing.TABLET
import com.fenpo.android.core.testing.TABLET_UPRIGHT
import com.fenpo.android.core.testing.captureScreenVariants
import com.fenpo.protocol.v1.MediaState
import com.fenpo.protocol.v1.PcCommand
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode
import java.time.Duration
import java.time.Instant

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class HomeScreenshotTest {
    private val now = Instant.parse("2026-10-15T15:51:00Z")

    /** The state drawn in the design ("Ana ekran"). */
    private val paired =
        HomeUiState(
            pc =
                PcCardState(
                    name = "BUGRA-PC",
                    osLabel = "Windows 11",
                    connected = true,
                    bluetooth = true,
                    wifi = true,
                ),
            phoneClipboardPreview = "Doğrulama kodun",
            pcClipboardPreview = "docker compose -f deploy.yml up -d",
            recentPhotoCount = 3,
            mirroring = MirroringSummary(appCount = 12, lastSender = "Mert", lastAt = now.minus(Duration.ofMinutes(2))),
            transfers =
                listOf(
                    TransferItem("1", "Sözleşme_v3.pdf", incoming = true, at = now.minus(Duration.ofMinutes(2))),
                    TransferItem(
                        "2",
                        "IMG_20261015_1849.jpg",
                        incoming = false,
                        at = now.minus(Duration.ofMinutes(5)),
                        folder = "Resimler",
                    ),
                ),
            now = now,
        )

    @Test
    fun homePaired() =
        captureScreenVariants("home_paired") {
            HomeScreen(state = paired, onPair = {}, onOpenNotificationSettings = {})
        }

    private val phone = PcCardState("Galaxy S10+", "Android 12", true, bluetooth = false, wifi = true, phone = true)

    @Test
    fun homeWithPhone() =
        captureScreenVariants("home_phone") {
            HomeScreen(state = paired.copy(pc = phone), onPair = {}, onOpenNotificationSettings = {})
        }

    @Test
    fun phoneTab() =
        captureScreenVariants("phone_tab") {
            PcScreen(pc = phone, onPair = {}, tab = PcTabState(screen = ScreenAccess.READY))
        }

    @Test
    fun phoneTabAway() =
        captureScreenVariants("phone_tab_away") {
            PcScreen(pc = phone.copy(connected = false, wifi = false, osLabel = null), onPair = {})
        }

    /** Pairing was left before its Bluetooth steps. */
    @Test
    fun homeUnfinishedPairing() =
        captureScreenVariants("home_unfinished_pairing") {
            HomeScreen(
                state = paired.copy(pc = paired.pc?.copy(bluetooth = false, pairingUnfinished = true)),
                onPair = {},
                onOpenNotificationSettings = {},
            )
        }

    private val pcs =
        listOf(PcChoice("a", "BUGRA-PC", inUse = true), PcChoice("b", "BUGRA-LAPTOP", inUse = false))

    @Test
    fun homeSeveralPcs() =
        captureScreenVariants("home_several_pcs") {
            HomeScreen(state = paired.copy(pcs = pcs), onPair = {}, onOpenNotificationSettings = {})
        }

    @Test
    fun pcMenu() =
        captureScreenVariants("home_pc_menu") {
            Surface(modifier = Modifier.padding(16.dp), shape = MaterialTheme.shapes.small) {
                Column(Modifier.width(IntrinsicSize.Max)) { PcMenuItems(pcs, onClose = {}, onUse = {}, onAdd = {}) }
            }
        }

    private val tabs =
        listOf(
            BottomBarItem(FenpoIcons.House, "Fenpo"),
            BottomBarItem(FenpoIcons.Arrows, "Aktarımlar"),
            BottomBarItem(FenpoIcons.Pc, "PC"),
            BottomBarItem(FenpoIcons.Gear, "Ayarlar"),
        )

    /** The tab at [selected] as the app shows it in a wide window. */
    @Composable
    private fun BoxScope.BesideTheRail(
        selected: Int,
        content: @Composable () -> Unit,
    ) {
        Box(Modifier.padding(start = RailSpace)) { content() }
        FenpoRail(
            items = tabs,
            selected = selected,
            onSelect = {},
            modifier = Modifier.align(Alignment.CenterStart).padding(start = 12.dp),
        )
    }

    @Test
    fun homeOnATablet() =
        captureScreenVariants("home_tablet", size = TABLET) {
            BesideTheRail(0) { HomeScreen(state = paired, onPair = {}, onOpenNotificationSettings = {}) }
        }

    @Test
    fun homeOnATabletHeldUpright() =
        captureScreenVariants("home_tablet_upright", size = TABLET_UPRIGHT) {
            BesideTheRail(0) { HomeScreen(state = paired, onPair = {}, onOpenNotificationSettings = {}) }
        }

    /** Nothing for a second column. */
    @Test
    fun notPairedOnATablet() =
        captureScreenVariants("home_tablet_not_paired", size = TABLET) {
            BesideTheRail(
                0,
            ) { HomeScreen(state = HomeUiState(now = now), onPair = {}, onOpenNotificationSettings = {}) }
        }

    @Test
    fun pcTabOnATablet() =
        captureScreenVariants("pc_tab_tablet", size = TABLET) {
            BesideTheRail(2) {
                PcScreen(
                    pc = paired.pc,
                    onPair = {},
                    tab =
                        PcTabState(
                            screen = ScreenAccess.READY,
                            sound = PcSoundState.OFF,
                            notes = true,
                            pad = true,
                            extra = true,
                        ),
                )
            }
        }

    /** As in the app: the floating bar over the end of the page, which can be scrolled above it. */
    @Test
    fun homeWithBar() =
        captureScreenVariants("home_with_bar") {
            CompositionLocalProvider(LocalBottomBarSpace provides 82.dp) {
                HomeScreen(state = paired, onPair = {}, onOpenNotificationSettings = {})
            }
            FenpoBottomBar(
                items = tabs,
                selected = 0,
                onSelect = {},
                modifier = Modifier.align(Alignment.BottomCenter).padding(horizontal = 16.dp, vertical = 12.dp),
            )
        }

    /** Transfers first, a shortcut and the notification row hidden. */
    private val arranged =
        HomeLayout(
            sections =
                HomeLayout()
                    .sections
                    .move(HomeSection.RECENT_TRANSFERS, up = true)
                    .move(HomeSection.RECENT_TRANSFERS, up = true)
                    .show(HomeSection.NOTIFICATIONS, false),
            actions =
                HomeLayout()
                    .actions
                    .move(
                        QuickAction.CAMERA,
                        up = true,
                    ).show(QuickAction.PASTE_FROM_PC, false),
        )

    @Test
    fun homeArranged() =
        captureScreenVariants("home_arranged") {
            HomeScreen(state = paired.copy(layout = arranged), onPair = {}, onOpenNotificationSettings = {})
        }

    @Test
    fun homeLayout() =
        captureScreenVariants("home_layout") {
            HomeLayoutScreen(layout = arranged, onBack = {}, onChange = {})
        }

    @Test
    @Config(qualifiers = "w320dp", fontScale = 1.3f)
    fun homeLayoutSmall() =
        captureScreenVariants("home_layout_small") {
            HomeLayoutScreen(layout = arranged, onBack = {}, onChange = {})
        }

    @Test
    fun homeLayoutWithoutShortcuts() =
        captureScreenVariants("home_layout_no_shortcuts") {
            val layout = HomeLayout().run { copy(sections = sections.show(HomeSection.QUICK_ACTIONS, false)) }
            HomeLayoutScreen(layout = layout, onBack = {}, onChange = {})
        }

    @Test
    fun homePaused() =
        captureScreenVariants("home_disconnected") {
            HomeScreen(
                state =
                    HomeUiState(
                        pc =
                            PcCardState(
                                name = "BUGRA-PC",
                                osLabel = null,
                                connected = false,
                                bluetooth = false,
                                wifi = false,
                                paused = true,
                            ),
                        now = now,
                    ),
                onPair = {},
                onOpenNotificationSettings = {},
            )
        }

    private val shutDown = PcCommand(id = "2", name = "Bilgisayarı kapat", confirm = true, icon = "power", color = 1)

    @Test
    fun commands() =
        captureScreenVariants("commands") {
            val list =
                listOf(
                    PcCommand(id = "1", name = "Yedekle"),
                    shutDown,
                    PcCommand(id = "3", name = "Işıkları aç", icon = "light", color = 8),
                    PcCommand(id = "4", name = "Çalışma müziği", icon = "music", color = 6),
                    PcCommand(id = "5", name = "Proje klasörü", icon = "folder", color = 4),
                    PcCommand(id = "6", name = "Toplantı için mikrofonu kapat ve başlat", icon = "mic", color = 2),
                    PcCommand(id = "7", name = "Derle", icon = "code", color = 5),
                    PcCommand(id = "8", name = "Oyun modu", icon = "game", color = 3),
                    PcCommand(id = "9", name = "Uyku", icon = "moon", color = 7),
                )
            PcCommandsScreen(state = PcCommandsUiState.Ready(list), onBack = {}, onRun = {})
        }

    @Test
    fun commandThatAsks() =
        captureScreenVariants("commands_confirm") {
            val state = PcCommandsUiState.Ready(listOf(shutDown))
            PcCommandsScreen(state = state, onBack = {}, onRun = {}, asked = shutDown)
        }

    @Test
    fun commandsNone() =
        captureScreenVariants("commands_empty") {
            PcCommandsScreen(state = PcCommandsUiState.Ready(emptyList()), onBack = {}, onRun = {})
        }

    @Test
    fun commandsOnAnOldPc() =
        captureScreenVariants("commands_pc_too_old") {
            PcCommandsScreen(state = PcCommandsUiState.PcTooOld, onBack = {}, onRun = {})
        }

    @Test
    fun pcTab() =
        captureScreenVariants("pc_tab") {
            PcScreen(
                pc = paired.pc,
                onPair = {},
                tab =
                    PcTabState(
                        media =
                            MediaState(
                                active = true,
                                app_name = "Spotify",
                                title = "Bir Derdim Var",
                                artist = "mor ve ötesi",
                                playing = true,
                                can_next = true,
                                can_previous = true,
                                volume_percent = 40,
                            ),
                        sound = PcSoundState.PLAYING,
                        screen = ScreenAccess.READY,
                        notes = true,
                        pad = true,
                    ),
            )
        }

    @Test
    fun pcTabWithAPage() =
        captureScreenVariants("pc_tab_page") {
            PcScreen(
                pc = paired.pc,
                onPair = {},
                tab = PcTabState(screen = ScreenAccess.READY, sound = PcSoundState.OFF),
                page =
                    PcPage(
                        url = "https://www.youtube.com/watch?v=abc&t=247s",
                        title = "Kapadokya’da bir gün: vadiler, peribacaları ve balonlar - YouTube",
                        app = "Chrome",
                        positionMs = 247_000,
                    ),
            )
        }

    /** The PC does not allow remote control yet. */
    @Test
    fun pcTabAsksForTheScreen() =
        captureScreenVariants("pc_tab_ask_screen") {
            PcScreen(
                pc = paired.pc,
                onPair = {},
                tab = PcTabState(screen = ScreenAccess.ASK, sound = PcSoundState.OFF),
            )
        }

    /** What else the newest PC offers, down to the end of the tab. */
    @Test
    @Config(qualifiers = "w412dp-h1500dp-xhdpi")
    fun pcTabWithEverything() =
        captureScreenVariants("pc_tab_everything") {
            PcScreen(
                pc = paired.pc,
                onPair = {},
                tab =
                    PcTabState(
                        sound = PcSoundState.OFF,
                        screen = ScreenAccess.READY,
                        extra = true,
                        notes = true,
                        pad = true,
                        mic = PhoneMicState(),
                    ),
            )
        }

    @Test
    fun phoneMic() =
        captureScreenVariants("phone_mic") {
            val on = PhoneMicState(PhoneMicPhase.ON, place = MicPlace("CABLE Output (VB-Audio Virtual Cable)"))
            Column(Modifier.padding(16.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
                listOf(
                    on,
                    on.copy(muted = true, place = MicPlace(null)),
                    PhoneMicState(PhoneMicPhase.NOT_ALLOWED),
                ).forEach { mic ->
                    FenpoCard { PhoneMicRow(mic, raw = false, { if (mic.muted) 0f else 0.6f }, PhoneMicActions()) }
                }
            }
        }

    @Test
    fun micPermission() = captureScreenVariants("mic_permission") { MicPermissionDialog(onAccept = {}, onDecline = {}) }

    @Test
    fun pcLoad() =
        captureScreenVariants("pc_load") {
            val gigabyte = 1024L * 1024 * 1024
            val load =
                PcLoadState(
                    processorPercent = 23,
                    memoryUsed = gigabyte * 94 / 10,
                    memoryTotal = gigabyte * 16,
                    drives =
                        listOf(
                            PcLoadState.Drive("C:", free = 18 * gigabyte, total = 476 * gigabyte),
                            PcLoadState.Drive("D:", free = 1331 * gigabyte, total = 1863 * gigabyte),
                        ),
                    batteryPercent = 80,
                    charging = true,
                    uptimeMinutes = 60 * 27 + 12,
                )
            Column(modifier = Modifier.padding(16.dp)) {
                PcLoadCard(load)
                Text(uptimeText(load.uptimeMinutes))
            }
        }

    @Test
    fun pcTabWithAnOlderPc() =
        captureScreenVariants("pc_tab_older_pc") {
            PcScreen(pc = paired.pc?.copy(versionGap = VersionGap.PC_OLDER), onPair = {})
        }

    @Test
    fun homeAfterAnUpdate() =
        captureScreenVariants("home_news") {
            HomeScreen(state = paired.copy(hasNews = true), onPair = {}, onOpenNotificationSettings = {})
        }

    @Test
    fun homeNotPaired() =
        captureScreenVariants("home_not_paired") {
            HomeScreen(state = HomeUiState(now = now), onPair = {}, onOpenNotificationSettings = {})
        }

    @Test
    fun homeAway() =
        captureScreenVariants("home_away") {
            HomeScreen(
                state =
                    HomeUiState(
                        pc =
                            PcCardState(
                                name = "BUGRA-PC",
                                osLabel = null,
                                connected = false,
                                bluetooth = false,
                                wifi = false,
                                searching = true,
                                canWake = true,
                            ),
                        missingPermissions = 2,
                        now = now,
                    ),
                onPair = {},
                onOpenNotificationSettings = {},
            )
        }
}
