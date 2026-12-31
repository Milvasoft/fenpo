package com.fenpo.android.navigation

import android.content.Context
import android.content.Intent
import android.provider.Settings
import androidx.annotation.DrawableRes
import androidx.annotation.StringRes
import androidx.compose.animation.AnimatedContentTransitionScope
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.ContentTransform
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.dp
import androidx.lifecycle.viewmodel.navigation3.rememberViewModelStoreNavEntryDecorator
import androidx.navigation3.runtime.NavBackStack
import androidx.navigation3.runtime.NavKey
import androidx.navigation3.runtime.entryProvider
import androidx.navigation3.runtime.rememberNavBackStack
import androidx.navigation3.runtime.rememberSaveableStateHolderNavEntryDecorator
import androidx.navigation3.scene.Scene
import androidx.navigation3.scene.SinglePaneSceneStrategy
import androidx.navigation3.ui.NavDisplay
import com.fenpo.android.R
import com.fenpo.android.core.designsystem.component.BottomBarItem
import com.fenpo.android.core.designsystem.component.FenpoBackdrop
import com.fenpo.android.core.designsystem.component.FenpoBottomBar
import com.fenpo.android.core.designsystem.component.FenpoEasing
import com.fenpo.android.core.designsystem.component.FenpoRail
import com.fenpo.android.core.designsystem.component.LocalBottomBarSpace
import com.fenpo.android.core.designsystem.component.PanesFrom
import com.fenpo.android.core.designsystem.component.RailFrom
import com.fenpo.android.core.designsystem.component.RailSpace
import com.fenpo.android.core.designsystem.component.ReadableBox
import com.fenpo.android.core.designsystem.component.ReadableWidth
import com.fenpo.android.core.designsystem.component.StaggeredEntrance
import com.fenpo.android.core.designsystem.component.paneListWidth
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
import com.fenpo.android.feature.mirror.host.SharedScreenActivity
import com.fenpo.android.feature.notes.NotesKey
import com.fenpo.android.feature.notes.NotesRoute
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
import com.fenpo.android.feature.remote.pad.PadActivity
import com.fenpo.android.feature.remote.pcscreen.PcScreenActivity
import com.fenpo.android.feature.settings.ConnectionWaysKey
import com.fenpo.android.feature.settings.ConnectionWaysRoute
import com.fenpo.android.feature.settings.FromPcKey
import com.fenpo.android.feature.settings.FromPcRoute
import com.fenpo.android.feature.settings.HotspotKey
import com.fenpo.android.feature.settings.HotspotRoute
import com.fenpo.android.feature.settings.NotificationAppsKey
import com.fenpo.android.feature.settings.NotificationAppsRoute
import com.fenpo.android.feature.settings.OpenPageKey
import com.fenpo.android.feature.settings.OpenPageRoute
import com.fenpo.android.feature.settings.PhoneFoldersKey
import com.fenpo.android.feature.settings.PhoneFoldersRoute
import com.fenpo.android.feature.settings.PhotoBackupKey
import com.fenpo.android.feature.settings.PhotoBackupRoute
import com.fenpo.android.feature.settings.ProblemReportKey
import com.fenpo.android.feature.settings.ProblemReportRoute
import com.fenpo.android.feature.settings.SettingsKey
import com.fenpo.android.feature.settings.SettingsRoute
import com.fenpo.android.feature.settings.SharePhoneKey
import com.fenpo.android.feature.settings.SharePhoneRoute
import com.fenpo.android.feature.settings.WhatsNewKey
import com.fenpo.android.feature.settings.WhatsNewRoute
import com.fenpo.android.feature.transfers.TransferDetailKey
import com.fenpo.android.feature.transfers.TransferDetailRoute
import com.fenpo.android.feature.transfers.TransfersKey
import com.fenpo.android.feature.transfers.TransfersRoute
import com.fenpo.android.feature.transfers.photos.SendPhotosKey
import com.fenpo.android.feature.transfers.photos.SendPhotosRoute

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
 * App shell: four tabs under a floating bar and full-screen pushed screens (scanner, permissions). In a wide window
 * the tabs are at the side, and Settings and Transfers have what they open beside them. Home is always at the bottom
 * of the back stack, so Back from any tab returns to it.
 */
@Composable
fun FenpoApp(modifier: Modifier = Modifier) {
    val backStack = rememberNavBackStack(HomeKey)
    val context = LocalContext.current
    val current = backStack.lastOrNull()
    val density = LocalDensity.current
    val window =
        with(density) {
            LocalWindowInfo.current.containerSize.width
                .toDp()
        }
    val rail = window >= RailFrom
    val panes = window >= PanesFrom
    // With a detail beside it the list is still the tab that is shown.
    val list = backStack.getOrNull(backStack.lastIndex - 1).takeIf { panes && it in listKeys && current.isDetail() }
    val tab = topLevelDestinations.indexOfFirst { it.key == (list ?: current) }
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

    var barHeight by remember { mutableStateOf(0.dp) }
    // Leaving a tab throws its state away, so which ones have come in already is kept here, a bit for each.
    var playedTabs by rememberSaveable { mutableIntStateOf(0) }
    val tabInset: @Composable (NavKey, @Composable () -> Unit) -> Unit = { key, content ->
        val bit = 1 shl topLevelDestinations.indexOfFirst { it.key == key }
        TabInset(
            barHeight = barHeight,
            rail = rail,
            // Home and PC make columns of their own.
            readable = key in listKeys,
            played = playedTabs and bit != 0,
            onPlay = { playedTabs = playedTabs or bit },
            content = content,
        )
    }
    FenpoBackdrop(modifier) {
        NavDisplay(
            backStack = backStack,
            onBack = pop,
            modifier = Modifier.fillMaxSize(),
            sceneStrategies =
                remember(window) {
                    if (window < PanesFrom) emptyList() else listOf(PanesStrategy(RailSpace + paneListWidth(window)))
                } + SinglePaneSceneStrategy(),
            transitionSpec = { if (betweenTabs()) fadeThrough() else forward() },
            popTransitionSpec = { if (betweenTabs()) fadeThrough() else back() },
            predictivePopTransitionSpec = { if (betweenTabs()) fadeThrough() else back() },
            entryDecorators =
                listOf(
                    rememberSaveableStateHolderNavEntryDecorator(),
                    rememberViewModelStoreNavEntryDecorator(),
                ),
            entryProvider =
                entryProvider {
                    entry<HomeKey>(metadata = TAB) {
                        tabInset(HomeKey) {
                            HomeRoute(
                                onPair = { backStack.add(ScannerKey) },
                                onFinishPairing = { backStack.add(PairingStepsKey()) },
                                onOpenNotificationSettings = { backStack.add(NotificationAppsKey) },
                                onOpenCamera = { context.startActivity(CameraActivity.intent(context)) },
                                onOpenPhotos = { backStack.add(SendPhotosKey) },
                                onOpenTransfer = { backStack.add(TransferDetailKey(it)) },
                                onOpenPermissions = { backStack.add(PermissionsKey) },
                                onOpenNews = { backStack.add(WhatsNewKey) },
                            )
                        }
                    }
                    entry<SendPhotosKey> { Inset(readable = false) { SendPhotosRoute(onBack = pop) } }
                    entry<TransfersKey>(metadata = TAB + LIST_PANE) {
                        tabInset(TransfersKey) {
                            TransfersRoute(
                                onOpenTransfer = { backStack.openFrom(TransfersKey, TransferDetailKey(it)) },
                            )
                        }
                    }
                    entry<TransferDetailKey>(metadata = DETAIL_PANE) { key ->
                        Inset { TransferDetailRoute(id = key.id, onBack = pop) }
                    }
                    entry<PcKey>(metadata = TAB) {
                        tabInset(PcKey) {
                            PcRoute(
                                onPair = { backStack.add(ScannerKey) },
                                onFinishPairing = { backStack.add(PairingStepsKey()) },
                                onOpenTouchpad = { backStack.add(TouchpadKey) },
                                onOpenPcScreen = { phone ->
                                    context.startActivity(PcScreenActivity.intent(context, phone = phone))
                                },
                                onOpenSecondScreen = {
                                    context.startActivity(PcScreenActivity.intent(context, second = true))
                                },
                                onOpenPresenter = { backStack.add(PresenterKey) },
                                onOpenPad = { context.startActivity(PadActivity.intent(context)) },
                                onOpenPermissions = { backStack.add(PermissionsKey) },
                                onOpenCommands = { backStack.add(PcCommandsKey) },
                                onOpenNotes = { backStack.add(NotesKey) },
                            )
                        }
                    }
                    entry<PcCommandsKey> { Inset { PcCommandsRoute(onBack = pop) } }
                    entry<NotesKey> { Inset { NotesRoute(onBack = pop) } }
                    entry<TouchpadKey> { Inset(readable = false) { TouchpadRoute(onBack = pop) } }
                    entry<PresenterKey> { Inset { PresenterRoute(onBack = pop) } }
                    entry<SettingsKey>(metadata = TAB + LIST_PANE) {
                        tabInset(SettingsKey) {
                            SettingsRoute(
                                onOpenPermissions = { backStack.openFrom(SettingsKey, PermissionsKey) },
                                onOpenNotificationApps = { backStack.openFrom(SettingsKey, NotificationAppsKey) },
                                onOpenHomeLayout = { backStack.openFrom(SettingsKey, HomeLayoutKey) },
                                onAddPc = { backStack.add(ScannerKey) },
                                onOpenHotspot = { backStack.openFrom(SettingsKey, HotspotKey) },
                                onOpenPhotoBackup = { backStack.openFrom(SettingsKey, PhotoBackupKey) },
                                onOpenPhoneFolders = { backStack.openFrom(SettingsKey, PhoneFoldersKey) },
                                onOpenReport = { backStack.openFrom(SettingsKey, ProblemReportKey) },
                                onOpenNews = { backStack.openFrom(SettingsKey, WhatsNewKey) },
                                onOpenConnectionWays = { backStack.openFrom(SettingsKey, ConnectionWaysKey) },
                                onOpenFromPc = { backStack.openFrom(SettingsKey, FromPcKey) },
                                onOpenSharePhone = { backStack.openFrom(SettingsKey, SharePhoneKey) },
                                onOpenPage = { backStack.openFrom(SettingsKey, OpenPageKey) },
                                onOpenPcControl = {
                                    context.startActivity(
                                        MirrorControlDisclosureActivity.intent(context),
                                    )
                                },
                            )
                        }
                    }
                    entry<HomeLayoutKey>(metadata = DETAIL_PANE) { Inset { HomeLayoutRoute(onBack = pop) } }
                    entry<NotificationAppsKey>(metadata = DETAIL_PANE) { Inset { NotificationAppsRoute(onBack = pop) } }
                    entry<PhoneFoldersKey>(metadata = DETAIL_PANE) { Inset { PhoneFoldersRoute(onBack = pop) } }
                    entry<PhotoBackupKey>(metadata = DETAIL_PANE) { Inset { PhotoBackupRoute(onBack = pop) } }
                    entry<ProblemReportKey>(metadata = DETAIL_PANE) { Inset { ProblemReportRoute(onBack = pop) } }
                    entry<WhatsNewKey>(metadata = DETAIL_PANE) { Inset { WhatsNewRoute(onBack = pop) } }
                    entry<ConnectionWaysKey>(metadata = DETAIL_PANE) { Inset { ConnectionWaysRoute(onBack = pop) } }
                    entry<FromPcKey>(metadata = DETAIL_PANE) { Inset { FromPcRoute(onBack = pop) } }
                    entry<SharePhoneKey>(metadata = DETAIL_PANE) {
                        Inset {
                            SharePhoneRoute(
                                onBack = pop,
                                onOpenControl = {
                                    context.startActivity(
                                        MirrorControlDisclosureActivity.intent(context),
                                    )
                                },
                                onAllowScreen = { context.startActivity(SharedScreenActivity.intent(context)) },
                            )
                        }
                    }
                    entry<OpenPageKey>(metadata = DETAIL_PANE) {
                        Inset {
                            OpenPageRoute(
                                onBack = pop,
                                onOpenPcControl = {
                                    context.startActivity(
                                        MirrorControlDisclosureActivity.intent(context),
                                    )
                                },
                            )
                        }
                    }
                    entry<HotspotKey>(metadata = DETAIL_PANE) { Inset { HotspotRoute(onBack = pop) } }
                    entry<ScannerKey> {
                        ScannerRoute(
                            onBack = pop,
                            onCode = { code -> backStack.replaceTop(PairingStepsKey(code)) },
                        )
                    }
                    entry<PairingStepsKey> { key ->
                        Inset {
                            PairingStepsRoute(
                                code = key.code,
                                onBack = pop,
                                onRescan = { backStack.replaceTop(ScannerKey) },
                                onOpenPermissions = { backStack.replaceTop(PermissionsKey) },
                                onDone = { backStack.selectTab(HomeKey) },
                            )
                        }
                    }
                    entry<PermissionsKey>(metadata = DETAIL_PANE) { Inset { PermissionsRoute(onBack = pop) } }
                },
        )
        // The bar keeps its last highlight while it slides away under a pushed screen.
        var lastTab by remember { mutableIntStateOf(0) }
        SideEffect { if (tab >= 0) lastTab = tab }
        val items = topLevelDestinations.map { BottomBarItem(it.icon, stringResource(it.label)) }
        val shown = if (tab >= 0) tab else lastTab
        val onSelect: (Int) -> Unit = { backStack.selectTab(topLevelDestinations[it].key) }
        AnimatedVisibility(
            visible = tab >= 0 && !rail,
            modifier = Modifier.align(Alignment.BottomCenter),
            enter = slideInVertically { it } + fadeIn(),
            exit = slideOutVertically { it } + fadeOut(),
        ) {
            FenpoBottomBar(
                items = items,
                selected = shown,
                onSelect = onSelect,
                modifier =
                    Modifier
                        .onSizeChanged { barHeight = with(density) { it.height.toDp() } }
                        .navigationBarsPadding()
                        .padding(start = 16.dp, end = 16.dp, bottom = 12.dp),
            )
        }
        AnimatedVisibility(
            visible = tab >= 0 && rail,
            modifier = Modifier.align(Alignment.CenterStart),
            enter = slideInHorizontally { -it } + fadeIn(),
            exit = slideOutHorizontally { -it } + fadeOut(),
        ) {
            FenpoRail(
                items = items,
                selected = shown,
                onSelect = onSelect,
                modifier = Modifier.safeDrawingPadding().padding(start = 12.dp),
            )
        }
    }
}

/** Below the status bar; the content passes under the floating bar and ends above it, or begins beside the rail. */
@Composable
private fun TabInset(
    barHeight: Dp,
    rail: Boolean,
    readable: Boolean,
    played: Boolean,
    onPlay: () -> Unit,
    content: @Composable () -> Unit,
) {
    val below = if (rail) WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding() else barHeight
    val beside = if (rail) Modifier.sideInsets().padding(start = RailSpace) else Modifier
    CompositionLocalProvider(LocalBottomBarSpace provides below) {
        StaggeredEntrance(played, onPlay) {
            Box(Modifier.fillMaxSize().statusBarsPadding().then(beside)) {
                ReadableBox(max = if (readable) ReadableWidth else Dp.Infinity) { content() }
            }
        }
    }
}

/** Keeps a pushed screen below the status bar and above the gesture bar, and its rows at a width that reads well. */
@Composable
private fun Inset(
    readable: Boolean = true,
    content: @Composable () -> Unit,
) {
    Box(
        Modifier
            .fillMaxSize()
            .statusBarsPadding()
            .navigationBarsPadding()
            .sideInsets(),
    ) {
        ReadableBox(max = if (readable) ReadableWidth else Dp.Infinity) { content() }
    }
}

/** Beside a camera hole or a navigation bar at the side of a phone held sideways. */
@Composable
private fun Modifier.sideInsets(): Modifier =
    windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Horizontal))

/** The tabs that are lists of what they open. */
private val listKeys = setOf<NavKey?>(TransfersKey, SettingsKey)

/** Whether this is one of the screens with [DETAIL_PANE]. */
private fun NavKey?.isDetail(): Boolean =
    when (this) {
        is TransferDetailKey, HomeLayoutKey, NotificationAppsKey, PhoneFoldersKey, PhotoBackupKey, ProblemReportKey,
        WhatsNewKey, ConnectionWaysKey, FromPcKey, OpenPageKey, SharePhoneKey, HotspotKey, PermissionsKey,
        -> true

        else -> false
    }

/** Marks the screens of the bottom bar. */
private val TAB = mapOf<String, Any>("com.fenpo.tab" to true)

private fun AnimatedContentTransitionScope<Scene<NavKey>>.betweenTabs(): Boolean =
    TAB.keys.all { it in initialState.metadata && it in targetState.metadata }

/** From tab to tab: the old one is gone before the new one's parts come in. */
private fun fadeThrough(): ContentTransform =
    fadeIn(tween(FADE_IN, delayMillis = FADE_OUT)) togetherWith fadeOut(tween(FADE_OUT))

/** A pushed screen comes from the right while the one below gives way a little. */
private fun forward(): ContentTransform = slide(from = 1)

/** Back: the same way in the other direction. */
private fun back(): ContentTransform = slide(from = -1)

private fun slide(from: Int): ContentTransform {
    val move = tween<IntOffset>(SLIDE, easing = FenpoEasing)
    return (slideInHorizontally(move) { from * it / SLIDE_PART } + fadeIn(tween(FADE_IN, delayMillis = FADE_OUT / 2)))
        .togetherWith(slideOutHorizontally(move) { -from * it / SLIDE_PART } + fadeOut(tween(FADE_OUT)))
}

private const val FADE_IN = 220
private const val FADE_OUT = 90
private const val SLIDE = 380

/** Screens travel this part of the width: enough to show the direction. */
private const val SLIDE_PART = 6

private const val DISCLOSURE_PREFS = "fenpo_disclosures"

/** The number goes up when the service gets a new use, so that everybody reads about it once. */
private const val DISCLOSURE_SHOWN = "pc_control_disclosure_4_shown"

/** Switches tabs: Home stays at the root, the chosen tab goes on top of it. */
private fun NavBackStack<NavKey>.selectTab(key: NavKey) {
    clear()
    add(HomeKey)
    if (key != HomeKey) add(key)
}

/** Opens [key] from the list [from], in place of what was opened from it before. */
private fun NavBackStack<NavKey>.openFrom(
    from: NavKey,
    key: NavKey,
) {
    while (size > 1 && last() != from) removeAt(lastIndex)
    add(key)
}

/** Replaces the top screen, so Back skips it (scanner → steps → permissions). */
private fun NavBackStack<NavKey>.replaceTop(key: NavKey) {
    if (size > 1) removeAt(lastIndex)
    add(key)
}
