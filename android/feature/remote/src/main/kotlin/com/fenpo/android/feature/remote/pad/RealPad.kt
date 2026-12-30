package com.fenpo.android.feature.remote.pad

import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent
import com.fenpo.protocol.v1.PadButton

/**
 * What a controller connected to the phone holds. Android names the buttons after their place on an Xbox
 * controller, whatever is printed on them, which is what the PC wants too.
 */
internal class RealPad {
    private val keys = mutableSetOf<Int>()
    private var axes = PadReading.REST

    val reading: PadReading
        get() {
            val bits = keys.fold(0) { bits, key -> bits or (BUTTONS[key]?.value ?: 0) }
            return axes +
                PadReading(
                    buttons = bits,
                    // With an axis for it the key only says "half way", and the axis knows better.
                    leftTrigger = trigger(axes.leftTrigger, KeyEvent.KEYCODE_BUTTON_L2),
                    rightTrigger = trigger(axes.rightTrigger, KeyEvent.KEYCODE_BUTTON_R2),
                )
        }

    private fun trigger(
        axis: Float,
        key: Int,
    ) = if (axis == 0f && key in keys) 1f else axis

    /** @return `false` for a key that is no button of a controller. */
    fun key(
        code: Int,
        down: Boolean,
    ): Boolean {
        if (code !in BUTTONS && code != KeyEvent.KEYCODE_BUTTON_L2 && code != KeyEvent.KEYCODE_BUTTON_R2) return false
        if (down) keys += code else keys -= code
        return true
    }

    /**
     * @param axis The value of a `MotionEvent.AXIS_…`; 0 for one the controller does not have.
     * @param flat How far from the middle a stick may rest.
     */
    fun axes(
        flat: Float = 0f,
        axis: (Int) -> Float,
    ) {
        val deadZone = if (flat in MIN_DEAD_ZONE..MAX_DEAD_ZONE) flat else MIN_DEAD_ZONE
        val left = StickTilt.of(axis(MotionEvent.AXIS_X), -axis(MotionEvent.AXIS_Y), deadZone)
        val right = StickTilt.of(axis(MotionEvent.AXIS_Z), -axis(MotionEvent.AXIS_RZ), deadZone)
        val across = axis(MotionEvent.AXIS_HAT_X)
        val along = axis(MotionEvent.AXIS_HAT_Y)
        var cross = 0
        if (across < -HAT) cross = cross or PadButton.PAD_BUTTON_LEFT.value
        if (across > HAT) cross = cross or PadButton.PAD_BUTTON_RIGHT.value
        if (along < -HAT) cross = cross or PadButton.PAD_BUTTON_UP.value
        if (along > HAT) cross = cross or PadButton.PAD_BUTTON_DOWN.value
        axes =
            PadReading(
                buttons = cross,
                leftX = left.x,
                leftY = left.y,
                rightX = right.x,
                rightY = right.y,
                leftTrigger = maxOf(axis(MotionEvent.AXIS_LTRIGGER), axis(MotionEvent.AXIS_BRAKE)).within(0f),
                rightTrigger = maxOf(axis(MotionEvent.AXIS_RTRIGGER), axis(MotionEvent.AXIS_GAS)).within(0f),
            )
    }

    fun clear() {
        keys.clear()
        axes = PadReading.REST
    }

    companion object {
        private const val MIN_DEAD_ZONE = 0.1f
        private const val MAX_DEAD_ZONE = 0.3f
        private const val HAT = 0.5f

        private val BUTTONS =
            mapOf(
                KeyEvent.KEYCODE_BUTTON_A to PadButton.PAD_BUTTON_A,
                KeyEvent.KEYCODE_BUTTON_B to PadButton.PAD_BUTTON_B,
                KeyEvent.KEYCODE_BUTTON_X to PadButton.PAD_BUTTON_X,
                KeyEvent.KEYCODE_BUTTON_Y to PadButton.PAD_BUTTON_Y,
                KeyEvent.KEYCODE_BUTTON_L1 to PadButton.PAD_BUTTON_LEFT_SHOULDER,
                KeyEvent.KEYCODE_BUTTON_R1 to PadButton.PAD_BUTTON_RIGHT_SHOULDER,
                KeyEvent.KEYCODE_BUTTON_SELECT to PadButton.PAD_BUTTON_BACK,
                KeyEvent.KEYCODE_BUTTON_START to PadButton.PAD_BUTTON_START,
                KeyEvent.KEYCODE_BUTTON_MODE to PadButton.PAD_BUTTON_GUIDE,
                KeyEvent.KEYCODE_BUTTON_THUMBL to PadButton.PAD_BUTTON_LEFT_STICK,
                KeyEvent.KEYCODE_BUTTON_THUMBR to PadButton.PAD_BUTTON_RIGHT_STICK,
                KeyEvent.KEYCODE_DPAD_UP to PadButton.PAD_BUTTON_UP,
                KeyEvent.KEYCODE_DPAD_DOWN to PadButton.PAD_BUTTON_DOWN,
                KeyEvent.KEYCODE_DPAD_LEFT to PadButton.PAD_BUTTON_LEFT,
                KeyEvent.KEYCODE_DPAD_RIGHT to PadButton.PAD_BUTTON_RIGHT,
            )

        /**
         * Whether [device] is a controller somebody can hold. Some fingerprint readers call themselves a
         * gamepad, but have no A and B.
         */
        fun isPad(device: InputDevice?): Boolean =
            device != null && !device.isVirtual && device.supportsSource(InputDevice.SOURCE_GAMEPAD) &&
                device.hasKeys(KeyEvent.KEYCODE_BUTTON_A, KeyEvent.KEYCODE_BUTTON_B).all { it }
    }
}
