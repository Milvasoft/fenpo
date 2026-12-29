package com.fenpo.android.core.connection.transfer

import kotlin.time.Duration
import kotlin.time.Duration.Companion.minutes
import kotlin.time.TimeMark
import kotlin.time.TimeSource

/** How one attempt to move a transfer ended (protocol/README, "Resuming"). */
internal enum class Ending {
    COMPLETED,
    DECLINED,
    CANCELLED,
    FAILED,

    /** Photo backup: the PC has the item already, so nothing was sent. */
    ALREADY_THERE,

    /** The connection broke; the transfer can go on where it stopped. */
    BROKEN,
}

/** Where a byte of a whole transfer lies: in the file at [index], after [within] bytes of it. */
internal data class FilePosition(
    val index: Int,
    val within: Long,
) {
    companion object {
        /**
         * @return the position after [offset] bytes of files with these [sizes], the end being one past
         *   the last file; `null` when the transfer is shorter than that.
         */
        fun of(
            offset: Long,
            sizes: List<Long>,
        ): FilePosition? {
            if (offset < 0) return null
            var left = offset
            sizes.forEachIndexed { index, size ->
                if (left < size) return FilePosition(index, left)
                left -= size
            }
            return if (left == 0L) FilePosition(sizes.size, 0) else null
        }
    }
}

/** How long the sender goes on without a new byte; one that was sent before does not count. */
internal class ResumeClock(
    private val limit: Duration = 10.minutes,
    private val time: TimeSource = TimeSource.Monotonic,
) {
    private var furthest = -1L
    private var since: TimeMark = time.markNow()

    fun onBytes(done: Long) {
        if (done <= furthest) return
        furthest = done
        since = time.markNow()
    }

    /** The transfer was paused and goes on: that time does not count. */
    fun restart() {
        since = time.markNow()
    }

    val left: Duration get() = (limit - since.elapsedNow()).coerceAtLeast(Duration.ZERO)
}
