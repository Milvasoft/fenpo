package com.fenpo.android.core.data.settings

import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.datastore.preferences.core.stringSetPreferencesKey
import com.fenpo.android.core.data.permissions.AppPermission
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map
import javax.inject.Inject
import javax.inject.Singleton

/** Reads and writes [UserSettings]. */
interface SettingsRepository {
    /** Current settings; emits again on every change. */
    val settings: Flow<UserSettings>

    /** Stores the appearance choice. */
    suspend fun setThemeMode(mode: ThemeMode)

    /** Turns a feature on or off. */
    suspend fun setFeatureEnabled(
        feature: Feature,
        enabled: Boolean,
    )

    /** Stores what is missing when the user skips the Permissions screen, replacing the last time. */
    suspend fun setSkippedPermissions(permissions: Set<AppPermission>)

    /** Remembers that the user disconnected, or connected again. */
    suspend fun setConnectionPaused(paused: Boolean)

    /** Stores when to tell that the PC is gone; 0 turns it off. */
    suspend fun setDisconnectAlert(minutes: Int)

    /** Lets Fenpo use the user's own VPN, or not. */
    suspend fun setConnectOverVpn(allowed: Boolean)

    /** Lets presses on the game controller be felt, or not. */
    suspend fun setPadFeedback(on: Boolean)

    /** Sends the microphone to the PC without echo cancelling and noise suppression, or with them. */
    suspend fun setRawMicrophone(on: Boolean)

    /** Lets the PC ask which page the browser has open, or not. */
    suspend fun setOpenPage(allowed: Boolean)

    /** Changes the home screen's layout; [change] gets the stored one, so quick taps do not undo each other. */
    suspend fun changeHomeLayout(change: (HomeLayout) -> HomeLayout)
}

/** [SettingsRepository] backed by Preferences DataStore. */
@Singleton
internal class DataStoreSettingsRepository
    @Inject
    constructor(
        private val dataStore: DataStore<Preferences>,
    ) : SettingsRepository {
        override val settings: Flow<UserSettings> =
            dataStore.data.map { prefs ->
                val defaults = FeatureSettings()
                UserSettings(
                    themeMode =
                        prefs[Keys.THEME_MODE]
                            ?.let { stored -> ThemeMode.entries.firstOrNull { it.name == stored } }
                            ?: ThemeMode.SYSTEM,
                    features =
                        FeatureSettings(
                            notificationMirroring =
                                prefs[Keys.feature(Feature.NOTIFICATION_MIRRORING)] ?: defaults.notificationMirroring,
                            messageSync = prefs[Keys.feature(Feature.MESSAGE_SYNC)] ?: defaults.messageSync,
                            clipboardSharing =
                                prefs[Keys.feature(Feature.CLIPBOARD_SHARING)] ?: defaults.clipboardSharing,
                            screenshotSharing =
                                prefs[Keys.feature(Feature.SCREENSHOT_SHARING)] ?: defaults.screenshotSharing,
                            doNotDisturbSync =
                                prefs[Keys.feature(Feature.DO_NOT_DISTURB_SYNC)] ?: defaults.doNotDisturbSync,
                            pcNotifications = prefs[Keys.feature(Feature.PC_NOTIFICATIONS)] ?: defaults.pcNotifications,
                            photoLibrary = prefs[Keys.feature(Feature.PHOTO_LIBRARY)] ?: defaults.photoLibrary,
                        ),
                    skippedPermissions =
                        prefs[Keys.SKIPPED_PERMISSIONS]
                            .orEmpty()
                            .let { stored -> AppPermission.entries.filter { it.name in stored } }
                            .toSet(),
                    connectionPaused = prefs[Keys.CONNECTION_PAUSED] ?: false,
                    disconnectAlertMinutes = prefs[Keys.DISCONNECT_ALERT] ?: 0,
                    connectOverVpn = prefs[Keys.CONNECT_OVER_VPN] ?: true,
                    padFeedback = prefs[Keys.PAD_FEEDBACK] ?: true,
                    rawMicrophone = prefs[Keys.RAW_MICROPHONE] ?: false,
                    openPage = prefs[Keys.OPEN_PAGE] ?: false,
                    homeLayout = prefs.homeLayout(),
                )
            }

        override suspend fun setThemeMode(mode: ThemeMode) {
            dataStore.edit { it[Keys.THEME_MODE] = mode.name }
        }

        override suspend fun setFeatureEnabled(
            feature: Feature,
            enabled: Boolean,
        ) {
            dataStore.edit { it[Keys.feature(feature)] = enabled }
        }

        override suspend fun setSkippedPermissions(permissions: Set<AppPermission>) {
            dataStore.edit { it[Keys.SKIPPED_PERMISSIONS] = permissions.map { p -> p.name }.toSet() }
        }

        override suspend fun setConnectionPaused(paused: Boolean) {
            dataStore.edit { it[Keys.CONNECTION_PAUSED] = paused }
        }

        override suspend fun setDisconnectAlert(minutes: Int) {
            dataStore.edit { it[Keys.DISCONNECT_ALERT] = minutes }
        }

        override suspend fun setConnectOverVpn(allowed: Boolean) {
            dataStore.edit { it[Keys.CONNECT_OVER_VPN] = allowed }
        }

        override suspend fun setPadFeedback(on: Boolean) {
            dataStore.edit { it[Keys.PAD_FEEDBACK] = on }
        }

        override suspend fun setRawMicrophone(on: Boolean) {
            dataStore.edit { it[Keys.RAW_MICROPHONE] = on }
        }

        override suspend fun setOpenPage(allowed: Boolean) {
            dataStore.edit { it[Keys.OPEN_PAGE] = allowed }
        }

        override suspend fun changeHomeLayout(change: (HomeLayout) -> HomeLayout) {
            dataStore.edit {
                val layout = change(it.homeLayout())
                it[Keys.HOME_SECTIONS] = layout.sections.stored()
                it[Keys.HOME_ACTIONS] = layout.actions.stored()
            }
        }

        private fun Preferences.homeLayout() =
            HomeLayout(
                sections = arranged(HomeSection.entries, this[Keys.HOME_SECTIONS]),
                actions = arranged(QuickAction.entries, this[Keys.HOME_ACTIONS]),
            )

        private object Keys {
            val HOME_SECTIONS = stringPreferencesKey("home_sections")
            val HOME_ACTIONS = stringPreferencesKey("home_actions")
            val DISCONNECT_ALERT = intPreferencesKey("disconnect_alert_minutes")
            val CONNECT_OVER_VPN = booleanPreferencesKey("connect_over_vpn")
            val PAD_FEEDBACK = booleanPreferencesKey("pad_feedback")
            val RAW_MICROPHONE = booleanPreferencesKey("raw_microphone")
            val OPEN_PAGE = booleanPreferencesKey("open_page")
            val CONNECTION_PAUSED = booleanPreferencesKey("connection_paused")
            val SKIPPED_PERMISSIONS = stringSetPreferencesKey("skipped_permissions")
            val THEME_MODE = stringPreferencesKey("theme_mode")

            fun feature(feature: Feature) = booleanPreferencesKey("feature_" + feature.name.lowercase())
        }
    }
