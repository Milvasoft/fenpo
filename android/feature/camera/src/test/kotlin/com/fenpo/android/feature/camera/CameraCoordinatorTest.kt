package com.fenpo.android.feature.camera

import android.content.Context
import android.util.Range
import android.view.Surface
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.protocol.v1.CameraFacing
import com.fenpo.protocol.v1.CameraSettings
import com.fenpo.protocol.v1.CameraSettingsChange
import com.fenpo.protocol.v1.CameraStart
import com.fenpo.protocol.v1.CameraState
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.VideoFormat
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class CameraCoordinatorTest {
    private val coordinator =
        CameraCoordinator(ApplicationProvider.getApplicationContext<Context>(), PcMessenger())
    private val applied = mutableListOf<CameraSettings>()
    private val stream =
        object : CameraStream {
            override fun applySettings(settings: CameraSettings) {
                applied += settings
            }

            override fun requestKeyFrame(streamId: String) = Unit

            override fun stopStream() = Unit

            override fun setPreview(surface: Surface?) = Unit
        }
    private val lit = CameraSettings(facing = CameraFacing.CAMERA_FACING_BACK, zoom = 1.7f, light = true)

    @Test
    fun theLightStartsOffAndFollowsThePcWhileTheCameraRuns() =
        runTest {
            coordinator.onMessage(Envelope.Body.CameraStart(CameraStart(settings = lit)))
            assertFalse(coordinator.ui.value.settings.light)
            assertEquals(1.7f, coordinator.ui.value.settings.zoom)

            coordinator.attach(stream)
            coordinator.onMessage(Envelope.Body.CameraSettings(CameraSettingsChange(settings = lit)))
            assertTrue(applied.last().light)
            assertEquals(1.7f, applied.last().zoom, "Between the presets")

            coordinator.changeFromPhone(applied.last().copy(light = false))
            assertFalse(applied.last().light)
        }

    @Test
    fun theLightIsOffAfterTheCameraStopped() =
        runTest {
            coordinator.attach(stream)
            coordinator.changeFromPhone(lit)
            coordinator.report(CameraState.CAMERA_STATE_STOPPED)
            assertFalse(coordinator.ui.value.settings.light)
            assertFalse(coordinator.ui.value.lightAvailable)
        }

    private suspend fun started(
        height: Int = 0,
        video: Int = 0,
    ): Int {
        val format = VideoFormat(width = video * 16 / 9, height = video)
        coordinator.onMessage(
            Envelope.Body.CameraStart(CameraStart(settings = lit.copy(picture_height = height), video = format)),
        )
        return coordinator.ui.value.settings.picture_height
    }

    @Test
    fun takesThePictureSizeFromEitherPlace() =
        runTest {
            assertEquals(2160, started(height = 2160))
            assertEquals(2160, started(video = 2160))
            assertEquals(1080, started(height = 1080, video = 2160))
            assertEquals(1080, started(video = 1080), "An older PC after one that wanted 4K")
        }

    @Test
    fun keepsThePictureSizeWhenAChangeDoesNotNameOne() =
        runTest {
            coordinator.attach(stream)
            coordinator.onMessage(
                Envelope.Body.CameraSettings(CameraSettingsChange(settings = lit.copy(picture_height = 2160))),
            )
            coordinator.onMessage(Envelope.Body.CameraSettings(CameraSettingsChange(settings = lit)))
            assertEquals(2160, applied.last().picture_height)
        }

    @Test
    fun offersZoomUpToEight() {
        assertEquals(8f, CameraSession.maxZoom(Range(0.5f, 30f)))
        assertEquals(4f, CameraSession.maxZoom(Range(1f, 4f)))
    }
}
