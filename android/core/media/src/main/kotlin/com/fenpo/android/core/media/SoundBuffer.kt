package com.fenpo.android.core.media

/**
 * The PC's sound between the network and the speaker: 16-bit stereo at 48 kHz. It waits for a little
 * sound before the first is played, so that the next packet may be late, and drops the oldest when the
 * phone falls behind, so that the sound does not play later and later. Safe from two threads.
 *
 * @param mostMs How much is kept.
 * @param startMs How much is waited for after silence.
 */
internal class SoundBuffer(
    mostMs: Int = 100,
    startMs: Int = 40,
) {
    private val most = mostMs * BYTES_PER_MS
    private val start = startMs * BYTES_PER_MS
    private val waitAtMostMs = startMs.toLong()
    private val chunks = ArrayDeque<ByteArray>()
    private var bytes = 0
    private var playing = false
    private var firstAt = 0L

    @Synchronized
    fun put(
        sound: ByteArray,
        nowMs: Long,
    ) {
        // Half a frame would swap left and right from then on.
        val whole = sound.size - sound.size % BYTES_PER_FRAME
        if (whole == 0) return
        val chunk =
            if (whole == sound.size &&
                whole <= most
            ) {
                sound
            } else {
                sound.copyOfRange(maxOf(0, whole - most), whole)
            }
        if (chunks.isEmpty()) firstAt = nowMs
        chunks.addLast(chunk)
        bytes += chunk.size
        while (bytes > most) bytes -= chunks.removeFirst().size
    }

    /** What to play next, or `null` when there is nothing yet. */
    @Synchronized
    fun take(nowMs: Long): ByteArray? {
        if (chunks.isEmpty()) {
            playing = false
            return null
        }
        if (!playing && bytes < start && nowMs - firstAt < waitAtMostMs) return null
        playing = true
        return chunks.removeFirst().also { bytes -= it.size }
    }

    companion object {
        const val SAMPLE_RATE = 48_000
        const val CHANNELS = 2
        const val BYTES_PER_FRAME = 2 * CHANNELS
        const val BYTES_PER_MS = SAMPLE_RATE / 1000 * BYTES_PER_FRAME
    }
}
