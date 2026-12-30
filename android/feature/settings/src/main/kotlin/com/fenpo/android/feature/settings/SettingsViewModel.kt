package com.fenpo.android.feature.settings

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.ConnectionStarter
import com.fenpo.android.core.connection.PcLinkSetup
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.hotspot.HotspotRepository
import com.fenpo.android.core.data.notifications.NotificationAppsRepository
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.permissions.PermissionChecker
import com.fenpo.android.core.data.phonefolders.PhoneFoldersRepository
import com.fenpo.android.core.data.photobackup.PhotoBackupRepository
import com.fenpo.android.core.data.settings.AppLanguage
import com.fenpo.android.core.data.settings.Feature
import com.fenpo.android.core.data.settings.FeatureSettings
import com.fenpo.android.core.data.settings.LanguageController
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.data.settings.ThemeMode
import com.fenpo.android.core.designsystem.component.PcChoice
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject

/**
 * Everything the Settings screen shows.
 *
 * @property ready `false` until the settings were read; before that every switch would show its default and flip.
 * @property pcName The PC in use, or `null` without one.
 * @property pcs All paired PCs.
 * @property transferring A transfer is running; going to another PC stops it.
 */
data class SettingsUiState(
    val ready: Boolean = true,
    val themeMode: ThemeMode = ThemeMode.SYSTEM,
    val language: AppLanguage = AppLanguage.SYSTEM,
    val features: FeatureSettings = FeatureSettings(),
    val missingPermissions: Int = 0,
    val mirroredApps: Int? = null,
    val hotspotName: String? = null,
    val pcName: String? = null,
    val pcs: List<PcChoice> = emptyList(),
    val transferring: Boolean = false,
    val photoBackup: Boolean = false,
    val phoneFolders: Int = 0,
    val disconnectAlertMinutes: Int = 0,
)

@HiltViewModel
class SettingsViewModel
    @Inject
    constructor(
        private val settingsRepository: SettingsRepository,
        private val languageController: LanguageController,
        private val permissionChecker: PermissionChecker,
        notificationApps: NotificationAppsRepository,
        hotspot: HotspotRepository,
        pairedPcRepository: PairedPcRepository,
        photoBackup: PhotoBackupRepository,
        phoneFolders: PhoneFoldersRepository,
        transferManager: TransferManager,
        private val linkSetup: PcLinkSetup,
        private val connectionStarter: ConnectionStarter,
    ) : ViewModel() {
        private val systemState = MutableStateFlow(readSystemState())

        val uiState: StateFlow<SettingsUiState> =
            combine(
                settingsRepository.settings,
                systemState,
                notificationApps.settings,
                hotspot.details,
                pairedPcRepository.pairedPc,
            ) { settings, system, apps, hotspotDetails, pc ->
                SettingsUiState(
                    themeMode = settings.themeMode,
                    language = system.first,
                    features = settings.features,
                    missingPermissions = system.second,
                    mirroredApps = apps.apps.count { it.enabled }.takeIf { apps.apps.isNotEmpty() },
                    hotspotName = hotspotDetails?.ssid,
                    pcName = pc?.name,
                    disconnectAlertMinutes = settings.disconnectAlertMinutes,
                )
            }.combine(photoBackup.settings) { state, backup -> state.copy(photoBackup = backup.enabled) }
                .combine(phoneFolders.settings) { state, folders -> state.copy(phoneFolders = folders.folders.size) }
                .combine(
                    pairedPcRepository.pcs,
                ) { state, pcs -> state.copy(pcs = pcs.map { PcChoice(it.id, it.name, false) }) }
                .combine(pairedPcRepository.pairedPc) { state, pc ->
                    state.copy(pcs = state.pcs.map { it.copy(inUse = it.id == pc?.id) })
                }.combine(transferManager.active) { state, active -> state.copy(transferring = active.isNotEmpty()) }
                .stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), SettingsUiState(ready = false))

        /** Re-reads the language and permissions, which can change in system Settings. */
        fun refresh() {
            systemState.value = readSystemState()
        }

        fun setThemeMode(mode: ThemeMode) {
            viewModelScope.launch { settingsRepository.setThemeMode(mode) }
        }

        fun setLanguage(language: AppLanguage) {
            languageController.apply(language)
            refresh()
        }

        fun setFeatureEnabled(
            feature: Feature,
            enabled: Boolean,
        ) {
            viewModelScope.launch { settingsRepository.setFeatureEnabled(feature, enabled) }
        }

        fun setDisconnectAlert(minutes: Int) {
            viewModelScope.launch { settingsRepository.setDisconnectAlert(minutes) }
        }

        fun usePc(id: String) = connectionStarter.usePc(id)

        fun forgetPc(id: String) {
            viewModelScope.launch { linkSetup.forget(id) }
        }

        private fun readSystemState() = languageController.current() to permissionChecker.missing().size
    }
