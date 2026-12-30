package com.fenpo.android.core.transport.media

import com.fenpo.protocol.v1.DatagramMissing
import com.fenpo.protocol.v1.DatagramPiece
import com.fenpo.protocol.v1.StreamPacket
import com.fenpo.protocol.v1.StreamTrack
import okio.Buffer
import java.util.TreeMap

/**
 * Puts pictures that come as datagrams together again, in their order, and says what is missing. Times are
 * milliseconds from any start. Not safe for several threads at once.
 */
internal class DatagramPictures {
    private val waiting = TreeMap<Int, Partial>()
    private var next = 0
    private var newest = 0

    /** Nothing can be shown before a key frame comes. */
    var keyFrameWanted = false
        private set

    /** Takes a piece and returns what can be shown now, in the form of the media connection. */
    fun take(
        piece: DatagramPiece,
        now: Long,
    ): List<StreamPacket> {
        val fits = piece.count in 1..MOST_PIECES && piece.index in 0 until piece.count && piece.data_.size > 0
        if (piece.picture < maxOf(next, 1) || !fits) return emptyList()
        // The first picture is a key frame. When another one comes first, that is on its way.
        if (next == 0) next = 1
        expect(piece.picture, now)
        return if (waiting[piece.picture]?.add(piece) == true) ready() else emptyList()
    }

    /** The PC said which picture was its last, 0 for none. */
    fun heard(
        picture: Int,
        now: Long,
    ) {
        if (picture <= 0) return
        next = maxOf(next, 1)
        expect(picture, now)
    }

    /**
     * What has to be sent again; empty when nothing is, or a key frame is wanted instead. What was asked for
     * is asked for again only after a while.
     */
    fun missing(now: Long): List<DatagramMissing> {
        waiting[next]?.let { first ->
            if (now - first.since > if (newest > next) GIVES_UP else GIVES_UP * 2) keyFrameWanted = true
        }
        val missing = mutableListOf<DatagramMissing>()
        var pieces = 0
        for ((number, partial) in waiting) {
            if (pieces >= MOST_MISSING) break
            // While a key frame is wanted only such a one is worth completing.
            if ((keyFrameWanted && !partial.keyFrame) || !partial.asks(now, number == newest)) continue
            val gaps = partial.gaps().take(MOST_MISSING - pieces)
            pieces += maxOf(1, gaps.size)
            missing += DatagramMissing(picture = number, index = gaps)
        }
        return missing
    }

    private fun expect(
        picture: Int,
        now: Long,
    ) {
        if (picture <= newest) return
        // So far behind that asking for all of it makes no sense.
        if (picture - next >= MOST_WAITING) {
            waiting.clear()
            next = picture
            keyFrameWanted = true
        }
        for (number in maxOf(newest + 1, next)..picture) waiting[number] = Partial(now)
        newest = picture
    }

    private fun ready(): List<StreamPacket> {
        // A whole key frame makes everything before it needless.
        waiting.entries
            .lastOrNull { (number, it) -> it.whole && it.keyFrame && (keyFrameWanted || number > next) }
            ?.key
            ?.let { key ->
                waiting.headMap(key).clear()
                next = key
                keyFrameWanted = false
            }
        val ready = mutableListOf<StreamPacket>()
        while (!keyFrameWanted && waiting[next]?.whole == true) waiting.remove(next++)?.addTo(ready)
        return ready
    }

    private class Partial(
        val since: Long,
    ) {
        private var pieces = emptyArray<DatagramPiece?>()
        private var have = 0
        private var asked: Long? = null
        private var wait = ASK_AGAIN

        val whole get() = pieces.isNotEmpty() && have == pieces.size
        var keyFrame = false
            private set

        fun add(piece: DatagramPiece): Boolean {
            if (pieces.isEmpty()) pieces = arrayOfNulls(piece.count)
            if (piece.count != pieces.size || pieces[piece.index] != null) return false
            pieces[piece.index] = piece
            keyFrame = keyFrame || piece.key_frame
            have++
            return true
        }

        fun gaps(): List<Int> = pieces.indices.filter { pieces[it] == null }

        /** The newest picture may still be on its way: a large one takes a moment. */
        fun asks(
            now: Long,
            newest: Boolean,
        ): Boolean {
            val before = asked
            val due =
                if (before != null) now - before >= wait else now - since >= if (newest) ASK_AGAIN else OVERTAKES
            if (whole || !due) return false
            if (before != null) wait = minOf(wait * 13 / 10, ASKS_AT_LEAST_EVERY)
            asked = now
            return true
        }

        fun addTo(packets: MutableList<StreamPacket>) {
            val first = pieces[0] ?: return
            val all = Buffer()
            pieces.forEach { all.write(it?.data_ ?: return) }
            val config = if (first.key_frame) first.config_length.toLong().coerceIn(0, all.size) else 0
            val video = StreamPacket(track = StreamTrack.STREAM_TRACK_VIDEO, pts_us = first.pts_us)
            if (config > 0) packets += video.copy(codec_config = true, data_ = all.readByteString(config))
            packets += video.copy(key_frame = first.key_frame, data_ = all.readByteString())
        }
    }

    private companion object {
        const val MOST_PIECES = 4096
        const val MOST_WAITING = 64
        const val MOST_MISSING = 200

        /** Datagrams overtake each other a little; that is not a loss yet. */
        const val OVERTAKES = 4L
        const val ASK_AGAIN = 20L
        const val ASKS_AT_LEAST_EVERY = 50L
        const val GIVES_UP = 250L
    }
}
