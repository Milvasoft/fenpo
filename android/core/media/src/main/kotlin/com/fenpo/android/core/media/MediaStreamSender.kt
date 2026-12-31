package com.fenpo.android.core.media

import android.os.SystemClock
import android.util.Log
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.transport.MediaFraming
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.StreamPacket
import com.fenpo.protocol.v1.StreamTrack
import com.fenpo.protocol.v1.VideoFormat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import okio.blackholeSink
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicInteger

/**
 * One media connection to the PC (protocol/README "Media connections"). Encoders hand packets to
 * [offer] from their own threads; a writer sends them in order. When the connection falls behind,
 * video is dropped up to the next key frame instead of piling up, and [onCongestion] lets the
 * owner lower the bitrate and ask for that key frame.
 *
 * In a session that goes on after a break the stream does too, with the same id: what is offered while
 * there is no connection is dropped, and the next one starts with the codec config and a key frame.
 *
 * @param opens The connection starts with [MediaStreamOpen], as this side opened it.
 * @param onReopened The stream goes on on another connection: the owner asks its encoder for a key frame.
 */
class MediaStreamSender internal constructor(
    private val way: StreamWay,
    open: MediaStreamOpen,
    private val onCongestion: () -> Unit,
    private val onReopened: () -> Unit,
    private val opens: Boolean = true,
) {
    constructor(
        messenger: PcMessenger,
        open: MediaStreamOpen,
        onCongestion: () -> Unit,
        onReopened: () -> Unit = {},
    ) : this(PcStreamWay(messenger), open, onCongestion, onReopened)

    private val queue = Channel<StreamPacket>(QUEUE)

    @Volatile private var open = open

    /** The owner's encoder starts again with [video]; a connection opened from now on says that. */
    fun changeFormat(video: VideoFormat) {
        open = open.copy(video = video)
    }

    @Volatile private var waitingForKeyFrame = false

    /** The connection broke: nothing is worth keeping for the next one. */
    @Volatile private var paused = false

    @Volatile private var closed = false

    /** The last codec config of each track, which every connection starts with. */
    private val configs = ConcurrentHashMap<StreamTrack, StreamPacket>()

    // Counters for the 5-second log line: frames from the encoder, frames dropped, bytes written.
    private val framesIn = AtomicInteger()
    private val framesDropped = AtomicInteger()

    /** Called from encoder threads. */
    fun offer(packet: StreamPacket) {
        val video = packet.track == StreamTrack.STREAM_TRACK_VIDEO
        if (packet.codec_config) configs[packet.track] = packet
        if (paused) return
        if (video && !packet.codec_config) framesIn.incrementAndGet()
        if (video && waitingForKeyFrame) {
            if (!packet.codec_config && !packet.key_frame) {
                framesDropped.incrementAndGet()
                return
            }
            waitingForKeyFrame = false
        }
        if (queue.trySend(packet).isFailure && video) {
            framesDropped.incrementAndGet()
            // Behind: a missing P-frame breaks every frame up to the next key frame, so skip to it.
            waitingForKeyFrame = true
            onCongestion()
        }
    }

    /**
     * Opens the connection and writes until [close] or a network failure the session does not get over.
     *
     * @return `false` when the connection could not be opened (no Wi-Fi) or broke for good.
     */
    suspend fun run(): Boolean =
        withContext(Dispatchers.IO) {
            var first = true
            way.keepOpen(open.stream_id, { closed }) { data, line ->
                try {
                    writeUntil({ way.line.first { it != null && it != line } }, data, again = !first)
                } finally {
                    first = false
                    paused = !closed
                }
            }
        }

    /** Writes on [data] until the stream ends, the connection breaks or [moved] returns. */
    private suspend fun writeUntil(
        moved: suspend () -> Unit,
        data: DataConnection,
        again: Boolean,
    ): StreamEnd =
        coroutineScope {
            val writer = async { write(data, again) }
            val watch =
                launch {
                    moved()
                    // A write may hang, and without anything to send none would notice.
                    data.abort()
                    writer.cancel()
                }
            try {
                writer.await()
            } catch (e: CancellationException) {
                ensureActive()
                StreamEnd.BROKE
            } finally {
                watch.cancel()
            }
        }

    @OptIn(ExperimentalCoroutinesApi::class)
    private suspend fun write(
        data: DataConnection,
        again: Boolean,
    ): StreamEnd {
        // Read whatever the PC sends (TLS session tickets) so closing does not reset the connection.
        val drain = CoroutineScope(Dispatchers.IO).launch { runCatching { data.source.readAll(blackholeSink()) } }
        try {
            if (opens) MediaFraming.writeOpen(data.sink, open)
            if (again) startAgain(data)
            var bytes = 0L
            var oldestMs = 0L
            var since = SystemClock.elapsedRealtime()
            for (packet in queue) {
                MediaFraming.writePacket(data.sink, packet)
                bytes += packet.data_.size
                if (queue.isEmpty) data.sink.flush()
                if (packet.track == StreamTrack.STREAM_TRACK_VIDEO && !packet.codec_config) {
                    oldestMs = maxOf(oldestMs, ageMs(packet.pts_us))
                }
                val now = SystemClock.elapsedRealtime()
                if (now - since >= STATS_MS) {
                    val seconds = (now - since) / MILLIS
                    val fps = framesIn.getAndSet(0) / seconds
                    val dropped = framesDropped.getAndSet(0)
                    val kbps = bytes * BITS / seconds / KILO
                    Log.i(
                        TAG,
                        "Stream ${open.stream_id.take(ID_CHARS)}: $fps fps in, $dropped dropped, $kbps kbps, " +
                            "queue ${queueDepth()}, oldest frame $oldestMs ms after capture",
                    )
                    bytes = 0
                    oldestMs = 0
                    since = now
                }
                currentCoroutineContext().ensureActive()
            }
            return StreamEnd.ENDED
        } catch (e: IOException) {
            Log.i(TAG, "Media connection ${open.stream_id} ended: ${e.message}")
            return StreamEnd.BROKE
        } finally {
            drain.cancel()
            data.close()
        }
    }

    /** What was left in the queue belongs to pictures the PC cannot show any more. */
    private fun startAgain(data: DataConnection) {
        while (queue.tryReceive().isSuccess) Unit
        configs.values.forEach { MediaFraming.writePacket(data.sink, it) }
        data.sink.flush()
        waitingForKeyFrame = true
        paused = false
        onReopened()
    }

    /**
     * How long ago a frame was captured. Camera timestamps use either the boot clock or the
     * monotonic clock depending on the sensor; the smaller non-negative age is the right one.
     */
    private fun ageMs(ptsUs: Long): Long {
        val boot = SystemClock.elapsedRealtimeNanos() / NANOS_PER_MICRO - ptsUs
        val monotonic = System.nanoTime() / NANOS_PER_MICRO - ptsUs
        return listOf(boot, monotonic).filter { it >= 0 }.minOrNull()?.div(MICROS_PER_MILLI) ?: 0
    }

    @OptIn(ExperimentalCoroutinesApi::class)
    private fun queueDepth(): String = if (queue.isEmpty) "empty" else "busy"

    /** Ends the stream after what is queued. */
    fun close() {
        closed = true
        queue.close()
    }

    companion object {
        /**
         * Writes the stream [open] asked for on [data], a connection the other side opened: this phone's screen
         * for another phone. The stream ends with it.
         */
        fun answering(
            open: MediaStreamOpen,
            data: DataConnection,
            onCongestion: () -> Unit,
        ) = MediaStreamSender(GivenStreamWay(data), open, onCongestion, onReopened = {}, opens = false)

        private const val TAG = "FenpoMedia"

        // About a second of video at 30 fps plus audio; more only adds latency.
        private const val QUEUE = 48
        private const val STATS_MS = 5_000L
        private const val MILLIS = 1000.0
        private const val BITS = 8
        private const val KILO = 1000
        private const val ID_CHARS = 8
        private const val NANOS_PER_MICRO = 1000L
        private const val MICROS_PER_MILLI = 1000L
    }
}

/**
 * Bitrate under congestion (protocol/README): down by a quarter on every drop, never below the
 * floor; back up by a tenth after 10 quiet seconds, never above the target.
 */
class BitrateController(
    private val targetKbps: Int,
    private val floorKbps: Int,
) {
    var currentKbps: Int = targetKbps
        private set
    private var lastDropMs = Long.MIN_VALUE / 2
    private var lastRaiseMs = Long.MIN_VALUE / 2

    fun onDrop(nowMs: Long): Int {
        lastDropMs = nowMs
        currentKbps = maxOf(floorKbps, currentKbps * 3 / 4)
        return currentKbps
    }

    fun onTick(nowMs: Long): Int {
        if (nowMs - lastDropMs >= QUIET_MS && nowMs - lastRaiseMs >= QUIET_MS && currentKbps < targetKbps) {
            lastRaiseMs = nowMs
            currentKbps = minOf(targetKbps, currentKbps + maxOf(1, currentKbps / 10))
        }
        return currentKbps
    }

    private companion object {
        const val QUIET_MS = 10_000L
    }
}
