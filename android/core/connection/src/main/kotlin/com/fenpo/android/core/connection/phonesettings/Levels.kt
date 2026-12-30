package com.fenpo.android.core.connection.phonesettings

import kotlin.math.exp
import kotlin.math.ln
import kotlin.math.roundToInt
import kotlin.math.sqrt

/** Between percent and what Android counts in. */
internal object Levels {
    /** A volume of [min] to [max] steps as percent; 0 only for the lowest. */
    fun percentOf(
        step: Int,
        min: Int,
        max: Int,
    ): Int {
        if (max <= min) return 0
        return ((step - min).coerceIn(0, max - min) * 100f / (max - min)).roundToInt()
    }

    fun stepOf(
        percent: Int,
        min: Int,
        max: Int,
    ): Int {
        if (max <= min) return min
        val step = min + (percent.coerceIn(0, 100) * (max - min) / 100f).roundToInt()
        // A little sound is not no sound.
        return if (percent > 0) maxOf(step, min + 1) else step
    }

    /**
     * The place of Android's own brightness slider for the stored value. Eyes see small steps in the dark,
     * so the slider follows the hybrid log-gamma curve and not the value.
     */
    fun sliderOf(brightness: Int): Int {
        val light = (brightness.coerceIn(DARKEST, BRIGHTEST) - DARKEST) * RANGE / (BRIGHTEST - DARKEST)
        val place = if (light <= 1) sqrt(light) * HALF else A * ln(light - B) + C
        return (place * 100).roundToInt().coerceIn(0, 100)
    }

    fun brightnessOf(slider: Int): Int {
        val place = slider.coerceIn(0, 100) / 100f
        val light = if (place <= HALF) (place / HALF) * (place / HALF) else exp((place - C) / A) + B
        return (DARKEST + light.coerceIn(0f, RANGE) / RANGE * (BRIGHTEST - DARKEST)).roundToInt()
    }

    private const val DARKEST = 1
    private const val BRIGHTEST = 255

    // ITU-R BT.2100, hybrid log-gamma.
    private const val HALF = 0.5f
    private const val A = 0.17883277f
    private const val B = 0.28466892f
    private const val C = 0.55991073f
    private const val RANGE = 12f
}
