package com.fenpo.android.feature.remote.pad

import com.fenpo.protocol.v1.PadState
import kotlin.math.hypot

/**
 * Everything the controller holds at one moment: `PadButton` bits, both sticks (-1 to 1, right and up
 * are positive) and both triggers (0 to 1).
 */
internal data class PadReading(
    val buttons: Int = 0,
    val leftX: Float = 0f,
    val leftY: Float = 0f,
    val rightX: Float = 0f,
    val rightY: Float = 0f,
    val leftTrigger: Float = 0f,
    val rightTrigger: Float = 0f,
) {
    /** Nothing is held and both sticks are in the middle. */
    val resting: Boolean get() = this == REST

    /** Two hands on it, on the screen and on a real controller: buttons add up, the farther stick counts. */
    operator fun plus(other: PadReading): PadReading {
        val left = if (hypot(other.leftX, other.leftY) > hypot(leftX, leftY)) other else this
        val right = if (hypot(other.rightX, other.rightY) > hypot(rightX, rightY)) other else this
        return PadReading(
            buttons = buttons or other.buttons,
            leftX = left.leftX,
            leftY = left.leftY,
            rightX = right.rightX,
            rightY = right.rightY,
            leftTrigger = maxOf(leftTrigger, other.leftTrigger),
            rightTrigger = maxOf(rightTrigger, other.rightTrigger),
        )
    }

    /** Whether something is down here that was not in [before]; sticks do not count. */
    fun pressedSince(before: PadReading): Boolean =
        buttons and before.buttons.inv() != 0 ||
            (leftTrigger > 0f && before.leftTrigger == 0f) ||
            (rightTrigger > 0f && before.rightTrigger == 0f)

    fun toState(): PadState =
        PadState(
            buttons = buttons and ALL_BUTTONS,
            left_x = leftX.within(-1f),
            left_y = leftY.within(-1f),
            right_x = rightX.within(-1f),
            right_y = rightY.within(-1f),
            left_trigger = leftTrigger.within(0f),
            right_trigger = rightTrigger.within(0f),
        )

    companion object {
        val REST = PadReading()

        /** The fifteen bits the protocol knows. */
        const val ALL_BUTTONS = 0x7FFF
    }
}

/** Between [from] and 1; what is no number is 0. */
internal fun Float.within(from: Float): Float = if (isNaN()) 0f else coerceIn(from, 1f)

/** Where a stick stands; the maths is the same for a finger and for a real stick. */
internal data class StickTilt(
    val x: Float,
    val y: Float,
) {
    companion object {
        val MIDDLE = StickTilt(0f, 0f)

        /**
         * @param right How far to the right, 1 is as far as it goes.
         * @param up How far up.
         * @param deadZone Part of the way around the middle that counts as the middle. Right behind it
         *   the stick begins at 0, so slow movements stay possible.
         */
        fun of(
            right: Float,
            up: Float,
            deadZone: Float,
        ): StickTilt {
            val way = hypot(right, up)
            // Also when it is no number.
            if (!(way > deadZone) || way.isInfinite()) return MIDDLE
            val length = ((way - deadZone) / (1f - deadZone)).coerceAtMost(1f)
            return StickTilt(right / way * length, up / way * length)
        }
    }
}
