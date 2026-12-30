package com.fenpo.android.feature.camera.capture

import androidx.compose.ui.geometry.Offset
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import com.fenpo.android.core.testing.captureScreenVariants
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.GraphicsMode

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class DocumentScreenshotTest {
    private val sheet =
        Quad(listOf(Offset(0.2f, 0.12f), Offset(0.83f, 0.17f), Offset(0.9f, 0.88f), Offset(0.12f, 0.84f)))
    private val page = ScannedPage("1.jpg", sheet)

    @Test
    fun documentPages() {
        val state = CaptureUiState(listOf(page, page, page), selected = 1, picture = Samples.table(sheet))
        captureScreenVariants("capture_pages", fixedDark = true) {
            FenpoTheme(darkTheme = true) { DocumentScreen(state, DocumentActions()) }
        }
    }

    @Test
    fun documentOnePage() {
        val state = CaptureUiState(listOf(page), picture = Samples.table(sheet), whiten = false)
        captureScreenVariants("capture_one_page", fixedDark = true) {
            FenpoTheme(darkTheme = true) { DocumentScreen(state, DocumentActions()) }
        }
    }
}
