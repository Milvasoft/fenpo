package com.fenpo.android.core.media

import android.media.MediaCodec
import android.media.MediaFormat
import android.os.Handler
import android.os.HandlerThread
import android.os.SystemClock
import android.util.Log
import android.view.Surface
import com.fenpo.protocol.v1.StreamPacket
import java.io.IOException
import java.util.concurrent.LinkedBlockingQueue
import java.util.concurrent.TimeUnit

/**
 * Decodes an H.264 stream (Annex-B) to a surface as it comes, for the PC's screen. The surface may come
 * and go; every loss is answered with a wish for a key frame.
 *
 * @param onKeyFrameWanted Called from any thread, at most twice a second.
 */
class VideoPlayer(
    private val width: Int,
    private val height: Int,
    private val onKeyFrameWanted: () -> Unit,
) {
    private val thread = HandlerThread("FenpoDecoder").apply { start() }
    private val handler = Handler(thread.looper)
    private val gate = VideoGate()
    private val requests = KeyFrameRequests()
    private var surface: Surface? = null
    private var decoder: Decoder? = null
    private var released = false

    /** Where to draw, or `null` when that is gone. */
    @Synchronized
    fun show(on: Surface?) {
        if (on === surface) return
        surface = on
        reset()
    }

    /** The next packet of the stream, on the thread that reads the network. */
    @Synchronized
    fun offer(packet: StreamPacket) {
        if (released) return
        val target = surface
        if (decoder?.failed == true) reset()
        val data = gate.open(packet)
        if (data == null) {
            if (target != null && gate.waiting && !packet.codec_config) askForKeyFrame()
            return
        }
        if (target == null) {
            gate.lost()
            return
        }
        try {
            val running = decoder ?: Decoder(target).also { decoder = it }
            if (!running.decode(data, packet.pts_us)) {
                Log.d(TAG, "The decoder is behind")
                lose()
            }
        } catch (e: IllegalStateException) {
            Log.w(TAG, "Decoder failed: ${e.message}")
            reset()
        } catch (e: IllegalArgumentException) {
            Log.w(TAG, "Decoder refused $width x $height: ${e.message}")
            reset()
        } catch (e: IOException) {
            Log.w(TAG, "No decoder: ${e.message}")
            reset()
        }
    }

    @Synchronized
    fun release() {
        released = true
        decoder?.release()
        decoder = null
        thread.quitSafely()
    }

    private fun reset() {
        decoder?.release()
        decoder = null
        lose()
    }

    private fun lose() {
        gate.lost()
        if (surface != null && !released) askForKeyFrame()
    }

    private fun askForKeyFrame() {
        if (requests.due(SystemClock.elapsedRealtime())) onKeyFrameWanted()
    }

    private inner class Decoder(
        target: Surface,
    ) : MediaCodec.Callback() {
        private val inputs = LinkedBlockingQueue<Int>()
        private val codec: MediaCodec = MediaCodec.createDecoderByType(MIME)

        @Volatile var failed = false
            private set

        init {
            try {
                codec.setCallback(this, handler)
                codec.configure(
                    MediaFormat.createVideoFormat(MIME, width, height).apply {
                        // Shows every picture at once instead of keeping some back.
                        setInteger(MediaFormat.KEY_LOW_LATENCY, 1)
                        setInteger(MediaFormat.KEY_PRIORITY, 0)
                    },
                    target,
                    null,
                    0,
                )
                codec.start()
            } catch (e: IllegalStateException) {
                codec.release()
                throw e
            } catch (e: IllegalArgumentException) {
                codec.release()
                throw e
            }
        }

        /** @return `false` when there was no room for it in time. */
        fun decode(
            data: ByteArray,
            ptsUs: Long,
        ): Boolean {
            val index = inputs.poll(ROOM_MS, TimeUnit.MILLISECONDS) ?: return false
            val buffer = codec.getInputBuffer(index)
            if (buffer == null || buffer.capacity() < data.size) {
                codec.queueInputBuffer(index, 0, 0, ptsUs, 0)
                return false
            }
            buffer.clear()
            buffer.put(data)
            codec.queueInputBuffer(index, 0, data.size, ptsUs, 0)
            return true
        }

        fun release() {
            runCatching { codec.stop() }
            codec.release()
        }

        override fun onInputBufferAvailable(
            codec: MediaCodec,
            index: Int,
        ) {
            inputs.add(index)
        }

        override fun onOutputBufferAvailable(
            codec: MediaCodec,
            index: Int,
            info: MediaCodec.BufferInfo,
        ) {
            // Released meanwhile from the other thread, when it throws.
            runCatching { codec.releaseOutputBuffer(index, info.size > 0) }
        }

        override fun onError(
            codec: MediaCodec,
            e: MediaCodec.CodecException,
        ) {
            Log.w(TAG, "Decoder error: ${e.diagnosticInfo}")
            failed = true
        }

        override fun onOutputFormatChanged(
            codec: MediaCodec,
            format: MediaFormat,
        ) = Unit
    }

    private companion object {
        const val TAG = "FenpoMedia"
        const val MIME = MediaFormat.MIMETYPE_VIDEO_AVC
        const val ROOM_MS = 200L
    }
}
