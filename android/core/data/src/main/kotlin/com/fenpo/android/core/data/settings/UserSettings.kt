package com.fenpo.android.core.data.settings

import com.fenpo.android.core.data.permissions.AppPermission

/** Appearance choice in Settings. */
enum class ThemeMode {
    /** Follow the system's light or dark setting. */
    SYSTEM,
    LIGHT,
    DARK,
}

/** Feature switches in Settings > Features. All default to on except screenshots. */
data class FeatureSettings(
    val notificationMirroring: Boolean = true,
    val messageSync: Boolean = true,
    val clipboardSharing: Boolean = true,
    val screenshotSharing: Boolean = false,
    val doNotDisturbSync: Boolean = true,
    val pcNotifications: Boolean = true,
    val photoLibrary: Boolean = true,
)

/**
 * Everything the user chose in Settings, except the language (stored by the system, see [AppLanguage]).
 *
 * @property skippedPermissions Missing permissions the user decided to live without.
 * @property connectionPaused The user disconnected; it stays so until they connect again.
 * @property disconnectAlertMinutes After how long without the PC a notification says so; 0 is never.
 * @property connectOverVpn Fenpo may reach the PC over the user's own VPN when no Wi-Fi leads to it.
 * @property padFeedback A press on the game controller is felt in the fingers.
 * @property rawMicrophone The phone’s microphone goes to the PC as it hears, for music.
 * @property openPage The PC may ask which page the browser on this phone has open; needs the accessibility service too.
 * @property homeLayout Order of the home screen and what the user hid there.
 */
data class UserSettings(
    val themeMode: ThemeMode = ThemeMode.SYSTEM,
    val features: FeatureSettings = FeatureSettings(),
    val skippedPermissions: Set<AppPermission> = emptySet(),
    val connectionPaused: Boolean = false,
    val disconnectAlertMinutes: Int = 0,
    val connectOverVpn: Boolean = true,
    val padFeedback: Boolean = true,
    val rawMicrophone: Boolean = false,
    val openPage: Boolean = false,
    val homeLayout: HomeLayout = HomeLayout(),
)

/** A switch in [FeatureSettings]. */
enum class Feature {
    NOTIFICATION_MIRRORING,
    MESSAGE_SYNC,
    CLIPBOARD_SHARING,
    SCREENSHOT_SHARING,
    DO_NOT_DISTURB_SYNC,

    /** The PC's notifications shown on the phone (pc_notification.proto). */
    PC_NOTIFICATIONS,

    /** The phone's photos browsed from the PC (photos.proto). */
    PHOTO_LIBRARY,
}
