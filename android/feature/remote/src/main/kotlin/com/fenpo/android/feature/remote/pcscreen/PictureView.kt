package com.fenpo.android.feature.remote.pcscreen

import androidx.compose.ui.geometry.Offset

/**
 * How the PC's picture lies in the view: fitted, enlarged by [zoom] and moved by [panX], [panY] from the
 * middle. All lengths in pixels of the view.
 */
internal data class PictureView(
    val viewWidth: Float,
    val viewHeight: Float,
    val pictureWidth: Float,
    val pictureHeight: Float,
    val zoom: Float = 1f,
    val panX: Float = 0f,
    val panY: Float = 0f,
) {
    private val fit =
        if (pictureWidth > 0 && pictureHeight > 0) minOf(viewWidth / pictureWidth, viewHeight / pictureHeight) else 0f

    /** The picture's size without [zoom]. */
    val fittedWidth = pictureWidth * fit
    val fittedHeight = pictureHeight * fit

    private val left get() = (viewWidth - fittedWidth * zoom) / 2 + panX
    private val top get() = (viewHeight - fittedHeight * zoom) / 2 + panY

    /** The place under a finger as parts of the picture, or `null` beside it. */
    fun placeAt(
        x: Float,
        y: Float,
    ): Pair<Float, Float>? {
        if (fit <= 0) return null
        val across = (x - left) / (fittedWidth * zoom)
        val down = (y - top) / (fittedHeight * zoom)
        return (across to down).takeIf { across in 0f..1f && down in 0f..1f }
    }

    /** How far [by] goes on the picture, as parts of it. */
    fun partsOf(by: Offset): Offset =
        if (fit <= 0) Offset.Zero else Offset(by.x / (fittedWidth * zoom), by.y / (fittedHeight * zoom))

    /** The nearest place of the picture, for a finger that left it while dragging. */
    fun nearestTo(
        x: Float,
        y: Float,
    ): Pair<Float, Float> {
        if (fit <= 0) return 0f to 0f
        return ((x - left) / (fittedWidth * zoom)).coerceIn(0f, 1f) to
            ((y - top) / (fittedHeight * zoom)).coerceIn(0f, 1f)
    }

    /** Enlarged by [factor] around the place under the fingers, which stays there. */
    fun zoomed(
        factor: Float,
        x: Float,
        y: Float,
    ): PictureView {
        val next = (zoom * factor).coerceIn(1f, MAX_ZOOM)
        val real = next / zoom
        val fromMiddleX = x - viewWidth / 2
        val fromMiddleY = y - viewHeight / 2
        return copy(
            zoom = next,
            panX = fromMiddleX - (fromMiddleX - panX) * real,
            panY = fromMiddleY - (fromMiddleY - panY) * real,
        ).kept()
    }

    fun moved(
        dx: Float,
        dy: Float,
    ): PictureView = copy(panX = panX + dx, panY = panY + dy).kept()

    /** Moved just as far as needed for [place] to be seen with some room around it. */
    fun showing(place: Pair<Float, Float>): PictureView {
        val x = left + place.first * fittedWidth * zoom
        val y = top + place.second * fittedHeight * zoom
        val roomX = viewWidth * ROOM
        val roomY = viewHeight * ROOM
        return moved(x.coerceIn(roomX, viewWidth - roomX) - x, y.coerceIn(roomY, viewHeight - roomY) - y)
    }

    /** Where the pointer at [place] goes when a finger moves by [dx], [dy]: finer the larger the picture is. */
    fun pushed(
        place: Pair<Float, Float>,
        dx: Float,
        dy: Float,
    ): Pair<Float, Float> {
        if (fit <= 0) return place
        return (place.first + dx * POINTER_SPEED / (fittedWidth * zoom)).coerceIn(0f, 1f) to
            (place.second + dy * POINTER_SPEED / (fittedHeight * zoom)).coerceIn(0f, 1f)
    }

    /** The same picture in a view of another size: the keyboard came, or the phone was turned. */
    fun inView(
        width: Float,
        height: Float,
    ): PictureView = copy(viewWidth = width, viewHeight = height).kept()

    /** No empty strip where picture could be. */
    private fun kept(): PictureView {
        val spareX = maxOf(0f, (fittedWidth * zoom - viewWidth) / 2)
        val spareY = maxOf(0f, (fittedHeight * zoom - viewHeight) / 2)
        // Plus zero, as -0 is not equal to 0.
        return copy(panX = panX.coerceIn(-spareX, spareX) + 0f, panY = panY.coerceIn(-spareY, spareY) + 0f)
    }

    companion object {
        const val MAX_ZOOM = 6f

        /** Part of the view kept between the pointer and its edge. */
        private const val ROOM = 0.15f
        private const val POINTER_SPEED = 1.4f
    }
}

/** What two fingers do; decided once they have moved enough, then kept until they are lifted. */
internal enum class TwoFingers {
    UNDECIDED,
    SCROLL,
    ZOOM,
    ;

    companion object {
        /**
         * @param spread How much farther apart the fingers are than at first, in pixels.
         * @param way How far they went together.
         */
        fun of(
            spread: Float,
            way: Float,
            slop: Float,
        ): TwoFingers =
            when {
                kotlin.math.abs(spread) <= slop && way <= slop -> UNDECIDED
                kotlin.math.abs(spread) > way -> ZOOM
                else -> SCROLL
            }
    }
}
