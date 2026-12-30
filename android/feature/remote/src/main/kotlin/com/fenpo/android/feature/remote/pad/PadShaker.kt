package com.fenpo.android.feature.remote.pad

import android.content.Context
import android.media.AudioAttributes
import android.os.Build
import android.os.SystemClock
import android.os.VibrationAttributes
import android.os.VibrationEffect
import android.os.Vibrator
import android.os.VibratorManager
import android.view.InputDevice
import com.fenpo.protocol.v1.PadRumble

/** Shakes the phone when the game says so, or the controller connected to it when that one can. */
internal class PadShaker(
    context: Context,
) {
    private val phone: Vibrator = context.getSystemService(VibratorManager::class.java).defaultVibrator
    private val rumbles = PadRumbles()
    private var vibrator = phone

    val shaking: Boolean get() = rumbles.shaking(SystemClock.uptimeMillis())

    /** @param pad The real controller, or `null` without one. */
    fun use(pad: InputDevice?) {
        stop()
        vibrator = pad?.vibratorManager?.defaultVibrator?.takeIf(Vibrator::hasVibrator) ?: phone
    }

    fun rumble(rumble: PadRumble) {
        when (val strength = rumbles.next(rumble, SystemClock.uptimeMillis())) {
            null -> Unit
            0 -> vibrator.cancel()
            else -> shake(strength)
        }
    }

    private fun shake(strength: Int) {
        // A motor that knows only on and off would make a storm of every breeze.
        if (!vibrator.hasAmplitudeControl() && strength < WORTH_IT) {
            vibrator.cancel()
            return
        }
        val amplitude = if (vibrator.hasAmplitudeControl()) strength else VibrationEffect.DEFAULT_AMPLITUDE
        val effect = VibrationEffect.createOneShot(PadRumbles.LASTS_MILLIS, amplitude)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            vibrator.vibrate(effect, VibrationAttributes.createForUsage(VibrationAttributes.USAGE_MEDIA))
        } else {
            @Suppress("DEPRECATION")
            vibrator.vibrate(effect, AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_GAME).build())
        }
    }

    fun stop() {
        rumbles.stop()
        vibrator.cancel()
    }

    private companion object {
        /** About a third of the full strength. */
        const val WORTH_IT = 80
    }
}
