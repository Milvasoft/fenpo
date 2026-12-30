package com.fenpo.android.feature.home.widget

import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.Composable
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.feature.home.R
import com.github.takahirom.roborazzi.captureRoboImage
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RuntimeEnvironment
import org.robolectric.annotation.GraphicsMode

/** The widget follows the phone's own dark mode, so both come from the resources, not from the theme. */
@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class PcWidgetScreenshotTest {
    @Test
    fun allSizes() {
        val base = RuntimeEnvironment.getQualifiers()
        try {
            for (language in listOf("en", "tr")) {
                for (night in listOf(false, true)) {
                    RuntimeEnvironment.setQualifiers("+$language-${if (night) "night" else "notnight"}")
                    val name = "widget_${language}_${if (night) "dark" else "light"}"
                    captureRoboImage(filePath = "src/test/screenshots/$name.png") { Widgets(night) }
                }
            }
        } finally {
            RuntimeEnvironment.setQualifiers(base)
        }
    }
}

@Composable
private fun Widgets(night: Boolean) {
    val away = PcWidgetState("BUGRA-PC", connected = false, paused = false)
    Column(
        modifier = Modifier.fillMaxSize().background(if (night) Color.Black else Color(0xFF8AA0C0)).padding(16.dp),
        verticalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        Widget(away.copy(connected = true), R.layout.widget_pc_large, 340, 130)
        Widget(away, R.layout.widget_pc_large, 280, 126)
        Widget(away.copy(paused = true), R.layout.widget_pc_medium, 340, 64)
        Widget(away.copy(pcName = null), R.layout.widget_pc_medium, 250, 64)
        Widget(away.copy(connected = true), R.layout.widget_pc_small, 160, 64)
    }
}

@Composable
private fun Widget(
    state: PcWidgetState,
    layout: Int,
    width: Int,
    height: Int,
) {
    AndroidView(
        factory = { context -> PcWidgetViews.of(context, state, layout).apply(context, null) },
        modifier = Modifier.size(width.dp, height.dp),
    )
}
