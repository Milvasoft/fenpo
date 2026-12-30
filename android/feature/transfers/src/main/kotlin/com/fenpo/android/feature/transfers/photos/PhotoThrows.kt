package com.fenpo.android.feature.transfers.photos

import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import com.fenpo.protocol.v1.PhotoThrow
import kotlin.math.abs
import kotlin.math.atan2
import kotlin.math.hypot

/**
 * What a finger that let go of a photo meant, and how the photo flies. Everything is in pixels of the whole
 * screen, with y growing downwards as Android has it. Pure.
 */
internal object PhotoThrows {
    /** Slower than this, in screen heights a second, the photo was only moved. */
    const val SLOWEST = 0.9f

    /** How the photo goes when the user pressed its button. */
    const val BUTTON_SPEED = 2.2f

    /** Flatter than this it was a swipe to the next photo. */
    private const val FLATTEST = 65f

    private const val MIN_SPEED = 0.5f
    private const val MAX_SPEED = 8f

    /**
     * @param centre The middle of the photo when the finger let go.
     * @param velocity The finger's, in pixels a second.
     * @return `null` when the photo is to go back to its place.
     */
    fun of(
        centre: Offset,
        velocity: Offset,
        screen: Size,
    ): PhotoThrow? {
        if (velocity.y >= 0f || screen.isEmpty()) return null
        val speed = hypot(velocity.x, velocity.y) / screen.height
        val angle = Math.toDegrees(atan2(velocity.x, -velocity.y).toDouble()).toFloat()
        if (speed < SLOWEST || abs(angle) > FLATTEST) return null
        // Straight on from where it was let go to the top edge.
        val x = centre.x + velocity.x * (centre.y.coerceAtLeast(0f) / -velocity.y)
        return PhotoThrow(
            x = (x / screen.width).coerceIn(0f, 1f),
            angle = angle,
            speed = speed.coerceIn(MIN_SPEED, MAX_SPEED),
        )
    }

    /** The velocity the photo is drawn with: the finger's direction, not faster than the PC is told. */
    fun flight(
        velocity: Offset,
        thrown: PhotoThrow,
        screen: Size,
    ): Offset = velocity * (thrown.speed * screen.height / hypot(velocity.x, velocity.y))

    /** Seconds until all of [photo] is outside the screen, over its top or a side. */
    fun timeToLeave(
        photo: Rect,
        velocity: Offset,
        screen: Size,
    ): Float {
        val up = if (velocity.y < 0f) photo.bottom / -velocity.y else Float.MAX_VALUE
        val aside =
            when {
                velocity.x > 0f -> (screen.width - photo.left) / velocity.x
                velocity.x < 0f -> photo.right / -velocity.x
                else -> Float.MAX_VALUE
            }
        return minOf(up, aside).coerceAtLeast(0f)
    }
}
