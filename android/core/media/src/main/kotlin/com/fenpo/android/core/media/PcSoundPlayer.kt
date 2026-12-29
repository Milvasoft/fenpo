package com.fenpo.android.core.media

import android.media.AudioAttributes
import android.media.AudioFormat
import android.media.AudioTrack
import android.os.SystemClock
import android.util.Log
import kotlin.concurrent.thread

/** Plays the PC's sound (`PCM_S16LE`, 48 kHz, stereo) as it comes. */
internal class PcSoundPlayer {
    private val buffer = SoundBuffer()
    private val track: AudioTrack =
        AudioTrack
            .Builder()
            .setAudioAttributes(ATTRIBUTES)
            .setAudioFormat(
                AudioFormat
                    .Builder()
                    .setEncoding(PCM_16)
                    .setSampleRate(SoundBuffer.SAMPLE_RATE)
                    .setChannelMask(STEREO)
                    .build(),
            ).setTransferMode(AudioTrack.MODE_STREAM)
            .setBufferSizeInBytes(
                maxOf(
                    AudioTrack.getMinBufferSize(SoundBuffer.SAMPLE_RATE, STEREO, PCM_16),
                    TRACK_MS * SoundBuffer.BYTES_PER_MS,
                ),
            ).build()

    @Volatile private var running = false
    private var worker: Thread? = null

    fun start() {
        running = true
        track.play()
        worker = thread(name = "FenpoPcSound") { play() }
    }

    fun offer(sound: ByteArray) = buffer.put(sound, SystemClock.elapsedRealtime())

    private fun play() {
        while (running) {
            val sound = buffer.take(SystemClock.elapsedRealtime())
            if (sound == null) {
                Thread.sleep(IDLE_MS)
                continue
            }
            // Waits until there is room, which is what keeps the time here.
            val written = track.write(sound, 0, sound.size, AudioTrack.WRITE_BLOCKING)
            if (written < 0) {
                Log.w(TAG, "Sound not played: $written")
                running = false
            }
        }
    }

    fun stop() {
        running = false
        // Unblocks a write that waits.
        runCatching { track.pause() }
        runCatching { track.flush() }
        worker?.join(JOIN_MS)
        track.release()
    }

    companion object {
        private const val TAG = "FenpoMedia"
        private const val STEREO = AudioFormat.CHANNEL_OUT_STEREO
        private const val PCM_16 = AudioFormat.ENCODING_PCM_16BIT
        private const val TRACK_MS = 40
        private const val IDLE_MS = 5L
        private const val JOIN_MS = 500L

        /** Not to be captured: it would go back to the PC with the phone's screen or sound. */
        val ATTRIBUTES: AudioAttributes =
            AudioAttributes
                .Builder()
                .setUsage(AudioAttributes.USAGE_MEDIA)
                .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                .setAllowedCapturePolicy(AudioAttributes.ALLOW_CAPTURE_BY_NONE)
                .build()
    }
}
