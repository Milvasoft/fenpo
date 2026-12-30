package com.fenpo.android.core.media

import android.annotation.SuppressLint
import android.content.Context
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioRecord
import android.media.MediaRecorder
import android.media.audiofx.AcousticEchoCanceler
import android.media.audiofx.AudioEffect
import android.media.audiofx.NoiseSuppressor
import android.util.Log

/** The phone's own microphone, 48 kHz with one channel. */
internal class PhoneMicSource private constructor(
    private val record: AudioRecord,
    private val effects: List<AudioEffect>,
) : MicSource {
    override fun read(
        buffer: ByteArray,
        offset: Int,
        length: Int,
    ): Int = record.read(buffer, offset, length)

    override fun close() {
        effects.forEach { runCatching { it.release() } }
        runCatching { record.stop() }
        record.release()
    }

    companion object {
        private const val TAG = "FenpoMic"
        private const val PACKETS_KEPT = 4

        /**
         * @param raw As the microphone hears it, for music; otherwise with Android's echo cancelling and
         *   noise suppression, as in a call.
         * @return `null` when another app has the microphone or the permission is gone.
         */
        @SuppressLint("MissingPermission") // The service runs only with it; without it Android says no below.
        fun open(
            context: Context,
            raw: Boolean,
        ): PhoneMicSource? {
            val bytes =
                maxOf(
                    AudioRecord.getMinBufferSize(
                        AudioCapture.SAMPLE_RATE,
                        AudioFormat.CHANNEL_IN_MONO,
                        AudioFormat.ENCODING_PCM_16BIT,
                    ),
                    MicLoop.PACKET_BYTES * PACKETS_KEPT,
                )
            val record =
                try {
                    AudioRecord
                        .Builder()
                        .setAudioSource(if (raw) rawSource(context) else MediaRecorder.AudioSource.VOICE_COMMUNICATION)
                        .setAudioFormat(
                            AudioFormat
                                .Builder()
                                .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                                .setSampleRate(AudioCapture.SAMPLE_RATE)
                                .setChannelMask(AudioFormat.CHANNEL_IN_MONO)
                                .build(),
                        ).setBufferSizeInBytes(bytes)
                        .build()
                } catch (e: UnsupportedOperationException) {
                    Log.w(TAG, "No microphone: ${e.message}")
                    return null
                } catch (e: SecurityException) {
                    Log.w(TAG, "No microphone: ${e.message}")
                    return null
                }
            // Many phones do both for this source by themselves; the others get asked for it.
            val effects = if (raw) emptyList() else effects(record.audioSessionId)
            val source = PhoneMicSource(record, effects)
            try {
                record.startRecording()
            } catch (e: IllegalStateException) {
                Log.w(TAG, "The microphone does not start: ${e.message}")
            }
            if (record.recordingState != AudioRecord.RECORDSTATE_RECORDING) {
                source.close()
                return null
            }
            return source
        }

        private fun effects(session: Int): List<AudioEffect> =
            listOfNotNull(
                if (AcousticEchoCanceler.isAvailable()) AcousticEchoCanceler.create(session) else null,
                if (NoiseSuppressor.isAvailable()) NoiseSuppressor.create(session) else null,
            ).onEach { it.enabled = true }

        /** The plainest one the phone has; for speech recognition phones must leave the sound alone, too. */
        private fun rawSource(context: Context): Int {
            val plain =
                context
                    .getSystemService(AudioManager::class.java)
                    .getProperty(AudioManager.PROPERTY_SUPPORT_AUDIO_SOURCE_UNPROCESSED)
            return if (plain.toBoolean()) {
                MediaRecorder.AudioSource.UNPROCESSED
            } else {
                MediaRecorder.AudioSource.VOICE_RECOGNITION
            }
        }
    }
}
