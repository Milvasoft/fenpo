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

    @Test
    fun storesWhetherAPressIsFelt() =
        runTest {
            val repository = DataStoreSettingsRepository(InMemoryPreferences())
            repository.setPadFeedback(false)
            assertEquals(false, repository.settings.first().padFeedback)
        }

    @Test
    fun storesTheRawMicrophone() =
        runTest {
            val repository = DataStoreSettingsRepository(InMemoryPreferences())
            assertEquals(false, repository.settings.first().rawMicrophone)
            repository.setRawMicrophone(true)
            assertEquals(true, repository.settings.first().rawMicrophone)
        }

    @Test
    fun keepsTheHomeLayout() =
        runTest {
            val repository = DataStoreSettingsRepository(InMemoryPreferences())

            repository.changeHomeLayout {
                it.copy(
                    sections = it.sections.move(HomeSection.RECENT_TRANSFERS, up = true),
                )
            }
            repository.changeHomeLayout {
                it.copy(
                    sections = it.sections.move(HomeSection.RECENT_TRANSFERS, up = true),
                )
            }
            repository.changeHomeLayout { it.copy(actions = it.actions.show(QuickAction.CAMERA, false)) }

            val layout = repository.settings.first().homeLayout
            assertEquals(
                listOf(HomeSection.RECENT_TRANSFERS, HomeSection.QUICK_ACTIONS, HomeSection.NOTIFICATIONS),
                layout.shownSections,
            )
            assertEquals(QuickAction.entries - QuickAction.CAMERA, layout.shownActions)
            assertEquals(QuickAction.entries, layout.actions.map { it.item })
        }
}
