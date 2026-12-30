package com.fenpo.android.feature.remote.pcscreen

import kotlin.math.abs
import kotlin.math.roundToInt

/** The size of a screen the PC adds for this phone. */
internal data class ScreenArea(
    val width: Int,
    val height: Int,
) {
    companion object {
        /** What the PC sends at most, and H.264 needs whole blocks of two. */
        private const val LONGEST = 1920
        private const val SHORTEST = 320

        /** The PC picks the nearest of the sizes its driver knows; nobody sees so little stretching. */
        private const val ALIKE = 0.08f

        /**
         * The phone's drawing area of [width] by [height] pixels, made smaller where it is more than the PC
         * sends, in the same shape; `null` for one nobody can work on, as before the first layout.
         */
        fun of(
            width: Int,
            height: Int,
        ): ScreenArea? {
            val longest = maxOf(width, height)
            if (width <= 0 || height <= 0) return null
            val scale = minOf(1f, LONGEST.toFloat() / longest)

            fun even(side: Int) = (side * scale / 2).roundToInt() * 2
            return ScreenArea(even(width), even(height)).takeIf { minOf(it.width, it.height) >= SHORTEST }
        }

        /** Whether a picture of this shape can fill the view without bars and without looking stretched. */
        fun alike(
            width: Int,
            height: Int,
            viewWidth: Int,
            viewHeight: Int,
        ): Boolean {
            if (minOf(width, height, viewWidth, viewHeight) <= 0) return false
            val picture = width.toFloat() / height
            val view = viewWidth.toFloat() / viewHeight
            return abs(picture / view - 1) <= ALIKE
        }
    }
}
