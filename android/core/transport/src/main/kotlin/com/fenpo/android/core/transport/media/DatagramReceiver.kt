package com.fenpo.android.core.transport.media

import com.fenpo.protocol.v1.DatagramReport
import com.fenpo.protocol.v1.MediaDatagram
import com.fenpo.protocol.v1.StreamPacket
import com.fenpo.protocol.v1.StreamTrack

/**
 * The phone's side of pictures as datagrams: opens what comes, puts pictures together and reports. The caller
 * has the socket and calls from one thread at a time.
 *
 * @param key Key the phone made for the connection.
 * @param now Milliseconds from any start.
 * @param show Gets pictures in the form of the media connection.
 * @param answer Sends a datagram to where the newest one came from.
 */
public class DatagramReceiver(
    key: ByteArray,
    private val now: () -> Long,
    private val show: (StreamPacket) -> Unit,
    private val answer: (ByteArray) -> Unit,
) {
    private val seal = DatagramSeal(key)
    private val pictures = DatagramPictures()
    private var highest = 0L
    private var received = 0L
    private var sentMs = 0
    private var arrivedMs = 0
    private var news = false
    private var asked = false
    private var reported = now()

    /**
     * Takes a datagram.
     *
     * @return `true` when it is the PC's and the newest so far: answers go to where it came from.
     */
    public fun take(
        datagram: ByteArray,
        length: Int = datagram.size,
    ): Boolean {
        val opened = seal.open(datagram, length) ?: return false
        val time = now()
        val probe = (opened.message.body as? MediaDatagram.Body.Probe)?.value
        val piece = (opened.message.body as? MediaDatagram.Body.Piece)?.value
        val newest = opened.number > highest
        received++
        news = true
        if (newest) {
            highest = opened.number
            sentMs = probe?.sent_ms ?: piece?.sent_ms ?: 0
            arrivedMs = time.toInt()
        }
        if (piece != null) pictures.take(piece, time).forEach(show)
        if (probe != null && newest) {
            pictures.heard(probe.picture, time)
            asked = true
        }
        return newest
    }

    /** Reports when there is a reason to; to be called every few milliseconds and after every datagram. */
    public fun tick() {
        if (highest == 0L) return
        val time = now()
        val missing = pictures.missing(time)
        val due = (asked || time - reported >= REPORT_EVERY) && (news || pictures.keyFrameWanted)
        if (missing.isEmpty() && !due) return
        reported = time
        news = false
        asked = false
        val report =
            DatagramReport(
                sent_ms = sentMs,
                arrived_ms = arrivedMs,
                highest = highest,
                received = received,
                missing = missing,
                key_frame_wanted = pictures.keyFrameWanted,
            )
        answer(seal.seal(MediaDatagram(body = MediaDatagram.Body.Report(report))))
    }

    private companion object {
        const val REPORT_EVERY = 50L
    }
}

/**
 * Joins the pictures of the media connection and of the datagrams. After a change from one to the other some of
 * the old way are still coming; what is older than the last one shown is left out. Safe for both threads.
 */
public class NewestFirst(
    private val show: (StreamPacket) -> Unit,
) {
    private var last = 0L

    @Synchronized
    public fun take(packet: StreamPacket) {
        if (packet.track != StreamTrack.STREAM_TRACK_AUDIO) {
            // Parameter sets have the time of the key frame behind them.
            val late = packet.pts_us < last || (packet.pts_us == last && !packet.key_frame)
            if (last > 0 && late) return
            last = packet.pts_us
        }
        show(packet)
    }
}
