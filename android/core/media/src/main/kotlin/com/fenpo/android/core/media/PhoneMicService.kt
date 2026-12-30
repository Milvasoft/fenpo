package com.fenpo.android.core.media

import android.app.ForegroundServiceStartNotAllowedException
import android.app.NotificationManager
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.AudioManager
import android.os.IBinder
import android.os.SystemClock
import android.util.Log
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.protocol.v1.AudioCodec
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.StreamKind
import com.fenpo.protocol.v1.StreamPacket
import com.fenpo.protocol.v1.StreamTrack
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import okio.ByteString.Companion.toByteString
import java.util.UUID
import javax.inject.Inject
import kotlin.concurrent.thread

/**
 * Sends the phone's microphone to the PC in a `microphone` foreground service, also with the screen
 * off. It ends with the connection or the stop button and never starts by itself again; a call pauses
 * it.
 */
@AndroidEntryPoint
class PhoneMicService : Service() {
    @Inject lateinit var mic: PhoneMic

    @Inject lateinit var messenger: PcMessenger

    @Inject lateinit var settings: SettingsRepository

    private val wifi by lazy { LowLatencyWifi(this) }
    private val audio by lazy { getSystemService(AudioManager::class.java) }
    private var session: Session? = null
    private var lastStart = 0

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(
        intent: Intent?,
        flags: Int,
        startId: Int,
    ): Int {
        lastStart = startId
        val running = session
        when (intent?.action) {
            ACTION_START -> if (running == null) begin() else running.show()
            ACTION_MUTE -> running?.mute(intent.getBooleanExtra(EXTRA_MUTED, true))
            ACTION_STOP -> running?.stop()
        }
        if (session == null) stopSelf(startId)
        return START_NOT_STICKY
    }

    private fun begin() {
        val now = Session().also { session = it }
        mic.attach(now)
        try {
            now.show()
        } catch (e: SecurityException) {
            // The permission went away, or Fenpo is no longer on the screen.
            Log.w(TAG, "No microphone in the background: ${e.message}")
            now.end(failed = true, "Not allowed by Android")
            return
        } catch (e: ForegroundServiceStartNotAllowedException) {
            Log.w(TAG, "No microphone in the background: ${e.message}")
            now.end(failed = true, "Not allowed by Android")
            return
        }
        now.run()
    }

    override fun onDestroy() {
        session?.end(failed = false)
        super.onDestroy()
    }

    /** One time of listening, from its start to its end. All of it but [send] is for the main thread. */
    private inner class Session : PhoneMic.Running {
        override val streamId = UUID.randomUUID().toString()
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
        private var muted = false
        private var inCall = false

        @Volatile private var over = false

        private val sender =
            MediaStreamSender(
                messenger,
                MediaStreamOpen(
                    stream_id = streamId,
                    kind = StreamKind.STREAM_KIND_PHONE_MIC,
                    audio = AudioCodec.AUDIO_CODEC_PCM_S16LE,
                    audio_sample_rate = AudioCapture.SAMPLE_RATE,
                    audio_channels = AudioCapture.CHANNELS,
                ),
                onCongestion = {},
            )

        private val loop =
            MicLoop(
                open = { raw -> PhoneMicSource.open(this@PhoneMicService, raw) },
                onPacket = ::send,
                onLevel = { if (!over) mic.heard(it) },
                pause = Thread::sleep,
                now = SystemClock::elapsedRealtime,
            )

        private val modes =
            AudioManager.OnModeChangedListener { mode ->
                inCall = PhoneMic.isCall(mode)
                changed()
            }

        fun show() {
            startForeground(
                PhoneMicNotifications.LISTENING_ID,
                PhoneMicNotifications.listening(this@PhoneMicService, muted, inCall),
                ServiceInfo.FOREGROUND_SERVICE_TYPE_MICROPHONE,
            )
        }

        fun run() {
            scope.launch { stream() }
            // A PC that goes away without a word is noticed by the session first.
            scope.launch {
                messenger.wifi.first { !it }
                end(failed = false)
            }
        }

        private suspend fun stream() {
            val raw = settings.settings.map { it.rawMicrophone }.distinctUntilChanged()
            loop.raw = raw.first()
            scope.launch { raw.collect { loop.raw = it } }
            audio.addOnModeChangedListener(mainExecutor, modes)
            inCall = PhoneMic.isCall(audio.mode)
            // The PC knows the stream before its connection comes.
            mic.listens()
            changed()
            wifi.acquire()
            listen()
            val ok = sender.run()
            Log.i(TAG, "The microphone ended${if (ok) "" else " (connection lost or no Wi-Fi)"}")
            end(failed = !ok, if (ok) "" else "No connection")
        }

        private fun listen() {
            thread(name = "FenpoMic") {
                var ok = true
                while (!over && ok) ok = loop.step()
                loop.release()
                if (!ok) goodbye.launch { end(failed = true, "The microphone cannot be opened") }
            }
        }

        private fun send(pcm: ByteArray) =
            sender.offer(
                StreamPacket(
                    track = StreamTrack.STREAM_TRACK_AUDIO,
                    pts_us = System.nanoTime() / NANOS_PER_MICRO,
                    data_ = pcm.toByteString(),
                ),
            )

        /** Muted, called or neither: the microphone, the notification and the PC follow. */
        private fun changed() {
            if (over) return
            loop.quiet = muted || inCall
            getSystemService(NotificationManager::class.java)
                .notify(
                    PhoneMicNotifications.LISTENING_ID,
                    PhoneMicNotifications.listening(this@PhoneMicService, muted, inCall),
                )
            scope.launch { mic.quiet(muted, inCall) }
        }

        override fun mute(muted: Boolean) {
            scope.launch {
                this@Session.muted = muted
                changed()
            }
        }

        override fun stop() {
            scope.launch { end(failed = false) }
        }

        fun end(
            failed: Boolean,
            reason: String = "",
        ) {
            if (over) return
            over = true
            audio.removeOnModeChangedListener(modes)
            wifi.release()
            sender.close()
            // Not in the scope of this session, which ends here.
            goodbye.launch { mic.detach(this@Session, failed, reason) }
            session = null
            stopForeground(STOP_FOREGROUND_REMOVE)
            // Not when a new start is on its way already.
            stopSelf(lastStart)
            scope.cancel()
        }
    }

    companion object {
        private const val TAG = "FenpoMic"
        private const val ACTION_START = "com.fenpo.android.action.START_MICROPHONE"
        private const val ACTION_MUTE = "com.fenpo.android.action.MUTE_MICROPHONE"
        private const val ACTION_STOP = "com.fenpo.android.action.STOP_MICROPHONE"
        private const val EXTRA_MUTED = "muted"
        private const val NANOS_PER_MICRO = 1000L
        private val goodbye = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

        /** Only while Fenpo is on the screen: Android keeps the microphone from apps behind it. */
        internal fun start(context: Context) {
            ContextCompat.startForegroundService(context, intent(context, ACTION_START))
        }

        internal fun muteIntent(
            context: Context,
            muted: Boolean,
        ): Intent = intent(context, ACTION_MUTE).putExtra(EXTRA_MUTED, muted)

        internal fun stopIntent(context: Context): Intent = intent(context, ACTION_STOP)

        private fun intent(
            context: Context,
            action: String,
        ): Intent = Intent(context, PhoneMicService::class.java).setAction(action)
    }
}
