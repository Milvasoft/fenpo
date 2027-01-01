package com.fenpo.android.feature.remote.pcscreen

import androidx.compose.animation.core.AnimationState
import androidx.compose.animation.core.VectorConverter
import androidx.compose.animation.core.animateDecay
import androidx.compose.animation.splineBasedDecay
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.input.pointer.util.VelocityTracker
import androidx.compose.ui.unit.Density
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.launch

/**
 * Scrolling that runs on when the fingers leave, as everywhere else on Android.
 *
 * @param scope With a frame clock.
 * @param runsOn Asked when the fingers leave; `false` ends it there.
 * @param scroll Takes how far the content goes, in pixels of the view.
 */
internal class Glide(
    private val scope: CoroutineScope,
    density: Density,
    private val runsOn: () -> Boolean = { true },
    private val scroll: (Offset) -> Unit,
) {
    private val decay = splineBasedDecay<Offset>(density)
    private var tracker = VelocityTracker()
    private var way = Offset.Zero
    private var moved = 0L
    private var running: Job? = null

    /** The fingers lie again: what ran on stands still. */
    fun stop() {
        running?.cancel()
        running = null
        tracker = VelocityTracker()
        way = Offset.Zero
    }

    /** The fingers moved by [by] at [uptimeMs]. */
    fun move(
        uptimeMs: Long,
        by: Offset,
    ) {
        if (running != null) stop()
        // The event that lifts the fingers moves nothing, and would count as having stood still.
        if (by.getDistance() == 0f) return
        way += by
        moved = uptimeMs
        tracker.addPosition(uptimeMs, way)
        scroll(by)
    }

    /**
     * The fingers left at [uptimeMs]; those that rested before that leave the content where it is.
     *
     * @param rests After how long without moving they did.
     */
    fun letGo(
        uptimeMs: Long,
        rests: Long = RESTS,
    ) {
        val velocity = tracker.calculateVelocity()
        val rested = uptimeMs - moved > rests
        stop()
        if (rested || !runsOn()) return
        val speed = Offset(velocity.x, velocity.y)
        if (!speed.isValid() || speed.getDistance() < LEAST_SPEED) return
        running =
            scope.launch {
                var before = Offset.Zero
                AnimationState(Offset.VectorConverter, Offset.Zero, speed).animateDecay(decay) {
                    scroll(value - before)
                    before = value
                }
            }
    }

    companion object {
        /** A touchpad takes a moment to tell that the fingers are gone. */
        const val TOUCHPAD_RESTS = 150L

        /** In pixels a second; less is a finger that was lifted, not flicked. */
        private const val LEAST_SPEED = 150f

        /** Two fingers do not leave at the same moment. */
        private const val RESTS = 80L
    }
}
