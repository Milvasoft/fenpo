package com.fenpo.android.feature.mirror

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import androidx.core.content.IntentCompat
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.media.AudioCapture
import com.fenpo.android.core.media.LowLatencyWifi
import com.fenpo.android.core.media.MediaStreamSender
import com.fenpo.android.core.media.SoundTurn
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.ScreenState
import com.fenpo.protocol.v1.StreamKind
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import java.util.UUID
import javax.inject.Inject
import com.fenpo.android.core.designsystem.R as DesignR

/**
 * Sends what the phone plays to the PC: Android's playback capture under the screen capture consent,
 * without ever making a picture. Newer Android versions end the consent when the phone locks, and
 * the sound with it.
 */
@AndroidEntryPoint
class PhoneSoundService : Service() {
    @Inject lateinit var sound: PhoneSound

    @Inject lateinit var messenger: PcMessenger

    @Inject lateinit var turn: SoundTurn

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private val wifi by lazy { LowLatencyWifi(this) }
    private var projection: MediaProjection? = null
    private var capture: AudioCapture? = null
    private var sender: MediaStreamSender? = null
    private var streamId = ""
    private var started = false
    private var ended = false
    private val stop: () -> Unit = { scope.launch { end(ScreenState.SCREEN_STATE_STOPPED) } }

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(
        intent: Intent?,
        flags: Int,
        startId: Int,
    ): Int {
        if (intent?.action == ACTION_STOP) {
            if (started) stop() else stopSelf()
            return START_NOT_STICKY
        }
        if (started || intent == null) return START_NOT_STICKY
        started = true
        startForeground(NOTIFICATION_ID, notification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
        val result = intent.getIntExtra(EXTRA_RESULT, 0)
        val data = IntentCompat.getParcelableExtra(intent, EXTRA_DATA, Intent::class.java)
        val granted = data?.let { getSystemService(MediaProjectionManager::class.java).getMediaProjection(result, it) }
        sound.attach(stop)
        turn.take(stop)
        scope.launch {
            if (granted == null) {
                end(ScreenState.SCREEN_STATE_FAILED, "No capture consent")
            } else {
                projection = granted
                stream(granted)
            }
        }
        return START_NOT_STICKY
    }

    private suspend fun stream(granted: MediaProjection) {
        granted.registerCallback(
            object : MediaProjection.Callback() {
                override fun onStop() = this@PhoneSoundService.stop()
            },
            Handler(Looper.getMainLooper()),
        )
        streamId = UUID.randomUUID().toString()
        val connection =
            MediaStreamSender(
                messenger,
                MediaStreamOpen(
                    stream_id = streamId,
                    kind = StreamKind.STREAM_KIND_PHONE_SOUND,
                    audio = sound.codec,
                    audio_sample_rate = AudioCapture.SAMPLE_RATE,
                    audio_channels = STEREO,
                ),
                onCongestion = {},
            )
        try {
            capture = AudioCapture.playback(granted, sound.codec, STEREO, connection::offer).also { it.start() }
        } catch (e: UnsupportedOperationException) {
            Log.w(TAG, "The phone's sound cannot be captured: ${e.message}")
            end(ScreenState.SCREEN_STATE_FAILED, "Playback capture refused")
            return
        }
        sender = connection
        // A PC that goes away without a word is noticed by the session first.
        scope.launch {
            messenger.wifi.first { !it }
            stop()
        }
        sound.report(ScreenState.SCREEN_STATE_STREAMING, streamId)
        wifi.acquire()
        val ok = connection.run()
        Log.i(TAG, "The phone's sound ended${if (ok) "" else " (connection lost or no Wi-Fi)"}")
        end(if (ok) ScreenState.SCREEN_STATE_STOPPED else ScreenState.SCREEN_STATE_FAILED)
    }

    private suspend fun end(
        state: ScreenState,
        reason: String = "",
    ) {
        if (ended) return
        ended = true
        release()
        sound.report(state, streamId, reason)
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    private fun release() {
        wifi.release()
        capture?.stop()
        capture = null
        sender?.close()
        sender = null
        projection?.stop()
        projection = null
        sound.detach(stop)
        turn.give(stop)
    }

    override fun onDestroy() {
        ended = true
        release()
        scope.cancel()
        super.onDestroy()
    }

    private fun notification(): Notification {
        getSystemService(NotificationManager::class.java).createNotificationChannel(
            NotificationChannel(
                CHANNEL_ID,
                getString(R.string.phone_sound_channel),
                NotificationManager.IMPORTANCE_LOW,
            ),
        )
        val stop =
            PendingIntent.getService(
                this,
                1,
                Intent(this, PhoneSoundService::class.java).setAction(ACTION_STOP),
                PendingIntent.FLAG_IMMUTABLE,
            )
        return NotificationCompat
            .Builder(this, CHANNEL_ID)
            .setSmallIcon(DesignR.drawable.ic_notification)
            .setContentTitle(getString(R.string.phone_sound_live_title))
            .setContentText(getString(R.string.phone_sound_live_text))
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setOngoing(true)
            .setSilent(true)
            .addAction(0, getString(R.string.mirror_stop), stop)
            .build()
    }

    companion object {
        private const val TAG = "FenpoSound"
        private const val CHANNEL_ID = "phone_sound_live"
        private const val NOTIFICATION_ID = 15
        private const val ACTION_STOP = "com.fenpo.android.action.STOP_PHONE_SOUND"
        private const val EXTRA_RESULT = "result"
        private const val EXTRA_DATA = "data"
        private const val STEREO = 2

        /** Starts with the consent the user just gave. */
        fun start(
            context: Context,
            resultCode: Int,
            data: Intent,
        ) {
            ContextCompat.startForegroundService(
                context,
                Intent(context, PhoneSoundService::class.java)
                    .putExtra(EXTRA_RESULT, resultCode)
                    .putExtra(EXTRA_DATA, data),
            )
        }
    }
}
