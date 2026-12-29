package com.fenpo.android.feature.remote

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.testing.captureScreenVariants
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.GraphicsMode

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class RemoteScreenshotTest {
    @Test
    fun touchpad() =
        captureScreenVariants("touchpad") {
            TouchpadScreen(availability = RemoteAvailability.AVAILABLE, onBack = {}, onText = {}, onKey = {})
        }

    @Test
    fun touchpadInTheAir() =
        captureScreenVariants("touchpad_air") {
            TouchpadScreen(
                availability = RemoteAvailability.AVAILABLE,
                onBack = {},
                onText = {},
                onKey = {},
                hasAirMouse = true,
                startInAir = true,
            )
        }

    @Test
    fun touchpadWithoutPc() =
        captureScreenVariants("touchpad_not_connected") {
            TouchpadScreen(
                availability = RemoteAvailability.NOT_CONNECTED,
                onBack = {},
                onText = {},
                onKey = {},
            )
        }

    @Test
    fun presenter() =
        captureScreenVariants("presenter") {
            PresenterScreen(availability = RemoteAvailability.AVAILABLE, onBack = {}, onAction = {}, onLaser = {
                _,
                _,
                _,
                ->
            })
        }

    @Test
    fun presenterWithoutPcSupport() =
        captureScreenVariants("presenter_unavailable") {
            PresenterScreen(availability = RemoteAvailability.UNSUPPORTED, onBack = {}, onAction = {}, onLaser = {
                _,
                _,
                _,
                ->
            })
        }
}
