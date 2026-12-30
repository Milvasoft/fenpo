package com.fenpo.android.core.connection

import com.fenpo.android.core.data.permissions.AppPermission
import com.fenpo.android.core.data.settings.Feature
import com.fenpo.android.core.data.settings.HomeLayout
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.data.settings.ThemeMode
import com.fenpo.android.core.data.settings.UserSettings
import kotlinx.coroutines.flow.MutableStateFlow

/** In-memory settings for tests; features default to on as in the app. */
class FakeSettings : SettingsRepository {
    private val state = MutableStateFlow(UserSettings())
    override val settings = state

    fun update(change: (UserSettings) -> UserSettings) {
        state.value = change(state.value)
    }

    override suspend fun setThemeMode(mode: ThemeMode) = update { it.copy(themeMode = mode) }

    override suspend fun setFeatureEnabled(
        feature: Feature,
        enabled: Boolean,
    ) = Unit

    override suspend fun setSkippedPermissions(permissions: Set<AppPermission>) =
        update { it.copy(skippedPermissions = permissions) }

    override suspend fun setConnectionPaused(paused: Boolean) = update { it.copy(connectionPaused = paused) }

    override suspend fun setDisconnectAlert(minutes: Int) = update { it.copy(disconnectAlertMinutes = minutes) }

    override suspend fun setConnectOverVpn(allowed: Boolean) = update { it.copy(connectOverVpn = allowed) }

    override suspend fun setPadFeedback(on: Boolean) = update { it.copy(padFeedback = on) }

    override suspend fun setRawMicrophone(on: Boolean) = update { it.copy(rawMicrophone = on) }

    override suspend fun setOpenPage(allowed: Boolean) = update { it.copy(openPage = allowed) }

    override suspend fun changeHomeLayout(change: (HomeLayout) -> HomeLayout) =
        update { it.copy(homeLayout = change(it.homeLayout)) }
}
