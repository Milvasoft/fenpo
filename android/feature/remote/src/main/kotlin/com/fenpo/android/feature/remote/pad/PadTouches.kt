package com.fenpo.android.feature.remote.pad

import com.fenpo.protocol.v1.PadButton
import kotlin.math.hypot

/** A stick under a finger: where the finger landed and where the knob is, in pixels. */
internal data class HeldStick(
    val x: Float,
    val y: Float,
    val knobX: Float,
    val knobY: Float,
)

/** What the fingers on the screen come to, and what there is to draw of it. */
internal data class PadTouch(
    val reading: PadReading = PadReading.REST,
    val left: HeldStick? = null,
    val right: HeldStick? = null,
)

/**
 * The fingers on the controller. Each one keeps what it came down on: a stick begins where the finger
 * lands and follows it over the buttons, too. A quick tap and then a second touch presses the stick in
 * for as long as it lasts, so it can be pressed and moved with one thumb.
 */
internal class PadTouches(
    private val layout: PadLayout,
) {
    private class Finger(
        val part: PadPart,
        val x: Float,
        val y: Float,
        val downAt: Long,
        val pressesIn: Boolean,
    ) {
        var nowX = x
        var nowY = y
        var strayed = false
    }

    private class Tap(
        val at: Long,
        val x: Float,
        val y: Float,
    )

    private val fingers = LinkedHashMap<Long, Finger>()
    private val taps = HashMap<PadPart, Tap>()

    fun down(
        id: Long,
        x: Float,
        y: Float,
        atMillis: Long,
    ) {
        val part = layout.partAt(x, y)
        val stick = part == PadPart.LEFT_STICK || part == PadPart.RIGHT_STICK
        // One finger is enough for a stick.
        if (stick && fingers.values.any { it.part == part }) return
        val tap = if (stick) taps.remove(part) else null
        val again =
            tap != null && atMillis - tap.at <= AGAIN_MILLIS && hypot(x - tap.x, y - tap.y) <= layout.stickRadius
        fingers[id] = Finger(part, x, y, atMillis, pressesIn = again)
    }

    fun move(
        id: Long,
        x: Float,
        y: Float,
    ) {
        val finger = fingers[id] ?: return
        finger.nowX = x
        finger.nowY = y
        if (hypot(x - finger.x, y - finger.y) > layout.stickRadius * DEAD_ZONE) finger.strayed = true
    }

    fun up(
        id: Long,
        atMillis: Long,
    ) {
        val finger = fingers.remove(id) ?: return
        val stick = finger.part == PadPart.LEFT_STICK || finger.part == PadPart.RIGHT_STICK
        if (stick && !finger.strayed && !finger.pressesIn && atMillis - finger.downAt <= TAP_MILLIS) {
            taps[finger.part] = Tap(atMillis, finger.x, finger.y)
        }
    }

    /** The fingers are gone without being lifted: the screen went away. */
    fun clear() {
        fingers.clear()
        taps.clear()
    }

    fun now(): PadTouch =
        fingers.values.fold(PadTouch()) { sum, finger ->
            when (finger.part) {
                PadPart.LEFT_STICK -> {
                    val tilt = tilt(finger)
                    val reading = PadReading(finger.clicks(PadButton.PAD_BUTTON_LEFT_STICK), tilt.x, tilt.y)
                    sum.copy(reading = sum.reading + reading, left = drawn(finger))
                }

                PadPart.RIGHT_STICK -> {
                    val tilt = tilt(finger)
                    val reading =
                        PadReading(
                            finger.clicks(PadButton.PAD_BUTTON_RIGHT_STICK),
                            rightX = tilt.x,
                            rightY = tilt.y,
                        )
                    sum.copy(reading = sum.reading + reading, right = drawn(finger))
                }

                else -> {
                    sum.copy(reading = sum.reading + layout.held(finger.part, finger.nowX, finger.nowY))
                }
            }
        }

    private fun Finger.clicks(button: PadButton) = if (pressesIn) button.value else 0

    private fun tilt(finger: Finger) =
        StickTilt.of(
            right = (finger.nowX - finger.x) / layout.stickRadius,
            // Down on the screen is a greater number.
            up = (finger.y - finger.nowY) / layout.stickRadius,
            deadZone = DEAD_ZONE,
        )

    private fun drawn(finger: Finger): HeldStick {
        val dx = finger.nowX - finger.x
        val dy = finger.nowY - finger.y
        val part = (layout.stickRadius / hypot(dx, dy)).coerceAtMost(1f)
        // No way at all divides by zero: the knob is in the middle then.
        val shown = if (part.isNaN()) 0f else part
        return HeldStick(finger.x, finger.y, finger.x + dx * shown, finger.y + dy * shown)
    }

    companion object {
        const val DEAD_ZONE = 0.12f
        const val TAP_MILLIS = 200L
        const val AGAIN_MILLIS = 300L
    }
}
