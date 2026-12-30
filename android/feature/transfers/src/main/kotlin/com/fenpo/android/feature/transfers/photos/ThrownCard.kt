package com.fenpo.android.feature.transfers.photos

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.VectorConverter
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.tween
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.awaitVerticalTouchSlopOrCancellation
import androidx.compose.foundation.gestures.drag
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Rect
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.input.pointer.positionChange
import androidx.compose.ui.input.pointer.util.VelocityTracker
import androidx.compose.ui.input.pointer.util.addPointerInputChange
import com.fenpo.android.core.connection.photos.LatestPhoto
import com.fenpo.protocol.v1.PhotoThrow
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch
import kotlin.math.roundToInt

/**
 * A photo the finger has taken out of the row, or that is on its way out of the screen.
 *
 * @property home Its place in the row, in the window.
 */
internal data class LooseCard(
    val photo: LatestPhoto,
    val picture: ImageBitmap,
    val home: Rect,
)

/**
 * The photo in the user's hand. While it is loose the screen draws it over everything else, because the row
 * would cut it off at its own edge. The animations follow the phone's animation scale: with animations
 * removed the photo is gone, or back, at once.
 *
 * @param scope The composition's, which carries that scale.
 */
@Stable
internal class ThrowState(
    private val scope: CoroutineScope,
    private val onThrow: (LatestPhoto, PhotoThrow) -> Unit,
    private val tick: () -> Unit,
) {
    var card: LooseCard? by mutableStateOf(null)
        private set

    /** The whole window: the way out ends at its edge, not at the app bar's. */
    var screen = Size.Zero

    /** How far it is from its place. */
    var offset by mutableStateOf(Offset.Zero)
        private set

    private var moving: Job? = null
    private var leaving = false

    fun take(next: LooseCard): Boolean {
        if (leaving) return false
        moving?.cancel()
        // Caught on its way back it goes on from there.
        if (card?.photo != next.photo) offset = Offset.Zero
        card = next
        return true
    }

    fun drag(by: Offset) {
        offset += by
    }

    fun release(velocity: Offset) {
        val loose = card ?: return
        val thrown = PhotoThrows.of(loose.home.center + offset, velocity, screen)
        if (thrown == null) {
            moving =
                scope.launch {
                    Animatable(offset, Offset.VectorConverter).animateTo(
                        Offset.Zero,
                        spring(Spring.DampingRatioLowBouncy, Spring.StiffnessMediumLow),
                        initialVelocity = velocity,
                    ) { offset = value }
                    card = null
                }
        } else {
            leave(loose, PhotoThrows.flight(velocity, thrown, screen), thrown)
        }
    }

    /** The button on the card: the same way out, straight up. */
    fun send(next: LooseCard) {
        if (screen.isEmpty() || !take(next)) return
        val velocity = Offset(0f, -PhotoThrows.BUTTON_SPEED * screen.height)
        PhotoThrows.of(next.home.center, velocity, screen)?.let { leave(next, velocity, it) }
    }

    private fun leave(
        loose: LooseCard,
        velocity: Offset,
        thrown: PhotoThrow,
    ) {
        leaving = true
        tick()
        // Now, not when it is gone: the PC needs that moment to have it fly in.
        onThrow(loose.photo, thrown)
        moving?.cancel()
        moving =
            scope.launch {
                val seconds = PhotoThrows.timeToLeave(loose.home.translate(offset), velocity, screen)
                Animatable(offset, Offset.VectorConverter).animateTo(
                    offset + velocity * seconds,
                    tween((seconds * MILLIS).roundToInt(), easing = LinearEasing),
                ) { offset = value }
                card = null
                offset = Offset.Zero
                leaving = false
            }
    }

    private companion object {
        const val MILLIS = 1000
    }
}

/**
 * Lets a photo be pulled up out of its row; sideways the row keeps the finger.
 *
 * @param card The card with its place now; `null` while it has no picture yet.
 */
internal fun Modifier.throwable(
    key: Any?,
    state: ThrowState,
    card: () -> LooseCard?,
): Modifier =
    pointerInput(key, state) {
        awaitEachGesture {
            val down = awaitFirstDown(requireUnconsumed = false)
            val tracker = VelocityTracker()
            tracker.addPointerInputChange(down)
            var first = Offset.Zero
            val start =
                awaitVerticalTouchSlopOrCancellation(down.id) { change, over ->
                    if (over < 0f) {
                        change.consume()
                        first = Offset(0f, over)
                    }
                } ?: return@awaitEachGesture
            val taken = card() ?: return@awaitEachGesture
            if (!state.take(taken)) return@awaitEachGesture
            tracker.addPointerInputChange(start)
            state.drag(first)
            val released =
                drag(start.id) { change ->
                    tracker.addPointerInputChange(change)
                    state.drag(change.positionChange())
                    change.consume()
                }
            val velocity = if (released) tracker.calculateVelocity() else null
            state.release(velocity?.let { Offset(it.x, it.y) } ?: Offset.Zero)
        }
    }
