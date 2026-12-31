package com.fenpo.android.feature.mirror.host

import android.annotation.SuppressLint
import android.app.KeyguardManager
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.hardware.display.DisplayManager
import android.hardware.display.VirtualDisplay
import android.media.projection.MediaProjection
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.os.SystemClock
import android.util.Log
import android.view.Display
import android.view.WindowManager
import androidx.core.app.NotificationCompat
import com.fenpo.android.core.connection.host.HostScreen
import com.fenpo.android.core.host.Guest
import com.fenpo.android.core.host.GuestSession
import com.fenpo.android.core.media.BitrateController
import com.fenpo.android.core.media.LowLatencyWifi
import com.fenpo.android.core.media.MediaStreamSender
import com.fenpo.android.core.media.VideoEncoder
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.android.feature.mirror.FenpoAccessibilityService
import com.fenpo.android.feature.mirror.R
import com.fenpo.android.feature.mirror.ScreenSize
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.PcInput
import com.fenpo.protocol.v1.PcScreenStart
import com.fenpo.protocol.v1.PcScreenState
import com.fenpo.protocol.v1.PcScreenStatus
import com.fenpo.protocol.v1.StreamKind
import com.fenpo.protocol.v1.VideoCodec
import com.fenpo.protocol.v1.VideoFormat
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import kotlinx.coroutines.CoroutineExceptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import java.io.IOException
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.seconds
import com.fenpo.android.core.designsystem.R as DesignR

/**
 * This phone's screen on another phone (pc_screen.proto, on the PC's side). Android asks its user once for the
 * capture; after that it is kept, at rest while nobody looks, so that the phone can be used while nobody is
 * near it. It ends with "Stop" on the notification, after a restart, and from Android 15 when the phone is
 * locked; then this phone asks again. Everything here runs on the main thread.
 */
@Singleton
internal class SharedScreen
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
    ) : HostScreen {
        /** One phone's look at the screen. */
        private class Look(
            val session: GuestSession,
            val id: String,
            val start: PcScreenStart,
            val bitrate: BitrateController,
        ) {
            var encoder: VideoEncoder? = null
            var sender: MediaStreamSender? = null
            var input: GuestInput? = null
            var tick: Job? = null
        }

        private val main = Handler(Looper.getMainLooper())
        private val scope =
            CoroutineScope(
                SupervisorJob() + Dispatchers.Main.immediate +
                    CoroutineExceptionHandler { _, e -> Log.w(TAG, "Screen for a phone failed", e) },
            )
        private val displays = context.getSystemService(DisplayManager::class.java)
        private val wifi by lazy { LowLatencyWifi(context) }

        @Suppress("DEPRECATION") // The only kind that turns the screen on without an activity.
        private val awake =
            context
                .getSystemService(PowerManager::class.java)
                .newWakeLock(PowerManager.SCREEN_DIM_WAKE_LOCK or PowerManager.ACQUIRE_CAUSES_WAKEUP, "fenpo:screen")
                .apply { setReferenceCounted(false) }

        private var projection: MediaProjection? = null
        private var display: VirtualDisplay? = null
        private var look: Look? = null
        private var asking: Job? = null

        private val _ready = MutableStateFlow(false)
        override val ready: StateFlow<Boolean> = _ready.asStateFlow()

        private val _watcher = MutableStateFlow<String?>(null)
        override val watcher: StateFlow<String?> = _watcher.asStateFlow()

        /** The user allowed the capture; [SharedScreenService] holds it. */
        fun attach(granted: MediaProjection) {
            projection = granted
            val (width, height) = size(MAX_SIDE)
            // One for as long as the consent holds: Android 14 allows no second one for it.
            display =
                granted.createVirtualDisplay(
                    "Fenpo",
                    width,
                    height,
                    context.resources.displayMetrics.densityDpi,
                    DisplayManager.VIRTUAL_DISPLAY_FLAG_AUTO_MIRROR,
                    null,
                    null,
                    main,
                )
            displays.registerDisplayListener(turns, main)
            dismissQuestion()
            _ready.value = true
        }

        /** The capture ended, whoever ended it. */
        fun detach() {
            if (projection == null) return
            _ready.value = false
            val session = look?.session
            endLook()
            displays.unregisterDisplayListener(turns)
            display?.release()
            display = null
            projection = null
            session?.let { scope.launch { tell(it, PcScreenState.PC_SCREEN_STATE_STOPPED) } }
        }

        override fun stop() {
            scope.launch {
                asking?.cancel()
                dismissQuestion()
                projection?.stop()
            }
        }

        override suspend fun onMessage(
            session: GuestSession,
            envelope: Envelope,
            control: Boolean,
        ) = withContext<Unit>(Dispatchers.Main.immediate) {
            when (val body = envelope.body) {
                is Envelope.Body.PcScreenStart -> {
                    onStart(session, body.value, envelope.id)
                }

                is Envelope.Body.PcScreenStop -> {
                    if (look?.session === session) endLook()
                    if (look == null) stopAsking()
                }

                is Envelope.Body.RequestKeyFrame -> {
                    look?.takeIf { it.session === session }?.encoder?.requestKeyFrame()
                }

                is Envelope.Body.PcInput -> {
                    if (control) onInput(session, body.value)
                }

                else -> {
                    Unit
                }
            }
        }

        private suspend fun onStart(
            session: GuestSession,
            start: PcScreenStart,
            replyTo: Long,
        ) {
            stopAsking()
            if (_ready.value) {
                begin(session, start, replyTo)
                return
            }
            tell(session, PcScreenState.PC_SCREEN_STATE_ASKING, replyTo)
            wake()
            ask(session.guest.name)
            asking =
                scope.launch {
                    val allowed = withTimeoutOrNull(USER_TAKES) { _ready.first { it } } == true
                    dismissQuestion()
                    if (look == null) awake.release()
                    if (allowed) {
                        begin(session, start, replyTo = 0)
                    } else {
                        tell(session, PcScreenState.PC_SCREEN_STATE_NOT_ALLOWED)
                    }
                }
        }

        private suspend fun begin(
            session: GuestSession,
            start: PcScreenStart,
            replyTo: Long,
        ) {
            val before = look
            endLook()
            if (before != null && before.session !== session) {
                scope.launch { tell(before.session, PcScreenState.PC_SCREEN_STATE_STOPPED) }
            }
            wake()
            if (context.getSystemService(KeyguardManager::class.java).isDeviceLocked) {
                awake.release()
                tell(session, PcScreenState.PC_SCREEN_STATE_LOCKED, replyTo)
                return
            }
            val next = Look(session, UUID.randomUUID().toString(), start, BitrateController(KBPS, FLOOR_KBPS))
            look = next
            val video =
                try {
                    encode(next)
                } catch (e: IllegalStateException) {
                    failed(next, replyTo, e)
                    return
                } catch (e: IllegalArgumentException) {
                    failed(next, replyTo, e)
                    return
                } catch (e: IOException) {
                    failed(next, replyTo, e)
                    return
                }
            next.tick =
                scope.launch {
                    val opened = withTimeoutOrNull(OPENS) { while (next.sender == null) delay(LOOK_AGAIN) } != null
                    if (!opened) {
                        if (look === next) endLook()
                        return@launch
                    }
                    while (true) {
                        delay(BITRATE_TICK)
                        next.encoder?.setBitrate(next.bitrate.onTick(SystemClock.elapsedRealtime()))
                    }
                }
            _watcher.value = session.guest.name
            wifi.acquire()
            Log.i(TAG, "${session.guest.name} looks at the screen, ${video.width}×${video.height}")
            tell(session, PcScreenState.PC_SCREEN_STATE_STREAMING, replyTo, next.id, video)
        }

        private suspend fun failed(
            next: Look,
            replyTo: Long,
            e: Exception,
        ) {
            Log.w(TAG, "No encoder", e)
            endLook()
            tell(next.session, PcScreenState.PC_SCREEN_STATE_FAILED, replyTo)
        }

        /** A new encoder in the size the screen has now, on the same virtual display. */
        private fun encode(look: Look): VideoFormat {
            val max = look.start.max
            val wanted = maxOf(max?.width ?: 0, max?.height ?: 0).takeIf { it > 0 } ?: MAX_SIDE
            val (width, height) = size(wanted.coerceIn(LEAST_SIDE, MAX_SIDE))
            val fps = (max?.fps?.takeIf { it > 0 } ?: FPS).coerceIn(LEAST_FPS, FPS)
            val kbps = look.bitrate.currentKbps
            val old = look.encoder
            val new =
                VideoEncoder(
                    VideoCodec.VIDEO_CODEC_H264,
                    width,
                    height,
                    fps,
                    kbps,
                    onBroken = { scope.launch { if (this@SharedScreen.look === look) endLook() } },
                ) { packet -> look.sender?.offer(packet) }
            look.encoder = new
            display?.resize(width, height, context.resources.displayMetrics.densityDpi)
            display?.surface = new.surface
            old?.stop()
            return VideoFormat(
                codec = VideoCodec.VIDEO_CODEC_H264,
                width = width,
                height = height,
                fps = fps,
                bitrate_kbps = kbps,
            )
        }

        private fun size(longSide: Int): Pair<Int, Int> {
            val bounds = context.getSystemService(WindowManager::class.java).maximumWindowMetrics.bounds
            return ScreenSize.fit(bounds.width(), bounds.height(), longSide)
        }

        override suspend fun stream(
            guest: Guest,
            open: MediaStreamOpen,
            data: DataConnection,
        ) = withContext(Dispatchers.Main.immediate) {
            val now = look?.takeIf { it.id == open.stream_id && it.session.guest == guest && it.sender == null }
            if (now == null || open.kind != StreamKind.STREAM_KIND_PC_SCREEN) return@withContext
            val sender =
                MediaStreamSender.answering(open, data) {
                    now.encoder?.setBitrate(now.bitrate.onDrop(SystemClock.elapsedRealtime()))
                    now.encoder?.requestKeyFrame()
                }
            now.sender = sender
            // What was encoded before the connection was there is gone, the codec config with it.
            now.encoder?.requestKeyFrame()
            sender.run()
            if (look === now) endLook()
        }

        private fun onInput(
            session: GuestSession,
            input: PcInput,
        ) {
            val now = look?.takeIf { it.session === session } ?: return
            val service = FenpoAccessibilityService.running ?: return
            val hands = now.input ?: GuestInput(service).also { now.input = it }
            hands.perform(input)
        }

        private val turns =
            object : DisplayManager.DisplayListener {
                override fun onDisplayChanged(displayId: Int) {
                    val now = look ?: return
                    val encoder = now.encoder ?: return
                    if (displayId != Display.DEFAULT_DISPLAY) return
                    val (width, height) = size(maxOf(encoder.width, encoder.height))
                    if (width == encoder.width && height == encoder.height) return
                    scope.launch {
                        val video = encode(now)
                        tell(now.session, PcScreenState.PC_SCREEN_STATE_STREAMING, 0, now.id, video)
                    }
                }

                override fun onDisplayAdded(displayId: Int) = Unit

                override fun onDisplayRemoved(displayId: Int) = Unit
            }

        override suspend fun left(session: GuestSession) =
            withContext(Dispatchers.Main.immediate) {
                if (look?.session === session) endLook()
            }

        private fun endLook() {
            val now = look ?: return
            look = null
            now.tick?.cancel()
            now.input?.end()
            display?.surface = null
            now.sender?.close()
            now.encoder?.stop()
            _watcher.value = null
            wifi.release()
            awake.release()
            Log.i(TAG, "${now.session.guest.name} looks no more")
        }

        /** The screen goes on and stays on while somebody looks; the lock stays what it is. */
        @SuppressLint("WakelockTimeout") // Ends with the look, which ends with its connection.
        private fun wake() = awake.acquire()

        private suspend fun tell(
            session: GuestSession,
            state: PcScreenState,
            replyTo: Long = 0,
            streamId: String = "",
            video: VideoFormat? = null,
        ) {
            val status = PcScreenStatus(state = state, stream_id = streamId, video = video)
            try {
                session.send(Envelope.Body.PcScreenStatus(status), replyTo)
            } catch (e: IOException) {
                Log.i(TAG, "Not told: ${e.message}")
            }
        }

        private fun stopAsking() {
            if (asking?.isActive == true) {
                asking?.cancel()
                dismissQuestion()
                if (look == null) awake.release()
            }
            asking = null
        }

        private fun ask(name: String) {
            val manager = context.getSystemService(NotificationManager::class.java)
            manager.createNotificationChannel(
                NotificationChannel(
                    ASK_CHANNEL,
                    context.getString(R.string.mirror_channel_name),
                    NotificationManager.IMPORTANCE_HIGH,
                ),
            )
            val open =
                PendingIntent.getActivity(
                    context,
                    ASK_ID,
                    SharedScreenActivity.intent(context),
                    PendingIntent.FLAG_IMMUTABLE,
                )
            manager.notify(
                ASK_ID,
                NotificationCompat
                    .Builder(context, ASK_CHANNEL)
                    .setSmallIcon(DesignR.drawable.ic_notification)
                    .setContentTitle(context.getString(R.string.shared_screen_ask_title, name))
                    .setContentText(context.getString(R.string.shared_screen_ask_text))
                    .setPriority(NotificationCompat.PRIORITY_HIGH)
                    .setContentIntent(open)
                    .setAutoCancel(true)
                    .setTimeoutAfter(USER_TAKES.inWholeMilliseconds)
                    .build(),
            )
        }

        private fun dismissQuestion() = context.getSystemService(NotificationManager::class.java).cancel(ASK_ID)

        private companion object {
            const val TAG = "FenpoHost"

            /** The channel of the PC's own questions, which [com.fenpo.android.feature.mirror.MirrorCoordinator] has. */
            const val ASK_CHANNEL = "mirror"
            const val ASK_ID = 19
            const val MAX_SIDE = 1920
            const val LEAST_SIDE = 320
            const val FPS = 60
            const val LEAST_FPS = 15
            const val KBPS = 8000
            const val FLOOR_KBPS = 1000
            const val LOOK_AGAIN = 100L
            val BITRATE_TICK = 2.seconds
            val OPENS = 10.seconds

            /** The one who looks waits 75 seconds. */
            val USER_TAKES = 60.seconds
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class SharedScreenModule {
    @Binds
    abstract fun screen(impl: SharedScreen): HostScreen
}
