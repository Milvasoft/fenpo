package com.fenpo.android.feature.settings

import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Badge
import androidx.compose.material3.Icon
import androidx.compose.material3.IconButton
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.RadioButton
import androidx.compose.material3.SegmentedButton
import androidx.compose.material3.SegmentedButtonDefaults
import androidx.compose.material3.SingleChoiceSegmentedButtonRow
import androidx.compose.material3.Switch
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.pluralStringResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.unit.dp
import androidx.core.app.LocaleManagerCompat
import androidx.core.content.ContextCompat
import androidx.hilt.lifecycle.viewmodel.compose.hiltViewModel
import androidx.lifecycle.compose.LifecycleResumeEffect
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.fenpo.android.core.data.permissions.PhotoLibraryAccess
import com.fenpo.android.core.data.permissions.PhotoPermissions
import com.fenpo.android.core.data.settings.AppLanguage
import com.fenpo.android.core.data.settings.Feature
import com.fenpo.android.core.data.settings.ThemeMode
import com.fenpo.android.core.designsystem.component.BottomBarSpacer
import com.fenpo.android.core.designsystem.component.FenpoCard
import com.fenpo.android.core.designsystem.component.FenpoListRow
import com.fenpo.android.core.designsystem.component.FenpoRootTopBar
import com.fenpo.android.core.designsystem.component.IconTile
import com.fenpo.android.core.designsystem.component.PcChoice
import com.fenpo.android.core.designsystem.component.RowDivider
import com.fenpo.android.core.designsystem.component.SectionLabel
import com.fenpo.android.core.designsystem.component.appear
import com.fenpo.android.core.designsystem.component.rememberOpenRow
import com.fenpo.android.core.designsystem.component.rememberPcChange
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import java.util.Locale

/** Settings tab with its view model. */
@Composable
fun SettingsRoute(
    onOpenPermissions: () -> Unit,
    onOpenNotificationApps: () -> Unit,
    modifier: Modifier = Modifier,
    onOpenHomeLayout: () -> Unit = {},
    onOpenHotspot: () -> Unit = {},
    onOpenPcControl: () -> Unit = {},
    onOpenPhotoBackup: () -> Unit = {},
    onOpenPhoneFolders: () -> Unit = {},
    onOpenReport: () -> Unit = {},
    onOpenNews: () -> Unit = {},
    onOpenConnectionWays: () -> Unit = {},
    onOpenFromPc: () -> Unit = {},
    onOpenPage: () -> Unit = {},
    onOpenSharePhone: () -> Unit = {},
    onAddPc: () -> Unit = {},
    viewModel: SettingsViewModel = hiltViewModel(),
) {
    val stored by viewModel.uiState.collectAsStateWithLifecycle()
    val context = LocalContext.current

    fun photosGranted() =
        ContextCompat.checkSelfPermission(context, screenshotPermission()) == PackageManager.PERMISSION_GRANTED
    var canReadPhotos by remember { mutableStateOf(photosGranted()) }

    fun libraryReadable() = PhotoPermissions.access(context) != PhotoLibraryAccess.DENIED
    var canReadLibrary by remember { mutableStateOf(libraryReadable()) }
    LifecycleResumeEffect(Unit) {
        viewModel.refresh()
        canReadPhotos = photosGranted()
        canReadLibrary = libraryReadable()
        onPauseOrDispose {}
    }
    // "Photos on your PC" works the same way with the photo and video permissions.
    val library =
        rememberLauncherForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) {
            canReadLibrary = libraryReadable()
            if (canReadLibrary) viewModel.setFeatureEnabled(Feature.PHOTO_LIBRARY, true)
        }
    // "Send screenshots" needs the photo permission; ask for it when the switch goes on. Without
    // it the switch shows off, so a stored "on" from before (or a permission taken back in system
    // Settings) does not look like it works (device test, 16 October).
    val photos =
        rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            canReadPhotos = granted
            if (granted) viewModel.setFeatureEnabled(Feature.SCREENSHOT_SHARING, true)
        }
    val state =
        stored.copy(
            features =
                stored.features.copy(
                    screenshotSharing = stored.features.screenshotSharing && canReadPhotos,
                    photoLibrary = stored.features.photoLibrary && canReadLibrary,
                ),
        )
    val systemLanguage = remember(context) { systemLanguageName(LocaleManagerCompat.getSystemLocales(context).get(0)) }
    SettingsScreen(
        state = state,
        systemLanguageName = systemLanguage,
        onThemeModeChange = viewModel::setThemeMode,
        onLanguageChange = viewModel::setLanguage,
        onFeatureChange = { feature, enabled ->
            val permission = screenshotPermission()
            val needsPermission = feature == Feature.SCREENSHOT_SHARING && enabled && !photosGranted()
            when {
                needsPermission -> {
                    photos.launch(permission)
                }

                feature == Feature.PHOTO_LIBRARY && enabled && !libraryReadable() -> {
                    library.launch(
                        PhotoPermissions.request,
                    )
                }

                else -> {
                    viewModel.setFeatureEnabled(feature, enabled)
                }
            }
        },
        onOpenHomeLayout = onOpenHomeLayout,
        onOpenHotspot = onOpenHotspot,
        onOpenPcControl = onOpenPcControl,
        onOpenPhotoBackup = onOpenPhotoBackup,
        onOpenPhoneFolders = onOpenPhoneFolders,
        onOpenReport = onOpenReport,
        onOpenNews = onOpenNews,
        onOpenConnectionWays = onOpenConnectionWays,
        onOpenFromPc = onOpenFromPc,
        onOpenPage = onOpenPage,
        onOpenSharePhone = onOpenSharePhone,
        onOpenPermissions = onOpenPermissions,
        onOpenNotificationApps = onOpenNotificationApps,
        onAddPc = onAddPc,
        onUsePc = rememberPcChange(stored.transferring, viewModel::usePc),
        onForgetPc = viewModel::forgetPc,
        onDisconnectAlert = viewModel::setDisconnectAlert,
        modifier = modifier,
    )
}

/**
 * Settings (design: "Ayarlar"): appearance and language, feature switches and missing
 * permissions. Feature switches are stored now and take effect as each feature is built.
 *
 * @param systemLanguageName Name of the system language in itself, shown as "System language (Türkçe)".
 * @param showLanguageDialog Opens the language dialog initially; used by screenshot tests, as is [showAlertDialog].
 */
@Composable
fun SettingsScreen(
    state: SettingsUiState,
    systemLanguageName: String,
    onThemeModeChange: (ThemeMode) -> Unit,
    onLanguageChange: (AppLanguage) -> Unit,
    onFeatureChange: (Feature, Boolean) -> Unit,
    onOpenPermissions: () -> Unit,
    modifier: Modifier = Modifier,
    onOpenNotificationApps: () -> Unit = {},
    onOpenHomeLayout: () -> Unit = {},
    onOpenHotspot: () -> Unit = {},
    onOpenPcControl: () -> Unit = {},
    onOpenPhotoBackup: () -> Unit = {},
    onOpenPhoneFolders: () -> Unit = {},
    onOpenReport: () -> Unit = {},
    onOpenNews: () -> Unit = {},
    onOpenConnectionWays: () -> Unit = {},
    onOpenFromPc: () -> Unit = {},
    onOpenPage: () -> Unit = {},
    onOpenSharePhone: () -> Unit = {},
    onAddPc: () -> Unit = {},
    onUsePc: (PcChoice) -> Unit = {},
    onForgetPc: (String) -> Unit = {},
    onDisconnectAlert: (Int) -> Unit = {},
    showLanguageDialog: Boolean = false,
    showAlertDialog: Boolean = false,
) {
    var languageDialog by rememberSaveable { mutableStateOf(showLanguageDialog) }
    var alertDialog by rememberSaveable { mutableStateOf(showAlertDialog) }
    var forget by rememberSaveable { mutableStateOf<String?>(null) }
    val row = rememberOpenRow()
    Column(
        modifier =
            modifier
                .fillMaxSize()
                .verticalScroll(rememberScrollState()),
    ) {
        FenpoRootTopBar(title = stringResource(R.string.settings_title))
        if (!state.ready) return@Column

        SectionLabel(stringResource(R.string.section_appearance_language), modifier = Modifier.appear(0))
        FenpoCard(modifier = Modifier.appear(0).padding(horizontal = 16.dp)) {
            Row(modifier = Modifier.padding(horizontal = 16.dp, vertical = 12.dp)) {
                IconTile(FenpoIcons.Palette)
                Spacer(Modifier.width(16.dp))
                Column(Modifier.weight(1f)) {
                    Text(stringResource(R.string.appearance), style = MaterialTheme.typography.bodyLarge)
                    ThemeSelector(
                        selected = state.themeMode,
                        onSelect = onThemeModeChange,
                        modifier = Modifier.padding(top = 10.dp),
                    )
                }
            }
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.language),
                supporting = languageLabel(state.language, systemLanguageName),
                leading = { IconTile(FenpoIcons.Globe) },
                modifier = Modifier.clickable { languageDialog = true },
            )
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.home_layout_row),
                supporting = stringResource(R.string.home_layout_summary),
                leading = { IconTile(FenpoIcons.House) },
                selected = row.isOpen("home"),
                modifier =
                    Modifier.clickable {
                        row.choose("home")
                        onOpenHomeLayout()
                    },
            )
        }

        SectionLabel(stringResource(R.string.section_features), modifier = Modifier.appear(1))
        val checked = state.features.notificationMirroring
        FenpoCard(modifier = Modifier.appear(1).padding(horizontal = 16.dp)) {
            // Tapping the row opens the app list (design: "12 uygulama seçili"); the switch turns it all off.
            FenpoListRow(
                title = stringResource(R.string.feature_notifications),
                supporting =
                    state.mirroredApps?.let {
                        pluralStringResource(R.plurals.feature_notifications_apps, it, it)
                    },
                leading = { IconTile(FenpoIcons.Bell) },
                trailing = {
                    Switch(
                        checked = checked,
                        onCheckedChange = { onFeatureChange(Feature.NOTIFICATION_MIRRORING, it) },
                    )
                },
                selected = row.isOpen("apps"),
                modifier =
                    Modifier.clickable {
                        row.choose("apps")
                        onOpenNotificationApps()
                    },
            )
            RowDivider()
            FeatureRow(
                Feature.MESSAGE_SYNC,
                FenpoIcons.Message,
                R.string.feature_messages,
                R.string.feature_messages_summary,
                state,
                onFeatureChange,
            )
            RowDivider()
            FeatureRow(
                Feature.CLIPBOARD_SHARING,
                FenpoIcons.Clipboard,
                R.string.feature_clipboard,
                null,
                state,
                onFeatureChange,
            )
            RowDivider()
            FeatureRow(
                Feature.SCREENSHOT_SHARING,
                FenpoIcons.Screenshot,
                R.string.feature_screenshots,
                null,
                state,
                onFeatureChange,
            )
            RowDivider()
            FeatureRow(
                Feature.DO_NOT_DISTURB_SYNC,
                FenpoIcons.DoNotDisturb,
                R.string.feature_dnd,
                R.string.feature_dnd_summary,
                state,
                onFeatureChange,
            )
            RowDivider()
            FeatureRow(
                Feature.PC_NOTIFICATIONS,
                FenpoIcons.Pc,
                R.string.feature_pc_notifications,
                R.string.feature_pc_notifications_summary,
                state,
                onFeatureChange,
            )
            RowDivider()
            FeatureRow(
                Feature.PHOTO_LIBRARY,
                FenpoIcons.Photo,
                R.string.feature_photos,
                R.string.feature_photos_summary,
                state,
                onFeatureChange,
            )
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.photo_backup_title),
                supporting =
                    stringResource(
                        if (state.photoBackup) R.string.photo_backup_on else R.string.photo_backup_off,
                    ),
                leading = { IconTile(FenpoIcons.Photo) },
                selected = row.isOpen("backup"),
                modifier =
                    Modifier.clickable {
                        row.choose("backup")
                        onOpenPhotoBackup()
                    },
            )
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.phone_folders_title),
                supporting =
                    if (state.phoneFolders == 0) {
                        stringResource(R.string.phone_folders_none)
                    } else {
                        pluralStringResource(R.plurals.phone_folders_count, state.phoneFolders, state.phoneFolders)
                    },
                leading = { IconTile(FenpoIcons.Folder) },
                selected = row.isOpen("folders"),
                modifier =
                    Modifier.clickable {
                        row.choose("folders")
                        onOpenPhoneFolders()
                    },
            )
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.hotspot_row),
                supporting = state.hotspotName ?: stringResource(R.string.hotspot_not_set_up),
                leading = { IconTile(FenpoIcons.Hotspot) },
                selected = row.isOpen("hotspot"),
                modifier =
                    Modifier.clickable {
                        row.choose("hotspot")
                        onOpenHotspot()
                    },
            )
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.share_phone_title),
                supporting = stringResource(R.string.share_phone_summary),
                leading = { IconTile(FenpoIcons.Phone) },
                selected = row.isOpen("share"),
                modifier =
                    Modifier.clickable {
                        row.choose("share")
                        onOpenSharePhone()
                    },
            )
            RowDivider()
            // Control from the PC uses an accessibility service; its prominent disclosure opens from here as well as from
            // a PC's screen request, so it can be read without a PC (Google Play rejected 1.0.1 for not finding it).
            FenpoListRow(
                title = stringResource(R.string.pc_control_row),
                supporting = stringResource(R.string.pc_control_summary),
                leading = { IconTile(FenpoIcons.Pc) },
                modifier = Modifier.clickable(onClick = onOpenPcControl),
            )
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.open_page_title),
                supporting = stringResource(R.string.open_page_summary),
                leading = { IconTile(FenpoIcons.Globe) },
                selected = row.isOpen("page"),
                modifier =
                    Modifier.clickable {
                        row.choose("page")
                        onOpenPage()
                    },
            )
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.from_pc_title),
                supporting = stringResource(R.string.from_pc_summary),
                leading = { IconTile(FenpoIcons.VolumeUp) },
                selected = row.isOpen("pc"),
                modifier =
                    Modifier.clickable {
                        row.choose("pc")
                        onOpenFromPc()
                    },
            )
        }

        SectionLabel(stringResource(R.string.section_permissions), modifier = Modifier.appear(2))
        FenpoCard(modifier = Modifier.appear(2).padding(horizontal = 16.dp)) {
            FenpoListRow(
                title = stringResource(R.string.permissions),
                supporting =
                    if (state.missingPermissions == 0) {
                        stringResource(R.string.permissions_all_granted)
                    } else {
                        pluralStringResource(
                            R.plurals.permissions_missing,
                            state.missingPermissions,
                            state.missingPermissions,
                        )
                    },
                leading = { IconTile(FenpoIcons.Info) },
                trailing = {
                    if (state.missingPermissions > 0) {
                        Badge(
                            containerColor = MaterialTheme.colorScheme.error,
                        ) { Text(state.missingPermissions.toString()) }
                    }
                },
                selected = row.isOpen("permissions"),
                modifier =
                    Modifier.clickable {
                        row.choose("permissions")
                        onOpenPermissions()
                    },
            )
        }

        if (state.pcs.size > 1) {
            SectionLabel(stringResource(R.string.section_pcs), modifier = Modifier.appear(3))
            PcList(
                pcs = state.pcs,
                onUse = onUsePc,
                onForget = { forget = it.id },
                onAdd = onAddPc,
                modifier = Modifier.appear(3).padding(horizontal = 16.dp),
            )
        }

        if (state.pcName != null) {
            SectionLabel(stringResource(R.string.section_pc), modifier = Modifier.appear(3))
            FenpoCard(modifier = Modifier.appear(3).padding(horizontal = 16.dp)) {
                FenpoListRow(
                    title = stringResource(R.string.ways_title),
                    supporting = stringResource(R.string.ways_summary),
                    leading = { IconTile(FenpoIcons.Wifi) },
                    selected = row.isOpen("ways"),
                    modifier =
                        Modifier.clickable {
                            row.choose("ways")
                            onOpenConnectionWays()
                        },
                )
                RowDivider()
                FenpoListRow(
                    title = stringResource(R.string.disconnect_alert),
                    supporting = disconnectAlertText(state.disconnectAlertMinutes),
                    leading = { IconTile(FenpoIcons.Bell) },
                    modifier = Modifier.clickable { alertDialog = true },
                )
                val only = state.pcs.singleOrNull()
                if (only != null) {
                    RowDivider()
                    FenpoListRow(
                        title = stringResource(R.string.forget_pc),
                        supporting = only.name,
                        leading = { IconTile(FenpoIcons.Pc) },
                        modifier = Modifier.clickable { forget = only.id },
                    )
                }
            }
        }

        SectionLabel(stringResource(R.string.section_help), modifier = Modifier.appear(4))
        FenpoCard(modifier = Modifier.appear(4).padding(horizontal = 16.dp)) {
            FenpoListRow(
                title = stringResource(R.string.report_title),
                supporting = stringResource(R.string.report_summary),
                leading = { IconTile(FenpoIcons.Info) },
                selected = row.isOpen("report"),
                modifier =
                    Modifier.clickable {
                        row.choose("report")
                        onOpenReport()
                    },
            )
            RowDivider()
            FenpoListRow(
                title = stringResource(R.string.news_title),
                leading = { IconTile(FenpoIcons.Plus) },
                selected = row.isOpen("news"),
                modifier =
                    Modifier.clickable {
                        row.choose("news")
                        onOpenNews()
                    },
            )
        }
        BottomBarSpacer()
    }

    if (alertDialog) {
        ChoiceDialog(
            title = stringResource(R.string.disconnect_alert),
            options = DISCONNECT_ALERTS.map { it to disconnectAlertText(it) },
            current = state.disconnectAlertMinutes,
            onDismiss = { alertDialog = false },
            onApply = {
                alertDialog = false
                onDisconnectAlert(it)
            },
        )
    }

    state.pcs.firstOrNull { it.id == forget }?.let { pc ->
        ForgetPcDialog(
            pcName = pc.name,
            hasOthers = state.pcs.size > 1,
            onDismiss = { forget = null },
            onForget = {
                forget = null
                onForgetPc(pc.id)
            },
        )
    }

    if (languageDialog) {
        ChoiceDialog(
            title = stringResource(R.string.language),
            options = AppLanguage.entries.map { it to languageLabel(it, systemLanguageName) },
            current = state.language,
            note = stringResource(R.string.language_dialog_note),
            onDismiss = { languageDialog = false },
            onApply = {
                languageDialog = false
                onLanguageChange(it)
            },
        )
    }
}

/** The paired PCs: which one is in use, the others to use instead, and a new one. */
@Composable
internal fun PcList(
    pcs: List<PcChoice>,
    onUse: (PcChoice) -> Unit,
    onForget: (PcChoice) -> Unit,
    onAdd: () -> Unit,
    modifier: Modifier = Modifier,
) {
    FenpoCard(modifier = modifier) {
        pcs.forEach { pc ->
            FenpoListRow(
                title = pc.name,
                supporting = if (pc.inUse) stringResource(R.string.pcs_in_use) else null,
                leading = { IconTile(FenpoIcons.Pc) },
                trailing = {
                    if (!pc.inUse) {
                        val label = stringResource(R.string.pcs_use_this, pc.name)
                        TextButton(
                            onClick = { onUse(pc) },
                            modifier = Modifier.semantics { contentDescription = label },
                        ) {
                            Text(stringResource(R.string.pcs_use))
                        }
                    }
                    IconButton(onClick = { onForget(pc) }) {
                        Icon(
                            painterResource(FenpoIcons.Trash),
                            contentDescription = stringResource(R.string.pcs_forget_this, pc.name),
                            tint = MaterialTheme.colorScheme.onSurfaceVariant,
                        )
                    }
                },
            )
            RowDivider()
        }
        FenpoListRow(
            title = stringResource(R.string.pcs_add),
            leading = { IconTile(FenpoIcons.Plus) },
            modifier = Modifier.clickable(onClick = onAdd),
        )
    }
}

/** Asks before the PC is forgotten and says what stays to do on the PC and in Android's settings. */
@Composable
private fun ForgetPcDialog(
    pcName: String,
    hasOthers: Boolean,
    onDismiss: () -> Unit,
    onForget: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(stringResource(R.string.forget_pc_title, pcName)) },
        text = {
            Text(
                text = stringResource(if (hasOthers) R.string.pcs_forget_text else R.string.forget_pc_text, pcName),
                modifier = Modifier.verticalScroll(rememberScrollState()),
            )
        },
        confirmButton = { TextButton(onClick = onForget) { Text(stringResource(R.string.forget_pc_confirm)) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
    )
}

@Composable
private fun ThemeSelector(
    selected: ThemeMode,
    onSelect: (ThemeMode) -> Unit,
    modifier: Modifier = Modifier,
) {
    val options =
        listOf(
            ThemeMode.SYSTEM to R.string.theme_system,
            ThemeMode.LIGHT to R.string.theme_light,
            ThemeMode.DARK to R.string.theme_dark,
        )
    SingleChoiceSegmentedButtonRow(modifier = modifier.fillMaxWidth()) {
        options.forEachIndexed { index, (mode, label) ->
            SegmentedButton(
                selected = mode == selected,
                onClick = { onSelect(mode) },
                shape = SegmentedButtonDefaults.itemShape(index, options.size),
            ) {
                Text(stringResource(label))
            }
        }
    }
}

@Composable
private fun FeatureRow(
    feature: Feature,
    icon: Int,
    title: Int,
    summary: Int?,
    state: SettingsUiState,
    onFeatureChange: (Feature, Boolean) -> Unit,
) {
    val checked =
        with(state.features) {
            when (feature) {
                Feature.NOTIFICATION_MIRRORING -> notificationMirroring
                Feature.MESSAGE_SYNC -> messageSync
                Feature.CLIPBOARD_SHARING -> clipboardSharing
                Feature.SCREENSHOT_SHARING -> screenshotSharing
                Feature.DO_NOT_DISTURB_SYNC -> doNotDisturbSync
                Feature.PC_NOTIFICATIONS -> pcNotifications
                Feature.PHOTO_LIBRARY -> photoLibrary
            }
        }
    FenpoListRow(
        title = stringResource(title),
        supporting = summary?.let { stringResource(it) },
        leading = { IconTile(icon) },
        trailing = { Switch(checked = checked, onCheckedChange = null) },
        modifier =
            Modifier.selectable(selected = checked, role = Role.Switch) { onFeatureChange(feature, !checked) },
    )
}

@Composable
private fun disconnectAlertText(minutes: Int): String =
    if (minutes == 0) {
        stringResource(R.string.disconnect_alert_off)
    } else {
        pluralStringResource(R.plurals.disconnect_alert_after, minutes, minutes)
    }

/** One of [options] with a radio button each, and an optional [note] below. */
@Composable
private fun <T : Any> ChoiceDialog(
    title: String,
    options: List<Pair<T, String>>,
    current: T,
    onDismiss: () -> Unit,
    onApply: (T) -> Unit,
    note: String? = null,
) {
    var choice by rememberSaveable { mutableStateOf(current) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = {
            Column(modifier = Modifier.verticalScroll(rememberScrollState())) {
                options.forEach { (option, label) ->
                    Row(
                        modifier =
                            Modifier
                                .fillMaxWidth()
                                .selectable(
                                    selected = option == choice,
                                    role = Role.RadioButton,
                                ) { choice = option }
                                .padding(vertical = 12.dp),
                        verticalAlignment = Alignment.CenterVertically,
                    ) {
                        RadioButton(selected = option == choice, onClick = null)
                        Text(
                            text = label,
                            modifier = Modifier.padding(start = 16.dp),
                            style = MaterialTheme.typography.bodyLarge,
                        )
                    }
                }
                if (note != null) {
                    Text(
                        text = note,
                        modifier = Modifier.padding(top = 12.dp),
                        style = MaterialTheme.typography.bodyMedium,
                    )
                }
            }
        },
        confirmButton = { TextButton(onClick = { onApply(choice) }) { Text(stringResource(R.string.apply)) } },
        dismissButton = { TextButton(onClick = onDismiss) { Text(stringResource(R.string.cancel)) } },
    )
}

@Composable
private fun languageLabel(
    language: AppLanguage,
    systemLanguageName: String,
): String =
    when (language) {
        AppLanguage.SYSTEM -> stringResource(R.string.language_system, systemLanguageName)
        AppLanguage.TURKISH -> stringResource(R.string.language_turkish)
        AppLanguage.ENGLISH -> stringResource(R.string.language_english)
        AppLanguage.GERMAN -> stringResource(R.string.language_german)
        AppLanguage.SPANISH -> stringResource(R.string.language_spanish)
        AppLanguage.FRENCH -> stringResource(R.string.language_french)
        AppLanguage.ITALIAN -> stringResource(R.string.language_italian)
        AppLanguage.PORTUGUESE -> stringResource(R.string.language_portuguese)
        AppLanguage.RUSSIAN -> stringResource(R.string.language_russian)
    }

/** "Türkçe", "English": a language's name in that language, capitalized. */
private fun systemLanguageName(locale: Locale?): String {
    val target = locale ?: Locale.getDefault()
    return target.getDisplayLanguage(target).replaceFirstChar { it.titlecase(target) }
}

/** Photos permission for reading new screenshots: READ_MEDIA_IMAGES from Android 13. */
private fun screenshotPermission(): String =
    if (Build.VERSION.SDK_INT >=
        ANDROID_13
    ) {
        Manifest.permission.READ_MEDIA_IMAGES
    } else {
        Manifest.permission.READ_EXTERNAL_STORAGE
    }

private const val ANDROID_13 = 33
private val DISCONNECT_ALERTS = listOf(0, 1, 5, 15, 30)
