package com.fenpo.android.core.data.settings

import com.fenpo.android.core.data.InMemoryPreferences
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.Test
import kotlin.test.assertEquals

class DataStoreSettingsRepositoryTest {
    @Test
    fun startsWithDefaults() =
        runTest {
            assertEquals(UserSettings(), DataStoreSettingsRepository(InMemoryPreferences()).settings.first())
        }

    @Test
    fun storesThemeAndFeatures() =
        runTest {
            val repository = DataStoreSettingsRepository(InMemoryPreferences())

            repository.setThemeMode(ThemeMode.DARK)
            repository.setFeatureEnabled(Feature.SCREENSHOT_SHARING, true)
            repository.setFeatureEnabled(Feature.MESSAGE_SYNC, false)

            val settings = repository.settings.first()
            assertEquals(ThemeMode.DARK, settings.themeMode)
            assertEquals(FeatureSettings(screenshotSharing = true, messageSync = false), settings.features)
        }
}
