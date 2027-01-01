package com.fenpo.android.core.media

import android.media.MediaCodecList
import android.media.MediaFormat

/**
 * What to ask the PC for. A picture that is made smaller there and larger here again blurs its text, so it
 * is asked for in the monitor's own size wherever this device can decode that.
 *
 * @property side The longest side, in pixels.
 * @property fps Pictures a second.
 */
data class VideoLimits(
    val side: Int,
    val fps: Int,
) {
    companion object {
        /** What every device decodes. */
        const val USUAL_SIDE = 1920
        private const val LARGE_SIDE = 2560

        /** 4K, the most the PC sends. */
        const val MOST_SIDE = 3840
        private const val LARGE_FPS = 60

        /** Monitors are 16:10 at the tallest, or so wide that they have fewer pixels. */
        private const val ACROSS = 16
        private const val DOWN = 10

        /** @param longest The display's longer side: more than it shows is only good for enlarging. */
        fun of(
            longest: Int,
            fps: Int,
        ): VideoLimits = choose(longest, fps, decoder()::invoke)

        internal fun choose(
            longest: Int,
            fps: Int,
            decodes: (width: Int, height: Int, fps: Int) -> Boolean,
        ): VideoLimits {
            fun can(
                side: Int,
                rate: Int,
            ) = decodes(side, side * DOWN / ACROSS, rate)
            val side =
                listOf(MOST_SIDE, LARGE_SIDE)
                    .filter { it == LARGE_SIDE || longest > LARGE_SIDE }
                    .firstOrNull { can(it, LARGE_FPS) } ?: USUAL_SIDE
            // Above 2560 the PC sends 60 at most.
            return VideoLimits(side, if (side == USUAL_SIDE || can(LARGE_SIDE, fps)) fps else LARGE_FPS)
        }

        private fun decoder(): (Int, Int, Int) -> Boolean {
            val type = MediaFormat.MIMETYPE_VIDEO_AVC
            val video =
                runCatching {
                    MediaCodecList(MediaCodecList.REGULAR_CODECS)
                        .codecInfos
                        .firstOrNull { !it.isEncoder && type in it.supportedTypes }
                        ?.getCapabilitiesForType(type)
                        ?.videoCapabilities
                }.getOrNull()
            return { width, height, fps -> video?.areSizeAndRateSupported(width, height, fps.toDouble()) == true }
        }
    }
}
