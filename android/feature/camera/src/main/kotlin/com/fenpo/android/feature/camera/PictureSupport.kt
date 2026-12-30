package com.fenpo.android.feature.camera

import android.content.Context
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CameraMetadata
import android.util.Size
import com.fenpo.android.core.media.VideoEncoder
import com.fenpo.protocol.v1.CameraFacing
import com.fenpo.protocol.v1.VideoCodec
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import java.util.concurrent.ConcurrentHashMap

/** What this phone says about 4K: the camera's sizes and speed, and the encoder's. */
internal object PictureSupport {
    /** Whether the main lens of [facing] and the encoder for [codec] take 3840 × 2160 at [fps]. */
    suspend fun takesUhd(
        context: Context,
        facing: CameraFacing,
        codec: VideoCodec = VideoCodec.VIDEO_CODEC_H264,
        fps: Int = DEFAULT_FPS,
    ): Boolean = known[Asked(facing, codec, fps)] ?: find(facing, codec, fps, context)

    private suspend fun find(
        facing: CameraFacing,
        codec: VideoCodec,
        fps: Int,
        context: Context,
    ): Boolean =
        withContext(Dispatchers.Default) {
            val wanted =
                if (facing == CameraFacing.CAMERA_FACING_FRONT) {
                    CameraMetadata.LENS_FACING_FRONT
                } else {
                    CameraMetadata.LENS_FACING_BACK
                }
            runCatching {
                val manager = context.getSystemService(CameraManager::class.java)
                val main =
                    manager.cameraIdList
                        .map(manager::getCameraCharacteristics)
                        .firstOrNull { it.get(CameraCharacteristics.LENS_FACING) == wanted }
                main != null && takesUhd(main, fps) &&
                    VideoEncoder.canEncode(codec, PictureLimit.UHD_WIDTH, PictureLimit.UHD, fps)
            }.onSuccess { known[Asked(facing, codec, fps)] = it }.getOrDefault(false)
        }

    /** Whether one camera gives 4K fast enough. A camera that does not tell its speed says 0. */
    fun takesUhd(
        camera: CameraCharacteristics,
        fps: Int,
    ): Boolean {
        val map = camera.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP) ?: return false
        val size = Size(PictureLimit.UHD_WIDTH, PictureLimit.UHD)
        val offered = map.getOutputSizes(SurfaceTexture::class.java).orEmpty()
        return size in offered &&
            map.getOutputMinFrameDuration(SurfaceTexture::class.java, size) * fps <= SECOND_AND_A_BIT
    }

    private data class Asked(
        val facing: CameraFacing,
        val codec: VideoCodec,
        val fps: Int,
    )

    /** It does not change while the phone runs, and is asked for at every move of the zoom. */
    private val known = ConcurrentHashMap<Asked, Boolean>()

    private const val DEFAULT_FPS = 30

    /** One second in nanoseconds, with 2 % for cameras that round. */
    private const val SECOND_AND_A_BIT = 1_020_000_000L
}
