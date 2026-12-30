package com.fenpo.android.feature.transfers.photos

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Shader
import android.net.Uri
import androidx.compose.runtime.Composable
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.test.assertIsDisplayed
import androidx.compose.ui.test.hasContentDescription
import androidx.compose.ui.test.junit4.createComposeRule
import androidx.compose.ui.test.onAllNodesWithText
import androidx.compose.ui.test.onFirst
import androidx.compose.ui.test.performClick
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.test.swipe
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.photos.LatestPhoto
import com.fenpo.android.core.data.permissions.PhotoLibraryAccess
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import com.fenpo.android.core.testing.TABLET
import com.fenpo.android.core.testing.captureScreenVariants
import com.fenpo.protocol.v1.PhotoThrow
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.GraphicsMode
import java.time.Instant
import kotlin.test.assertEquals
import kotlin.test.assertTrue

/** "Send photos": how it looks, and that a flick sends while a slow drag does not. */
@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class SendPhotosScreenshotTest {
    @get:Rule val compose = createComposeRule()

    private val now = Instant.parse("2026-12-30T12:00:00Z")
    private val photos = List(3) { LatestPhoto(Uri.parse("content://photos/$it"), now.minusSeconds(600L * (it + 1))) }
    private val ready = SendPhotosUiState(PhotoLibraryAccess.FULL, photos, now = now)
    private val thrown = mutableListOf<Pair<LatestPhoto, PhotoThrow>>()

    /** A sunset over hills, upright. */
    private fun picture(
        width: Int = 900,
        height: Int = 1200,
    ): Bitmap {
        val bitmap = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(bitmap)
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        val sky = intArrayOf(Color.rgb(52, 67, 120), Color.rgb(222, 122, 108), Color.rgb(250, 205, 140))
        paint.shader = LinearGradient(0f, 0f, 0f, height * 0.8f, sky, null, Shader.TileMode.CLAMP)
        canvas.drawPaint(paint)
        paint.shader = null
        paint.color = Color.rgb(255, 236, 190)
        canvas.drawCircle(width * 0.6f, height * 0.55f, width * 0.1f, paint)
        paint.color = Color.rgb(48, 52, 82)
        canvas.drawOval(-width * 0.4f, height * 0.62f, width * 0.8f, height * 1.4f, paint)
        paint.color = Color.rgb(32, 36, 60)
        canvas.drawOval(width * 0.2f, height * 0.72f, width * 1.6f, height * 1.5f, paint)
        return bitmap
    }

    @Composable
    private fun Screen(
        state: SendPhotosUiState,
        shown: Bitmap = picture(),
    ) = SendPhotosScreen(
        state = state,
        picture = { shown },
        shownBefore = { shown },
        onBack = {},
        onThrow = { photo, how -> thrown += photo to how },
        onChoose = {},
        onAllow = {},
    )

    @Test
    fun ready() = captureScreenVariants("send_photos") { Screen(ready) }

    @Test
    fun onATablet() = captureScreenVariants("send_photos_tablet", size = TABLET) { Screen(ready) }

    @Test
    fun onItsWay() =
        captureScreenVariants("send_photos_sent") {
            Screen(
                ready.copy(access = PhotoLibraryAccess.LIMITED, sent = setOf(photos.first().uri)),
                picture(1200, 800),
            )
        }

    @Test
    fun withoutPermission() =
        captureScreenVariants("send_photos_permission") { Screen(SendPhotosUiState(photos = emptyList(), now = now)) }

    private fun open() {
        compose.setContent { FenpoTheme { Screen(ready) } }
        compose.waitForIdle()
    }

    private val card get() = compose.onAllNodes(hasContentDescription("Photo, ", substring = true)).onFirst()

    @Test
    fun aFlickSendsThePhotoTheWayTheFingerWent() {
        open()
        card.performTouchInput { swipe(center, center + Offset(100f, -500f), durationMillis = 100) }
        compose.waitForIdle()
        val (photo, how) = thrown.single()
        assertEquals(photos.first(), photo)
        assertTrue(how.angle in 5f..20f, "${how.angle}")
        assertTrue(how.x in 0.5f..1f, "${how.x}")
        assertTrue(how.speed in 0.9f..8f, "${how.speed}")
        card.assertIsDisplayed()
    }

    @Test
    fun aSlowDragPutsItBack() {
        open()
        card.performTouchInput { swipe(center, center + Offset(0f, -200f), durationMillis = 2_000) }
        compose.waitForIdle()
        assertTrue(thrown.isEmpty())
        card.assertIsDisplayed()
    }

    @Test
    fun theButtonSendsItStraightUp() {
        open()
        compose.onAllNodesWithText("Send").onFirst().performClick()
        compose.waitForIdle()
        assertEquals(0f, thrown.single().second.angle)
        assertEquals(PhotoThrows.BUTTON_SPEED, thrown.single().second.speed)
    }
}
