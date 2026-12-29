package com.fenpo.android.navigation

import android.content.Context
import android.content.Intent
import android.provider.Settings
import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.lifecycle.viewmodel.navigation3.rememberViewModelStoreNavEntryDecorator
import androidx.navigation3.runtime.NavBackStack
import androidx.navigation3.runtime.NavKey
import androidx.navigation3.runtime.entryProvider
import androidx.navigation3.runtime.rememberNavBackStack
import androidx.navigation3.runtime.rememberSaveableStateHolderNavEntryDecorator
import androidx.navigation3.ui.NavDisplay
import com.fenpo.android.R
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.feature.camera.CameraActivity
import com.fenpo.android.feature.home.HomeKey
import com.fenpo.android.feature.home.HomeLayoutKey
import com.fenpo.android.feature.home.HomeLayoutRoute
import com.fenpo.android.feature.home.HomeRoute
import com.fenpo.android.feature.home.PcCommandsKey
import com.fenpo.android.feature.home.PcCommandsRoute
import com.fenpo.android.feature.home.PcKey
import com.fenpo.android.feature.home.PcRoute
import com.fenpo.android.feature.mirror.ControlDisclosureDialog
import com.fenpo.android.feature.mirror.MirrorControlDisclosureActivity
import com.fenpo.android.feature.pairing.PairingStepsKey
import com.fenpo.android.feature.pairing.PairingStepsRoute
import com.fenpo.android.feature.pairing.PermissionsKey
import com.fenpo.android.feature.pairing.PermissionsRoute
import com.fenpo.android.feature.pairing.ScannerKey
import com.fenpo.android.feature.pairing.ScannerRoute
import com.fenpo.android.feature.remote.PresenterKey
import com.fenpo.android.feature.remote.PresenterRoute
import com.fenpo.android.feature.remote.TouchpadKey
import com.fenpo.android.feature.remote.TouchpadRoute
import com.fenpo.android.feature.settings.HotspotKey
import com.fenpo.android.feature.settings.HotspotRoute
import com.fenpo.android.feature.settings.NotificationAppsKey
import com.fenpo.android.feature.settings.NotificationAppsRoute
import com.fenpo.android.feature.settings.PhoneFoldersKey
import com.fenpo.android.feature.settings.PhoneFoldersRoute
import com.fenpo.android.feature.settings.PhotoBackupKey
import com.fenpo.android.feature.settings.PhotoBackupRoute
import com.fenpo.android.feature.settings.ProblemReportKey
import com.fenpo.android.feature.settings.ProblemReportRoute
import com.fenpo.android.feature.settings.SettingsKey
import com.fenpo.android.feature.settings.SettingsRoute
import com.fenpo.android.feature.settings.WhatsNewKey
import com.fenpo.android.feature.settings.WhatsNewRoute
import com.fenpo.android.feature.transfers.TransferDetailKey
import com.fenpo.android.feature.transfers.TransferDetailRoute
import com.fenpo.android.feature.transfers.TransfersKey
import com.fenpo.android.feature.transfers.TransfersRoute

/** A tab of the bottom navigation bar (design: Fenpo, Aktarımlar, PC, Ayarlar). */
private data class TopLevelDestination(
    val key: NavKey,
    @param:DrawableRes val icon: Int,
    @param:StringRes val label: Int,
)

private val topLevelDestinations =
    listOf(
        TopLevelDestination(HomeKey, FenpoIcons.House, R.string.nav_home),
        TopLevelDestination(TransfersKey, FenpoIcons.Arrows, R.string.nav_transfers),
        TopLevelDestination(PcKey, FenpoIcons.Pc, R.string.nav_pc),
        TopLevelDestination(SettingsKey, FenpoIcons.Gear, R.string.nav_settings),
    )

/**
 * App shell: four tabs with a Material 3 navigation bar and full-screen pushed screens (scanner,
 * permissions). Home is always at the bottom of the back stack, so Back from any tab returns to it.
 */
@Composable
fun FenpoApp(modifier: Modifier = Modifier) {
    val backStack = rememberNavBackStack(HomeKey)
    val context = LocalContext.current
    val current = backStack.lastOrNull()
    val showNavigationBar = topLevelDestinations.any { it.key == current }
    val pop: () -> Unit = { if (backStack.size > 1) backStack.removeAt(backStack.lastIndex) }

    // Google Play wants the accessibility disclosure in the app's normal flow, not only behind Settings (rejected on
    // 22 and 25 October), so it is shown once when Fenpo first opens; Settings › Control from the PC shows it again.
    val prefs = remember(context) { context.getSharedPreferences(DISCLOSURE_PREFS, Context.MODE_PRIVATE) }
    var showDisclosure by rememberSaveable { mutableStateOf(!prefs.getBoolean(DISCLOSURE_SHOWN, false)) }
    if (showDisclosure) {
        val done = {
            prefs.edit().putBoolean(DISCLOSURE_SHOWN, true).apply()
            showDisclosure = false
        }
        ControlDisclosureDialog(
            onAccept = {
                done()
                context.startActivity(Intent(Settings.ACTION_ACCESSIBILITY_SETTINGS))
            },
            onDecline = done,
        )
    }

    Scaffold(
        modifier = modifier,
        containerColor = MaterialTheme.colorScheme.surface,
        contentWindowInsets = WindowInsets(0),
        bottomBar = {
            if (showNavigationBar) {
                FenpoNavigationBar(selected = current, onSelect = { backStack.selectTab(it) })
            }
        },
    ) { padding ->
        NavDisplay(
            backStack = backStack,
            onBack = pop,
            modifier = Modifier.padding(padding),
            entryDecorators =
                listOf(
                    rememberSaveableStateHolderNavEntryDecorator(),
                    rememberViewModelStoreNavEntryDecorator(),
                ),
            entryProvider =
                entryProvider {
                    entry<HomeKey> {
                        Inset {
                            HomeRoute(
                                onPair = { backStack.add(ScannerKey) },
                                onOpenNotificationSettings = { backStack.add(NotificationAppsKey) },
                                onOpenCamera = { context.startActivity(CameraActivity.intent(context)) },
                                onOpenTransfer = { backStack.add(TransferDetailKey(it)) },
                                onOpenPermissions = { backStack.add(PermissionsKey) },
                                onOpenNews = { backStack.add(WhatsNewKey) },
                            )
                        }
                    }
                    entry<TransfersKey> {
                        Inset {
                            TransfersRoute(
                                onOpenTransfer = { backStack.add(TransferDetailKey(it)) },
                            )
                        }
                    }
                    entry<TransferDetailKey> { key ->
                        Inset(bottom = true) { TransferDetailRoute(id = key.id, onBack = pop) }
                    }
                    entry<PcKey> {
                        Inset {
                            PcRoute(
                                onPair = { backStack.add(ScannerKey) },
                                onOpenTouchpad = { backStack.add(TouchpadKey) },
                                onOpenPresenter = { backStack.add(PresenterKey) },
                                onOpenPermissions = { backStack.add(PermissionsKey) },
                                onOpenCommands = { backStack.add(PcCommandsKey) },
                            )
                        }
                    }
                    entry<PcCommandsKey> { Inset(bottom = true) { PcCommandsRoute(onBack = pop) } }
                    entry<TouchpadKey> { Inset(bottom = true) { TouchpadRoute(onBack = pop) } }
                    entry<PresenterKey> { Inset(bottom = true) { PresenterRoute(onBack = pop) } }
                    entry<SettingsKey> {
                        Inset {
                            SettingsRoute(
                                onOpenPermissions = { backStack.add(PermissionsKey) },
                                onOpenNotificationApps = { backStack.add(NotificationAppsKey) },
                                onOpenHomeLayout = { backStack.add(HomeLayoutKey) },
                                onOpenHotspot = { backStack.add(HotspotKey) },
                                onOpenPhotoBackup = { backStack.add(PhotoBackupKey) },
                                onOpenPhoneFolders = { backStack.add(PhoneFoldersKey) },
                                onOpenReport = { backStack.add(ProblemReportKey) },
                                onOpenNews = { backStack.add(WhatsNewKey) },
                                onOpenPcControl = {
                                    context.startActivity(
                                        MirrorControlDisclosureActivity.intent(context),
                                    )
                                },
                            )
                        }
                    }
                    entry<HomeLayoutKey> { Inset(bottom = true) { HomeLayoutRoute(onBack = pop) } }
                    entry<NotificationAppsKey> { Inset(bottom = true) { NotificationAppsRoute(onBack = pop) } }
                    entry<PhoneFoldersKey> { Inset(bottom = true) { PhoneFoldersRoute(onBack = pop) } }
                    entry<PhotoBackupKey> { Inset(bottom = true) { PhotoBackupRoute(onBack = pop) } }
                    entry<ProblemReportKey> { Inset(bottom = true) { ProblemReportRoute(onBack = pop) } }
                    entry<WhatsNewKey> { Inset(bottom = true) { WhatsNewRoute(onBack = pop) } }
                    entry<HotspotKey> { Inset(bottom = true) { HotspotRoute(onBack = pop) } }
                    entry<ScannerKey> {
                        ScannerRoute(
                            onBack = pop,
                            onCode = { code -> backStack.replaceTop(PairingStepsKey(code)) },
                        )
                    }
                    entry<PairingStepsKey> { key ->
                        Inset(bottom = true) {
                            PairingStepsRoute(
                                code = key.code,
                                onBack = pop,
                                onRescan = { backStack.replaceTop(ScannerKey) },
                                onOpenPermissions = { backStack.replaceTop(PermissionsKey) },
                                onDone = { backStack.selectTab(HomeKey) },
                            )
                        }
                    }
                    entry<PermissionsKey> { Inset(bottom = true) { PermissionsRoute(onBack = pop) } }
                },
        )
    }
}

@Composable
private fun FenpoNavigationBar(
    selected: NavKey?,
    onSelect: (NavKey) -> Unit,
) {
    NavigationBar(containerColor = MaterialTheme.colorScheme.surfaceContainer) {
        topLevelDestinations.forEach { destination ->
            NavigationBarItem(
                selected = destination.key == selected,
                onClick = { onSelect(destination.key) },
                icon = { Icon(painterResource(destination.icon), contentDescription = null) },
                label = { Text(stringResource(destination.label)) },
            )
        }
    }
}

/** Keeps a screen below the status bar (and above the gesture bar when there is no navigation bar). */
@Composable
private fun Inset(
    bottom: Boolean = false,
    content: @Composable () -> Unit,
) {
    val base = Modifier.fillMaxSize().statusBarsPadding()
    Box(if (bottom) base.navigationBarsPadding() else base) { content() }
}

private const val DISCLOSURE_PREFS = "fenpo_disclosures"
private const val DISCLOSURE_SHOWN = "pc_control_disclosure_shown"

/** Switches tabs: Home stays at the root, the chosen tab goes on top of it. */
private fun NavBackStack<NavKey>.selectTab(key: NavKey) {
    clear()
    add(HomeKey)
    if (key != HomeKey) add(key)
}

/** Replaces the top screen, so Back skips it (scanner → steps → permissions). */
private fun NavBackStack<NavKey>.replaceTop(key: NavKey) {
    if (size > 1) removeAt(lastIndex)
    add(key)
}
