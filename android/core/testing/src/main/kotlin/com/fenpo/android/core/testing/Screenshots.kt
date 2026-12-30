package com.fenpo.android.core.testing

import androidx.compose.foundation.layout.BoxScope
import androidx.compose.runtime.Composable
import com.fenpo.android.core.designsystem.component.FenpoBackdrop
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import com.github.takahirom.roborazzi.ExperimentalRoborazziApi
import com.github.takahirom.roborazzi.RoborazziOptions
import com.github.takahirom.roborazzi.captureRoboImage
import org.robolectric.RuntimeEnvironment

/** Languages every screen is checked in ("Tema ve dil her ekranda"). */
private val languages = listOf("en", "tr")

/** Small tolerance so anti-aliasing differences between machines do not fail the check. */
@OptIn(ExperimentalRoborazziApi::class)
private val options =
    RoborazziOptions(
        compareOptions = RoborazziOptions.CompareOptions(changeThreshold = 0.005f),
    )

/** A tablet held sideways, for `captureScreenVariants`. */
const val TABLET = "-w1280dp-h800dp-land-hdpi"

/** A tablet held upright. */
const val TABLET_UPRIGHT = "-w800dp-h1280dp-port-hdpi"

/**
 * Captures [content] four times, light and dark in English and Turkish, into
 * `src/test/screenshots/<name>_<language>_<theme>.png`. `recordRoborazziDebug` writes the images,
 * `verifyRoborazziDebug` compares against them.
 *
 * Call from a Robolectric test with native graphics. The device size comes from the module's
 * `robolectric.properties` (a 412 x 892 dp phone, like the frames in the design).
 *
 * @param name File name stem, e.g. "home_paired".
 * @param fixedDark Draws only the dark variant for screens that are always dark (camera, scanner).
 * @param size Another window, e.g. [TABLET].
 */
fun captureScreenVariants(
    name: String,
    fixedDark: Boolean = false,
    size: String = "",
    content: @Composable BoxScope.() -> Unit,
) {
    val baseQualifiers = RuntimeEnvironment.getQualifiers()
    try {
        for (language in languages) {
            for (dark in if (fixedDark) listOf(true) else listOf(false, true)) {
                RuntimeEnvironment.setQualifiers("+$language$size")
                captureRoboImage(
                    filePath = "src/test/screenshots/${name}_${language}_${if (dark) "dark" else "light"}.png",
                    roborazziOptions = options,
                ) {
                    FenpoTheme(darkTheme = dark) {
                        FenpoBackdrop { content() }
                    }
                }
            }
        }
    } finally {
        RuntimeEnvironment.setQualifiers(baseQualifiers)
    }
}
