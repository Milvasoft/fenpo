package com.fenpo.android.core.media

import com.fenpo.protocol.v1.StreamPacket

/**
 * What of a video stream may go to a decoder: a picture only after the key frame it builds on, and the
 * key frame together with its parameter sets, which come in a packet of their own before it.
 */
internal class VideoGate {
    private var config = ByteArray(0)

    /** Nothing can be shown until the next key frame. */
    var waiting = true
        private set

    /** What to decode now, or `null`. */
    fun open(packet: StreamPacket): ByteArray? {
        val data = packet.data_.toByteArray()
        return when {
            packet.codec_config -> {
                if (data.size <= MAX_CONFIG) config = data
                null
            }

            data.isEmpty() || (waiting && !packet.key_frame) -> {
                null
            }

            packet.key_frame -> {
                waiting = false
                config + data
            }

            else -> {
                data
            }
        }
    }

    /** A picture was lost, so those after it would show rubbish. */
    fun lost() {
        waiting = true
    }

    private companion object {
        const val MAX_CONFIG = 4096
    }
}

/** Keeps the phone from asking the PC for key frames all the time: one in [everyMs]. */
internal class KeyFrameRequests(
    private val everyMs: Long = 500,
) {
    private var last: Long? = null

    fun due(nowMs: Long): Boolean {
        if (last?.let { nowMs - it < everyMs } == true) return false
        last = nowMs
        return true
    }
}
