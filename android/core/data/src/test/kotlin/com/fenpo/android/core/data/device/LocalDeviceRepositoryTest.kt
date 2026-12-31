package com.fenpo.android.core.data.device

import android.app.Application
import android.content.ComponentName
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.PackageManager
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.data.InMemoryPreferences
import com.fenpo.android.core.data.entitlements.FreeEntitlements
import com.fenpo.android.core.data.settings.DataStoreSettingsRepository
import com.fenpo.protocol.v1.Capability
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import kotlin.test.assertEquals

@RunWith(AndroidJUnit4::class)
class LocalDeviceRepositoryTest {
    private val context = ApplicationProvider.getApplicationContext<Application>()
    private val packages = shadowOf(context.packageManager)
    private val store = InMemoryPreferences()
    private val control = PhoneControl()
    private val settings = DataStoreSettingsRepository(store)
    private val repository = AndroidLocalDeviceRepository(context, store, settings, FreeEntitlements(), control)

    private suspend fun dials() = Capability.CAPABILITY_DIAL in repository.localDevice().capabilities

    @Test
    fun offersTheDialerOnlyWhereThereIsOne() =
        runTest {
            packages.setSystemFeature(PackageManager.FEATURE_TELEPHONY, true)
            assertEquals(false, dials(), "No dialer")

            val dialer = ComponentName("com.dialer", "com.dialer.Main")
            packages.addActivityIfNotPresent(dialer)
            packages.addIntentFilterForActivity(
                dialer,
                IntentFilter(Intent.ACTION_DIAL).apply {
                    addCategory(Intent.CATEGORY_DEFAULT)
                    addDataScheme("tel")
                },
            )
            assertEquals(true, dials())

            packages.setSystemFeature(PackageManager.FEATURE_TELEPHONY, false)
            assertEquals(false, dials(), "A tablet")
        }

    @Test
    fun takesThePcsMouseOnlyWhileTheServiceIsOn() =
        runTest {
            val mouse = setOf(Capability.CAPABILITY_PHONE_INPUT, Capability.CAPABILITY_INPUT_EDGES)

            suspend fun takes() = repository.localDevice().capabilities.containsAll(mouse)
            assertEquals(false, takes())
            control.available.value = true
            assertEquals(true, takes())
        }

    @Test
    @Config(qualifiers = "sw800dp")
    fun saysThatItIsATablet() = runTest { assertEquals(true, repository.localDevice().hello().tablet) }

    @Test
    @Config(qualifiers = "sw411dp")
    fun saysThatItIsAPhone() = runTest { assertEquals(false, repository.localDevice().hello().tablet) }

    @Test
    fun tellsItsPageOnlyWhenAllowedAndWithTheService() =
        runTest {
            suspend fun tells() = Capability.CAPABILITY_OPEN_ITEM in repository.localDevice().capabilities
            control.available.value = true
            assertEquals(false, tells(), "Off until the user turns it on")
            settings.setOpenPage(true)
            assertEquals(true, tells())
            control.available.value = false
            assertEquals(false, tells())
        }

    @Test
    fun offersPhotosForThePcOnlyWithACamera() =
        runTest {
            suspend fun takes() = Capability.CAPABILITY_CAPTURE in repository.localDevice().capabilities
            packages.setSystemFeature(PackageManager.FEATURE_CAMERA_ANY, true)
            assertEquals(true, takes())
            packages.setSystemFeature(PackageManager.FEATURE_CAMERA_ANY, false)
            assertEquals(false, takes())
        }

    @Test
    fun offersToBeAMicrophoneOnlyWithOne() =
        runTest {
            suspend fun hears() = Capability.CAPABILITY_PHONE_MIC in repository.localDevice().capabilities
            packages.setSystemFeature(PackageManager.FEATURE_MICROPHONE, true)
            assertEquals(true, hears())
            packages.setSystemFeature(PackageManager.FEATURE_MICROPHONE, false)
            assertEquals(false, hears())
        }
}
