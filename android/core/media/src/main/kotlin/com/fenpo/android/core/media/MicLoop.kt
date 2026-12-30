package com.fenpo.android.core.media

import kotlin.math.log10
import kotlin.math.sqrt

/** Where the microphone's sound comes from; replaced in tests. */
internal interface MicSource {
    /** Waits for sound and puts it in [buffer] from [offset]; a negative number when the source is gone. */
    fun read(
        buffer: ByteArray,
        offset: Int,
        length: Int,
    ): Int

    fun close()
}

/**
 * The microphone in packets of 20 ms, one after the other without a gap. While the user muted it, or a
 * call runs, the microphone itself is off and silence goes out, so the PC's apps keep hearing the same
 * steady stream.
 *
 * @param open Turns the microphone on, `null` when it cannot be had now. The argument: without the
 *   phone's echo cancelling and noise suppression.
 * @param onPacket Gets each packet; the array is a new one each time.
 * @param onLevel Gets how loud each packet is, 0 to 1.
 * @param pause Waits so many milliseconds.
 * @param now A clock in milliseconds that never goes back.
 */
internal class MicLoop(
    private val open: (Boolean) -> MicSource?,
    private val onPacket: (ByteArray) -> Unit,
    private val onLevel: (Float) -> Unit,
    private val pause: (Long) -> Unit,
    private val now: () -> Long,
) {
    /** Silence goes out and the microphone is off. */
    @Volatile var quiet = false

    /** The sound as it is, for music. */
    @Volatile var raw = false

    private var source: MicSource? = null
    private var sourceIsRaw = false
    private var failures = 0
    private var silentUntil = 0L

    /** Sends one packet. @return `false` once the microphone could not be had for a while. */
    fun step(): Boolean {
        if (quiet) {
            release()
            failures = 0
            silence()
            return true
        }
        val microphone = microphone()
        val packet = ByteArray(PACKET_BYTES)
        if (microphone == null || !fill(microphone, packet)) {
            release()
            failures++
            silence()
            return failures < MOST_FAILURES
        }
        failures = 0
        silentUntil = 0
        onLevel(MicLevel.of(packet))
        onPacket(packet)
        return true
    }

    private fun microphone(): MicSource? {
        val wanted = raw
        if (source == null || sourceIsRaw != wanted) {
            release()
            source = open(wanted)
            sourceIsRaw = wanted
        }
        return source
    }

    private fun fill(
        from: MicSource,
        packet: ByteArray,
    ): Boolean {
        var filled = 0
        while (filled < packet.size) {
            val read = from.read(packet, filled, packet.size - filled)
            if (read <= 0) return false
            filled += read
        }
        return true
    }

    /** Keeps the pace the microphone would have. */
    private fun silence() {
        val time = now()
        // After a long break there is nothing to catch up on.
        if (silentUntil < time - PACKET_MILLIS) silentUntil = time
        onLevel(0f)
        onPacket(ByteArray(PACKET_BYTES))
        silentUntil += PACKET_MILLIS
        val left = silentUntil - now()
        if (left > 0) pause(left)
    }

    fun release() {
        source?.close()
        source = null
    }

    companion object {
        const val PACKET_MILLIS = 20L

        /** 20 ms of 48 kHz, 16 bit, one channel. */
        const val PACKET_BYTES = AudioCapture.SAMPLE_RATE / 50 * 2

        /** About a second. */
        const val MOST_FAILURES = 50
    }
}

/** How loud the microphone is, for the meter. */
internal object MicLevel {
    private const val FULL = 32_768.0
    private const val QUIETEST = -55.0
    private const val LOUDEST = -8.0
    private const val FALL = 0.12f

    /** [pcm] is 16 bit, the low byte first. 0 is a silent room and 1 as loud as it should get, in steps the ear hears. */
    fun of(pcm: ByteArray): Float {
        var sum = 0.0
        val samples = pcm.size / 2
        if (samples == 0) return 0f
        for (index in 0 until samples) {
            val sample = (pcm[index * 2 + 1].toInt() shl 8) or (pcm[index * 2].toInt() and 0xFF)
            sum += sample.toDouble() * sample
        }
        val loud = sqrt(sum / samples) / FULL
        if (loud <= 0.0) return 0f
        return ((20 * log10(loud) - QUIETEST) / (LOUDEST - QUIETEST)).coerceIn(0.0, 1.0).toFloat()
    }

    /** Up at once and down slowly, so that the eye can follow. */
    fun shown(
        before: Float,
        now: Float,
    ): Float = maxOf(now, before - FALL).coerceIn(0f, 1f)
}
