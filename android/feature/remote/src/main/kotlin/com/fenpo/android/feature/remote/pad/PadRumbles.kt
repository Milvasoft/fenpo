package com.fenpo.android.feature.remote.pad

import com.fenpo.protocol.v1.PadRumble
import kotlin.math.abs
import kotlin.math.roundToInt

/**
 * Turns the game's two motors into the one of the phone. The PC says it up to 30 times a second, and
 * starting a phone's motor that often makes it stutter, so only a change starts it anew, or a second
 * gone by. Each start lasts [LASTS_MILLIS]: without another word from the PC it ends by itself.
 */
internal class PadRumbles {
    private var level = 0f
    private var startedAt = 0L

    /** Whether the phone shakes now; a tap would cut it off. */
    fun shaking(nowMillis: Long): Boolean = level > 0f && nowMillis - startedAt < LASTS_MILLIS

    /** @return The strength to start with, 1 to 255; 0 to stop now; `null` to leave everything as it is. */
    fun next(
        rumble: PadRumble,
        nowMillis: Long,
    ): Int? {
        // The quick motor is the smaller one.
        val wanted = maxOf(rumble.strong.within(0f), rumble.weak.within(0f) * QUICK)
        val shaking = shaking(nowMillis)
        if (wanted < LEAST) {
            level = 0f
            return if (shaking) 0 else null
        }
        if (shaking && abs(wanted - level) < CHANGE && nowMillis - startedAt < AGAIN_MILLIS) return null
        level = wanted
        startedAt = nowMillis
        return (wanted * STRONGEST).roundToInt().coerceIn(1, STRONGEST)
    }

    fun stop() {
        level = 0f
    }

    companion object {
        const val LASTS_MILLIS = 2_000L
        private const val AGAIN_MILLIS = 1_000L
        private const val STRONGEST = 255
        private const val QUICK = 0.7f
        private const val LEAST = 0.02f
        private const val CHANGE = 0.06f
    }
}
