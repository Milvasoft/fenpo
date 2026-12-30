package com.fenpo.android.core.media

import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.content.pm.ServiceInfo
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.util.Log
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.protocol.v1.AudioCodec
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.StreamKind
import com.fenpo.protocol.v1.StreamTrack
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import javax.inject.Inject

/**
 * Plays the PC's sound in a `mediaPlayback` foreground service. It ends with the connection, a call,
 * unplugged headphones or the stop button, and never starts by itself again.
 */
@AndroidEntryPoint
class PcSoundService : Service() {
    @Inject lateinit var sound: PcSound

    @Inject lateinit var messenger: PcMessenger

    @Inject lateinit var turn: SoundTurn

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val wifi by lazy { LowLatencyWifi(this) }
    private val audio by lazy { getSystemService(AudioManager::class.java) }
    private var job: Job? = null
    private var receiver: MediaStreamReceiver? = null
    private val yieldTurn: () -> Unit = { scope.launch { stopByUser() } }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(
        intent: Intent?,
        flags: Int,
        startId: Int,
    ): Int {
        when (intent?.action) {
            ACTION_PLAY -> {
                startForeground(
                    PcSoundNotifications.PLAYING_ID,
                    PcSoundNotifications.playing(this),
                    ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PLAYBACK,
                )
                PcSoundNotifications.forgetAsking(this)
                play(intent.getStringExtra(EXTRA_STREAM))
            }

            // The PC ended it.
            ACTION_END -> {
                scope.launch { end() }
            }

            // The user did, and the PC does not know yet.
            ACTION_STOP -> {
                stopByUser()
            }

            else -> {
                if (job == null) stopSelf()
            }
        }
        return START_NOT_STICKY
    }

    private fun play(streamId: String?) {
        // A new stream of the PC replaces the one before; asking twice is asking once.
        if (job?.isActive == true && streamId == null) return
        receiver?.close()
        val before = job
        job =
            scope.launch {
                before?.cancel()
                before?.join()
                sound.set(PcSoundState.STARTING)
                val ok = stream(streamId)
                finish(if (ok) PcSoundState.OFF else PcSoundState.FAILED)
            }
    }

    /** @return `false` when no sound came. */
    private suspend fun stream(given: String?): Boolean {
        if (audio.requestAudioFocus(focus) != AudioManager.AUDIOFOCUS_REQUEST_GRANTED) {
            Log.i(TAG, "No audio focus, probably a call")
            sound.tellStopped()
            return false
        }
        turn.take(yieldTurn)
        val streamId = given ?: sound.ask() ?: return false
        val connection =
            MediaStreamReceiver(
                messenger,
                MediaStreamOpen(
                    stream_id = streamId,
                    kind = StreamKind.STREAM_KIND_PC_SOUND,
                    audio = AudioCodec.AUDIO_CODEC_PCM_S16LE,
                    audio_sample_rate = SoundBuffer.SAMPLE_RATE,
                    audio_channels = SoundBuffer.CHANNELS,
                ),
            )
        receiver = connection
        val player = PcSoundPlayer()
        val noisy =
            object : BroadcastReceiver() {
                override fun onReceive(
                    context: Context,
                    intent: Intent,
                ) = stopByUser()
            }
        ContextCompat.registerReceiver(
            this,
            noisy,
            IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY),
            ContextCompat.RECEIVER_NOT_EXPORTED,
        )
        try {
            player.start()
            wifi.acquire()
            sound.set(PcSoundState.PLAYING)
            val ok =
                connection.run { packet ->
                    if (packet.track == StreamTrack.STREAM_TRACK_AUDIO) player.offer(packet.data_.toByteArray())
                }
            Log.i(TAG, "The PC's sound ended${if (ok) "" else ", connection lost"}")
            return ok
        } finally {
            unregisterReceiver(noisy)
            wifi.release()
            player.stop()
            if (receiver === connection) receiver = null
        }
    }

    private val focus: AudioFocusRequest by lazy {
        AudioFocusRequest
            .Builder(AudioManager.AUDIOFOCUS_GAIN)
            .setAudioAttributes(PcSoundPlayer.ATTRIBUTES)
            .setOnAudioFocusChangeListener({ change ->
                // A short sound of another app only turns it down, Android does that itself.
                if (change == AudioManager.AUDIOFOCUS_LOSS || change == AudioManager.AUDIOFOCUS_LOSS_TRANSIENT) {
                    stopByUser()
                }
            }, Handler(Looper.getMainLooper()))
            .build()
    }

    /** Ended here, not by the PC: it is told, so that its speakers come back. */
    private fun stopByUser() {
        scope.launch {
            sound.tellStopped()
            end()
        }
    }

    private suspend fun end() {
        val running = job
        receiver?.close()
        running?.cancel()
        running?.join()
        // The PC may have begun a new one meanwhile.
        if (job === running) finish(PcSoundState.OFF)
    }

    private fun finish(state: PcSoundState) {
        sound.set(state)
        turn.give(yieldTurn)
        audio.abandonAudioFocusRequest(focus)
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onDestroy() {
        receiver?.close()
        scope.cancel()
        turn.give(yieldTurn)
        if (sound.state.value != PcSoundState.FAILED) sound.set(PcSoundState.OFF)
        super.onDestroy()
    }

    companion object {
        private const val TAG = "FenpoSound"
        private const val ACTION_PLAY = "com.fenpo.android.action.PLAY_PC_SOUND"
        private const val ACTION_END = "com.fenpo.android.action.END_PC_SOUND"
        private const val ACTION_STOP = "com.fenpo.android.action.STOP_PC_SOUND"
        private const val EXTRA_STREAM = "stream"

        /** @param streamId The stream the PC offered, or `null` to ask it for one. */
        internal fun playIntent(
            context: Context,
            streamId: String?,
        ): Intent = Intent(context, PcSoundService::class.java).setAction(ACTION_PLAY).putExtra(EXTRA_STREAM, streamId)

        internal fun stopIntent(context: Context): Intent =
            Intent(context, PcSoundService::class.java).setAction(ACTION_STOP)

        internal fun play(
            context: Context,
            streamId: String?,
        ) {
            ContextCompat.startForegroundService(context, playIntent(context, streamId))
        }

        /** Ends it without a word to the PC, which ended it. */
        internal fun end(context: Context) = tell(context, stopIntent(context).setAction(ACTION_END))

        internal fun stop(context: Context) = tell(context, stopIntent(context))

        /** Only a running service listens; in the background Android refuses to start one for nothing. */
        private fun tell(
            context: Context,
            intent: Intent,
        ) {
            runCatching { context.startService(intent) }
        }
    }
}
