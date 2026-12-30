package com.fenpo.android.feature.remote.pad

import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.platform.LocalInspectionMode
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.testing.captureScreenVariants
import com.fenpo.protocol.v1.PadButton
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import org.robolectric.annotation.GraphicsMode

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class PadScreenshotTest {
    private fun pad(
        name: String,
        state: PadUiState,
        realPad: Boolean = false,
        shown: PadTouch = PadTouch(),
    ) = captureScreenVariants(name, fixedDark = true) {
        CompositionLocalProvider(LocalInspectionMode provides true) {
            PadScreen(
                state = state,
                onReading = {},
                onPress = {},
                onClose = {},
                onRetry = {},
                feedback = true,
                onFeedback = {},
                realPad = realPad,
                shown = shown,
            )
        }
    }

    private val controller = PadUiState(PadPhase.OPEN, player = 1)
    private val keys = PadUiState(PadPhase.OPEN, keys = true, controllerMissing = true)

    /** A, right on the cross and the right trigger pressed, the right stick pushed. */
    private val played =
        PadTouch(
            reading =
                PadReading(
                    buttons = PadButton.PAD_BUTTON_A.value or PadButton.PAD_BUTTON_RIGHT.value,
                    rightTrigger = 1f,
                ),
            right = HeldStick(600f, 310f, 640f, 280f),
        )

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun controller() = pad("pad", controller)

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun pressed() = pad("pad_pressed", controller, shown = played)

    @Test
    @Config(qualifiers = "w640dp-h360dp-land")
    fun keysOnASmallPhone() = pad("pad_keys_small", keys)

    @Test
    @Config(qualifiers = "w1280dp-h800dp-land-xhdpi")
    fun tablet() = pad("pad_tablet", keys)

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun realController() = pad("pad_real", controller, realPad = true)

    @Test
    @Config(qualifiers = "w892dp-h412dp-land")
    fun lost() = pad("pad_lost", PadUiState(PadPhase.LOST))

    @Test
    @Config(qualifiers = "w640dp-h360dp-land")
    fun notAllowed() = pad("pad_not_allowed", PadUiState(PadPhase.NOT_ALLOWED))
}
