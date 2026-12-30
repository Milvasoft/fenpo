package com.fenpo.android.feature.remote.pad

import com.fenpo.protocol.v1.PadButton
import kotlin.math.abs
import kotlin.math.hypot

/** A button or a group of buttons that belongs to one finger until it is lifted. */
internal enum class PadPart {
    FACE,
    CROSS,
    LEFT_SHOULDERS,
    RIGHT_SHOULDERS,
    LEFT_CLICK,
    RIGHT_CLICK,
    BACK,
    GUIDE,
    START,
    LEFT_STICK,
    RIGHT_STICK,
}

/** One button on the screen; the middle and the size in pixels. */
internal data class PadSpot(
    val part: PadPart,
    val hold: PadReading,
    val x: Float,
    val y: Float,
    val width: Float,
    val height: Float = width,
) {
    fun reaches(
        atX: Float,
        atY: Float,
        slack: Float,
    ): Boolean = abs(atX - x) <= width / 2 + slack && abs(atY - y) <= height / 2 + slack

    fun distance(
        atX: Float,
        atY: Float,
    ): Float = hypot(atX - x, atY - y)
}

/**
 * Where everything lies on a screen of [width] by [height] pixels, all of it under two thumbs: the left
 * half and the right half are tied to their edge, and on a tablet the whole sits lower than the middle,
 * where the hands are, instead of growing with the screen.
 *
 * @param dp Pixels of a dp.
 */
internal class PadLayout(
    val width: Float,
    val height: Float,
    dp: Float,
) {
    /** Pixels of one unit; the drawing is made for a small phone, 360 units high. */
    val unit: Float =
        minOf(height / (HEIGHT * dp), width / (WIDTH * dp)).coerceIn(MIN_SCALE, MAX_SCALE) * dp
    private val top = maxOf(0f, height - HEIGHT * unit) * LOWER

    private fun left(units: Float) = units * unit

    private fun right(units: Float) = width - units * unit

    private fun down(units: Float) = top + units * unit

    val stickRadius = STICK * unit

    /** Where the sticks are drawn while no finger is on them. */
    val leftStick = left(OUTER) to down(HIGH)
    val rightStick = right(INNER) to down(LOW)

    val cross =
        PadSpot(PadPart.CROSS, PadReading.REST, left(INNER), down(LOW), CROSS * unit)

    private val face =
        listOf(
            faceButton(PadButton.PAD_BUTTON_A, 0f, 1f),
            faceButton(PadButton.PAD_BUTTON_B, 1f, 0f),
            faceButton(PadButton.PAD_BUTTON_X, -1f, 0f),
            faceButton(PadButton.PAD_BUTTON_Y, 0f, -1f),
        )

    private fun faceButton(
        button: PadButton,
        toRight: Float,
        toBottom: Float,
    ) = PadSpot(
        PadPart.FACE,
        held(button),
        right(FACE_IN) + toRight * FACE_APART * unit,
        down(HIGH) + toBottom * FACE_APART * unit,
        FACE * unit,
    )

    private val leftShoulders =
        listOf(
            shoulder(PadPart.LEFT_SHOULDERS, PadReading(leftTrigger = 1f), left(TRIGGER_IN)),
            shoulder(PadPart.LEFT_SHOULDERS, held(PadButton.PAD_BUTTON_LEFT_SHOULDER), left(SHOULDER_IN)),
        )
    private val rightShoulders =
        listOf(
            shoulder(PadPart.RIGHT_SHOULDERS, PadReading(rightTrigger = 1f), right(TRIGGER_IN)),
            shoulder(PadPart.RIGHT_SHOULDERS, held(PadButton.PAD_BUTTON_RIGHT_SHOULDER), right(SHOULDER_IN)),
        )

    private fun shoulder(
        part: PadPart,
        hold: PadReading,
        x: Float,
    ) = PadSpot(part, hold, x, down(ROW), SHOULDER * unit, SHOULDER_HIGH * unit)

    private val singles =
        listOf(
            single(PadPart.LEFT_CLICK, PadButton.PAD_BUTTON_LEFT_STICK, left(OUTER), CLICK_DOWN),
            single(PadPart.RIGHT_CLICK, PadButton.PAD_BUTTON_RIGHT_STICK, right(OUTER), CLICK_DOWN),
            single(PadPart.BACK, PadButton.PAD_BUTTON_BACK, width / 2 - MIDDLE_APART * unit, ROW),
            single(PadPart.GUIDE, PadButton.PAD_BUTTON_GUIDE, width / 2, ROW),
            single(PadPart.START, PadButton.PAD_BUTTON_START, width / 2 + MIDDLE_APART * unit, ROW),
        )

    private fun single(
        part: PadPart,
        button: PadButton,
        x: Float,
        y: Float,
    ) = PadSpot(part, held(button), x, down(y), SMALL * unit)

    /** Every button but the cross. */
    val buttons: List<PadSpot> = face + leftShoulders + rightShoulders + singles

    /** Left, top, right and bottom of the free place in the middle, for what the app has to say. */
    val middle = floatArrayOf(left(MIDDLE_LEFT), down(MIDDLE_TOP), right(MIDDLE_LEFT), down(MIDDLE_BOTTOM))

    /** What a finger that comes down here holds: a button near it, else the stick of its half. */
    fun partAt(
        x: Float,
        y: Float,
    ): PadPart {
        val near = (buttons + cross).filter { it.reaches(x, y, SLACK * unit) }.minByOrNull { it.distance(x, y) }
        return near?.part ?: if (x < width / 2) PadPart.LEFT_STICK else PadPart.RIGHT_STICK
    }

    /**
     * What a finger on [part] presses now. It may slide within its group: over the cross, from one of the
     * four buttons to the next and, between two of them, on both.
     */
    fun held(
        part: PadPart,
        x: Float,
        y: Float,
    ): PadReading =
        when (part) {
            PadPart.CROSS -> {
                PadReading(buttons = crossAt(x - cross.x, y - cross.y))
            }

            PadPart.FACE -> {
                val nearest = face.minBy { it.distance(x, y) }
                val both = face.filter { it === nearest || it.distance(x, y) <= FACE * unit * BOTH }
                PadReading(buttons = both.fold(0) { bits, spot -> bits or spot.hold.buttons })
            }

            PadPart.LEFT_SHOULDERS -> {
                leftShoulders.minBy { abs(it.x - x) }.hold
            }

            PadPart.RIGHT_SHOULDERS -> {
                rightShoulders.minBy { abs(it.x - x) }.hold
            }

            PadPart.LEFT_STICK, PadPart.RIGHT_STICK -> {
                PadReading.REST
            }

            else -> {
                singles.first { it.part == part }.hold
            }
        }

    /** Eight directions of the same width; the middle is none. */
    private fun crossAt(
        dx: Float,
        dy: Float,
    ): Int {
        if (hypot(dx, dy) < CROSS_MIDDLE * unit) return 0
        var bits = 0
        if (abs(dx) > abs(dy) * SLANT) {
            bits = (if (dx > 0) PadButton.PAD_BUTTON_RIGHT else PadButton.PAD_BUTTON_LEFT).value
        }
        if (abs(dy) > abs(dx) * SLANT) {
            bits = bits or (if (dy > 0) PadButton.PAD_BUTTON_DOWN else PadButton.PAD_BUTTON_UP).value
        }
        return bits
    }

    private companion object {
        const val WIDTH = 610f
        const val HEIGHT = 360f
        const val MIN_SCALE = 0.6f

        /** A thumb does not grow with the screen. */
        const val MAX_SCALE = 1.35f
        const val LOWER = 0.65f

        // In units, from the edge of the half or from the top.
        const val OUTER = 96f
        const val INNER = 232f
        const val HIGH = 166f
        const val LOW = 276f
        const val ROW = 32f
        const val CLICK_DOWN = 302f
        const val STICK = 56f
        const val CROSS = 124f
        const val CROSS_MIDDLE = 11f
        const val FACE_IN = 98f
        const val FACE = 56f
        const val FACE_APART = 46f
        const val TRIGGER_IN = 50f
        const val SHOULDER_IN = 142f
        const val SHOULDER = 84f
        const val SHOULDER_HIGH = 48f
        const val SMALL = 42f
        const val MIDDLE_APART = 58f
        const val MIDDLE_LEFT = 178f
        const val MIDDLE_TOP = 64f
        const val MIDDLE_BOTTOM = 208f

        /** Fingers are not exact; this far beside a button still counts. */
        const val SLACK = 6f

        /** Part of a button's size around its middle where it is pressed together with its neighbour. */
        const val BOTH = 0.63f

        /** The tangent of 22.5 degrees. */
        const val SLANT = 0.414f

        fun held(button: PadButton) = PadReading(buttons = button.value)
    }
}
