package com.fenpo.android.feature.mirror

/**
 * Where the PC's pointer is on this phone, and when it goes back (phone_input.proto). Lengths in pixels.
 *
 * @param density Pixels of the phone for one of the PC's, so the pointer is as fast on every screen.
 */
internal class PhonePointer(
    private var width: Float,
    private var height: Float,
    private val density: Float,
) {
    var x = 0f
        private set
    var y = 0f
        private set

    private var leftEdge = true
    private var beyond = 0f

    /** Height of the pointer as the PC wants it, 0 to 1 from the top. */
    val part get() = if (height > 0) (y / height).coerceIn(0f, 1f) else 0f

    /** Comes in over the left edge or the right one, a little inside so that a shaky hand does not lose it again. */
    fun enter(
        left: Boolean,
        at: Float,
    ) {
        leftEdge = left
        beyond = 0f
        x = if (left) INSIDE * density else width - INSIDE * density
        y = (if (at.isFinite()) at else 0.5f).coerceIn(0f, 1f) * height
        keep()
    }

    /**
     * @param held A button is down: a drag to the edge must not end there.
     * @return `true` when the pointer was pushed out over the edge it came in at.
     */
    fun move(
        dx: Float,
        dy: Float,
        held: Boolean,
    ): Boolean {
        if (!dx.isFinite() || !dy.isFinite()) return false
        val across = dx.coerceIn(-MAX_MOVE, MAX_MOVE) * density
        x += across
        y += dy.coerceIn(-MAX_MOVE, MAX_MOVE) * density
        val out = if (leftEdge) -x else x - (width - 1)
        keep()
        beyond = if (out > 0 && !held) beyond + out else 0f
        return beyond > PUSH * density
    }

    /** The phone was turned. */
    fun resize(
        width: Float,
        height: Float,
    ) {
        this.width = width
        this.height = height
        keep()
    }

    private fun keep() {
        x = x.coerceIn(0f, maxOf(0f, width - 1))
        y = y.coerceIn(0f, maxOf(0f, height - 1))
    }

    private companion object {
        const val MAX_MOVE = 5000f
        const val INSIDE = 12f
        const val PUSH = 24f
    }
}

/** A piece of a touch for Android to carry out. [first] puts the finger down, [last] lifts it. */
internal data class TouchPart(
    val fromX: Float,
    val fromY: Float,
    val toX: Float,
    val toY: Float,
    val durationMs: Long,
    val first: Boolean,
    val last: Boolean,
)

/**
 * Turns the PC's button and wheel into touches. Android carries out one part after the other, so what comes
 * in meanwhile is gathered: a held button becomes one long touch that follows the pointer.
 *
 * @param density Pixels per dp.
 */
internal class PointerTouches(
    private val density: Float,
) {
    private class Touch(
        var x: Float,
        var y: Float,
        val wheel: Boolean = false,
    ) {
        var toX = x
        var toY = y
        var started = false
        var lifted = wheel
    }

    private val waiting = ArrayDeque<Touch>()
    private var held: Touch? = null
    private var running = false

    val holding get() = held != null

    fun press(
        x: Float,
        y: Float,
    ) {
        if (held != null || waiting.size >= MAX_WAITING) return
        held = Touch(x, y).also(waiting::add)
    }

    /** The pointer moved; matters while the button is down. */
    fun drag(
        x: Float,
        y: Float,
    ) {
        held?.let {
            it.toX = x
            it.toY = y
        }
    }

    fun release() {
        held?.lifted = true
        held = null
    }

    /**
     * The wheel, in notches like the PC's (down and right positive): a swipe the other way under the pointer.
     *
     * @param width The screen, which the swipe must not leave.
     */
    fun wheel(
        dx: Float,
        dy: Float,
        x: Float,
        y: Float,
        width: Float,
        height: Float,
    ) {
        if (held != null || !dx.isFinite() || !dy.isFinite()) return
        val waitingWheel = waiting.lastOrNull()?.takeIf { it.wheel && !it.started }
        if (waitingWheel == null && waiting.size >= MAX_WAITING) return
        val touch = waitingWheel ?: Touch(x, y, wheel = true).also(waiting::add)
        val step = NOTCH_DP * density
        // From too near the edge it would open the notification shade or go back.
        val margin = EDGE_DP * density

        fun way(
            from: Float,
            notches: Float,
            size: Float,
        ): Pair<Float, Float> {
            val room = maxOf(0f, size - 2 * margin)
            val length = (-notches.coerceIn(-MAX_NOTCHES, MAX_NOTCHES) * step).coerceIn(-room, room)
            val low = maxOf(margin, margin - length)
            val high = minOf(size - margin, size - margin - length)
            val start = if (length == 0f || high < low) from else from.coerceIn(low, high)
            return start to start + length
        }
        val across = way(x, dx + (touch.x - touch.toX) / step, width)
        val down = way(y, dy + (touch.y - touch.toY) / step, height)
        touch.x = across.first
        touch.toX = across.second
        touch.y = down.first
        touch.toY = down.second
    }

    /** What to carry out now, or `null` when there is nothing or something still runs. */
    fun next(): TouchPart? {
        if (running) return null
        val touch = waiting.firstOrNull() ?: return null
        val moved = touch.x != touch.toX || touch.y != touch.toY
        if (touch.started && !moved && !touch.lifted) return null
        val part =
            TouchPart(
                fromX = touch.x,
                fromY = touch.y,
                toX = touch.toX,
                toY = touch.toY,
                durationMs = if (touch.wheel) WHEEL_MS else PART_MS,
                first = !touch.started,
                last = touch.lifted,
            )
        touch.started = true
        touch.x = touch.toX
        touch.y = touch.toY
        if (touch.lifted) waiting.removeFirst()
        running = true
        return part
    }

    /** The last part is over. [ok] is `false` when Android broke it off, as a finger on the screen does. */
    fun done(ok: Boolean) {
        running = false
        if (ok) return
        // What is left of a broken touch is not a touch of its own.
        waiting.firstOrNull()?.takeIf { it.started }?.let {
            waiting.removeFirst()
            if (held === it) held = null
        }
    }

    private companion object {
        const val MAX_WAITING = 8
        const val PART_MS = 16L
        const val WHEEL_MS = 120L
        const val NOTCH_DP = 72f
        const val EDGE_DP = 48f
        const val MAX_NOTCHES = 30f
    }
}
