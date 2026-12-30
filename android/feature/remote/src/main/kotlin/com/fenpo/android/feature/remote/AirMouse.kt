package com.fenpo.android.feature.remote

import android.content.Context
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import kotlin.math.abs

/**
 * The phone as a pointer in the air: while [start]ed, turning it left, right, up or down moves the
 * PC's pointer the same way. Uses the gyroscope, which needs no permission.
 *
 * @param onMove Gets the way in the touchpad's pixels.
 */
class AirMouse(
    context: Context,
    private val onMove: (Float, Float) -> Unit,
) {
    private val sensors = context.getSystemService(SensorManager::class.java)
    private val gyroscope: Sensor? = sensors?.getDefaultSensor(Sensor.TYPE_GYROSCOPE)
    private var last = 0L

    /** Whether this phone can do it. */
    val available: Boolean get() = gyroscope != null

    private val listener =
        object : SensorEventListener {
            override fun onSensorChanged(event: SensorEvent) {
                val seconds = if (last == 0L) 0f else (event.timestamp - last) / NANOS_PER_SECOND
                last = event.timestamp
                val (dx, dy) = way(event.values[0], event.values[2], seconds)
                if (dx != 0f || dy != 0f) onMove(dx, dy)
            }

            override fun onAccuracyChanged(
                sensor: Sensor?,
                accuracy: Int,
            ) = Unit
        }

    fun start() {
        last = 0L
        gyroscope?.let { sensors?.registerListener(listener, it, SensorManager.SENSOR_DELAY_GAME) }
    }

    fun stop() {
        sensors?.unregisterListener(listener)
    }

    companion object {
        private const val NANOS_PER_SECOND = 1_000_000_000f

        /** Slower turns are the hand trembling. */
        private const val STILL = 0.03f

        /** Pixels for a turn of one radian: about 30 degrees cross a screen. */
        private const val PIXELS_PER_RADIAN = 1400f

        /** A longer gap between two readings is not one movement. */
        private const val LONGEST = 0.1f

        /**
         * How far the pointer goes for a turn of [aroundX] and [aroundZ] radians a second, counted as
         * Android does: counterclockwise is positive, x to the right and z out of the screen.
         */
        internal fun way(
            aroundX: Float,
            aroundZ: Float,
            seconds: Float,
        ): Pair<Float, Float> {
            if (seconds <= 0f || seconds > LONGEST) return 0f to 0f

            fun pixels(turn: Float) = if (abs(turn) < STILL) 0f else -turn * seconds * PIXELS_PER_RADIAN
            return pixels(aroundZ) to pixels(aroundX)
        }
    }
}
