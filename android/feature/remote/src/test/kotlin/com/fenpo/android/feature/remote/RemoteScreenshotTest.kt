package com.fenpo.android.feature.remote

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalInspectionMode
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.testing.captureScreenVariants
import com.fenpo.android.feature.remote.pcscreen.MonitorChoice
import com.fenpo.android.feature.remote.pcscreen.PcScreenActions
import com.fenpo.android.feature.remote.pcscreen.PcScreenPhase
import com.fenpo.android.feature.remote.pcscreen.PcScreenUiState
import com.fenpo.android.feature.remote.pcscreen.PcScreenView
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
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

    private fun pcScreen(
        name: String,
        state: PcScreenUiState,
        typing: Boolean = false,
        pointer: Boolean = false,
    ) = captureScreenVariants(name, fixedDark = true) {
        // The spinner stands still; the test would wait for it forever.
        CompositionLocalProvider(LocalInspectionMode provides true) {
            PcScreenView(
                state = state,
                actions = PcScreenActions(),
                onClose = {},
                onMonitor = {},
                onRetry = {},
                startWithKeyboard = typing,
                startWithPointer = pointer,
            ) { Box(it.background(Color(0xFF2F6F9F))) }
        }
    }

    private val showing =
        PcScreenUiState(
            phase = PcScreenPhase.SHOWING,
            width = 1920,
            height = 1080,
            monitors = listOf(MonitorChoice(1, "DELL"), MonitorChoice(2, "")),
            monitor = 1,
        )

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun pcScreen() = pcScreen("pc_screen", showing)

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun pcScreenWithPointer() = pcScreen("pc_screen_pointer", showing, pointer = true)

    @Test
    fun pcScreenWithKeyboard() = pcScreen("pc_screen_keyboard", showing, typing = true)

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun pcScreenLocked() = pcScreen("pc_screen_locked", showing.copy(phase = PcScreenPhase.LOCKED))

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun pcScreenNotAllowed() = pcScreen("pc_screen_not_allowed", PcScreenUiState(phase = PcScreenPhase.NOT_ALLOWED))

    @Test
    fun pcScreenAsking() = pcScreen("pc_screen_asking", PcScreenUiState(PcScreenPhase.ASKING))

    @Test
    fun pcScreenNotOffered() = pcScreen("pc_screen_not_offered", PcScreenUiState(PcScreenPhase.NOT_OFFERED))

    private val phone = PcScreenUiState(PcScreenPhase.SHOWING, 886, 1920, phone = true)

    @Test
    fun phoneScreen() = pcScreen("phone_screen", phone)

    @Test
    @Config(qualifiers = "w1280dp-h800dp-land")
    fun phoneScreenOnTablet() = pcScreen("phone_screen_tablet", phone)

    @Test
    fun phoneScreenAsking() = pcScreen("phone_screen_asking", phone.copy(phase = PcScreenPhase.ASKING, width = 0))

    private val second = PcScreenUiState(PcScreenPhase.SHOWING, 720, 1600, extra = true, extraOffered = true)

    @Test
    fun secondScreen() = pcScreen("pc_second_screen", second)

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun pcScreenWithAChoice() = pcScreen("pc_screen_choice", showing.copy(monitors = emptyList(), extraOffered = true))

    @Test
    fun secondScreenFailed() = pcScreen("pc_second_screen_failed", second.copy(phase = PcScreenPhase.NO_EXTRA))
}
