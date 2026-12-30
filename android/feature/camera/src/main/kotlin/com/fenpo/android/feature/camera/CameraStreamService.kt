package com.fenpo.android.feature.camera

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.IBinder
import android.os.PowerManager
import android.os.SystemClock
import android.util.Log
import android.view.OrientationEventListener
import android.view.Surface
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.media.BitrateController
import com.fenpo.android.core.media.LowLatencyWifi
import com.fenpo.android.core.media.MediaStreamSender
import com.fenpo.android.core.media.VideoEncoder
import com.fenpo.protocol.v1.CameraFacing
import com.fenpo.protocol.v1.CameraSettings
import com.fenpo.protocol.v1.CameraState
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.StreamKind
import com.fenpo.protocol.v1.VideoFormat
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.util.UUID
import java.util.concurrent.atomic.AtomicBoolean
import javax.inject.Inject
import com.fenpo.android.core.designsystem.R as DesignR

/**
 * Runs the webcam (docs/ANDROID.md §10): a `camera` foreground service, started
 * from the camera screen because Android allows that type only while the app is visible. It keeps
 * streaming after the screen is left or dimmed, until the PC or the user stops it.
 */
@AndroidEntryPoint
class CameraStreamService :
    Service(),
    CameraStream {
    @Inject lateinit var coordinator: CameraCoordinator

    @Inject lateinit var messenger: PcMessenger

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    @Volatile private var session: CameraSession? = null

    @Volatile private var sender: MediaStreamSender? = null
    private val wifi by lazy { LowLatencyWifi(this) }
    private var orientation: OrientationEventListener? = null
    private var streamId = ""
    private var held = 0
    private var lastRotation = -1
    private val limit = PictureLimit()
    private var heat: PowerManager.OnThermalStatusChangedListener? = null

    /** The picture without 4K: what the PC asked for, up to 1080 lines. */
    private var ordinary = VideoFormat()

    /** The height somebody asked for last, also when there is a smaller picture now. */
    private var asked = 0

    /** One change of the picture at a time. */
    private val changing = Mutex()

    /** Read on the encoder's and the camera's threads. */
    @Volatile private var picture: Picture? = null
    private var started = false

    /** Read on the camera's thread. */
    @Volatile private var streaming = false

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(
        intent: Intent?,
        flags: Int,
        startId: Int,
    ): Int {
        if (intent?.action == ACTION_STOP) {
            stopStream()
            return START_NOT_STICKY
        }
        if (started) return START_NOT_STICKY
        started = true
        startForeground(NOTIFICATION_ID, notification(), ServiceInfo.FOREGROUND_SERVICE_TYPE_CAMERA)
        coordinator.attach(this)
        scope.launch { stream() }
        return START_NOT_STICKY
    }

    /** What the PC gets now: another one replaces it when the picture's size changes. */
    private class Picture(
        val format: VideoFormat,
        val encoder: VideoEncoder,
        val rotator: GlFrameRotator,
        val bitrate: BitrateController,
        private val inUse: AtomicBoolean,
    ) {
        val uhd: Boolean get() = format.height >= PictureLimit.UHD

        fun release() {
            inUse.set(false)
            rotator.release()
            encoder.stop()
        }
    }

    private suspend fun stream() {
        val request = coordinator.request
        val wanted = request?.video
        val codec = VideoEncoder.choose(request?.accepted?.video.orEmpty())
        val width = (wanted?.width?.takeIf { it > 0 } ?: DEFAULT_WIDTH).coerceAtMost(DEFAULT_WIDTH)
        val height = (wanted?.height?.takeIf { it > 0 } ?: DEFAULT_HEIGHT).coerceAtMost(DEFAULT_HEIGHT)
        val fps = (wanted?.fps?.takeIf { it > 0 } ?: DEFAULT_FPS).coerceAtMost(DEFAULT_FPS)
        ordinary = VideoFormat(codec = codec, width = width, height = height, fps = fps, bitrate_kbps = TARGET_KBPS)
        streamId = UUID.randomUUID().toString()
        val settings = coordinator.ui.value.settings
        asked = settings.picture_height
        limit.supported = PictureSupport.takesUhd(this, settings.facing, codec, fps)
        watchHeat()
        val mediaSender =
            MediaStreamSender(
                messenger,
                MediaStreamOpen(
                    stream_id = streamId,
                    kind = StreamKind.STREAM_KIND_CAMERA,
                    video = ordinary,
                ),
                onCongestion = {
                    picture?.let {
                        it.encoder.setBitrate(it.bitrate.onDrop(SystemClock.elapsedRealtime()))
                        it.encoder.requestKeyFrame()
                    }
                },
                onReopened = { picture?.encoder?.requestKeyFrame() },
            )
        // Before the encoder, whose first packet is the config.
        sender = mediaSender
        val first = openPicture(limit.pick(asked) >= PictureLimit.UHD)
        picture = first
        mediaSender.changeFormat(first.format)
        val camera =
            CameraSession(
                this,
                fps,
                onOpened = {
                    turnUpright()
                    // Another lens may have no light: turned upright, 1× comes from the ultra-wide.
                    if (streaming) scope.launch { reportStreaming() }
                },
                onNotConfigured = { reason -> scope.launch { onNotConfigured(reason) } },
            ) { reason -> scope.launch { fail(reason) } }
        session = camera
        camera.start(settings, first.rotator.inputSurface, first.uhd)
        orientation =
            object : OrientationEventListener(this) {
                override fun onOrientationChanged(degrees: Int) {
                    if (degrees == ORIENTATION_UNKNOWN) return
                    // Only a clear turn changes the way it is held: around 45° the picture flipped
                    // between portrait and landscape on the PC (device test, 17 October).
                    if (GlFrameRotator.angleBetween(degrees, held) < TURN_MARGIN) return
                    held = GlFrameRotator.quarter(degrees)
                    turnUpright()
                }
            }.also { it.enable() }
        report(CameraState.CAMERA_STATE_STARTING)
        scope.launch {
            delay(STREAMING_AFTER_MS)
            if (sender != null) {
                streaming = true
                reportStreaming()
            }
        }
        scope.launch {
            while (isActive) {
                delay(BITRATE_TICK_MS)
                picture?.let { it.encoder.setBitrate(it.bitrate.onTick(SystemClock.elapsedRealtime())) }
            }
        }
        wifi.acquire()
        val ok = mediaSender.run()
        Log.i(TAG, "Camera stream $streamId ended${if (ok) "" else " (connection lost or no Wi-Fi)"}")
        if (sender != null) {
            if (ok) stopStream() else fail("The connection to the PC was lost")
        }
    }

    /** The turn depends on the lens as well as the hand: work it out again when either changes. */
    private fun turnUpright() {
        val camera = session ?: return
        val upright = picture ?: return
        val rotation = GlFrameRotator.rotationFor(camera.sensorOrientation, held, camera.isFront)
        if (rotation != lastRotation) {
            lastRotation = rotation
            Log.i(
                TAG,
                "Upright: held $held°, sensor ${camera.sensorOrientation}°, front ${camera.isFront}, turn $rotation°",
            )
        }
        upright.rotator.orient(camera.sensorOrientation, held, camera.isFront)
        val turned = rotation % HALF_TURN != 0
        camera.setCropCompensation(if (turned) upright.format.width.toFloat() / upright.format.height else 1f)
    }

    /** An encoder with its rotator for a 4K picture, or the ordinary one when 4K does not start. */
    private fun openPicture(uhd: Boolean): Picture {
        if (!uhd) return openPicture(ordinary, FLOOR_KBPS)
        val large =
            ordinary.copy(width = PictureLimit.UHD_WIDTH, height = PictureLimit.UHD, bitrate_kbps = UHD_TARGET_KBPS)
        return try {
            openPicture(large, UHD_FLOOR_KBPS)
        } catch (e: RuntimeException) {
            Log.w(TAG, "No 4K encoder: ${e.message}")
            limit.fail()
            openPicture(ordinary, FLOOR_KBPS)
        }
    }

    private fun openPicture(
        format: VideoFormat,
        floorKbps: Int,
    ): Picture {
        val inUse = AtomicBoolean(true)
        val encoder =
            VideoEncoder(
                format.codec,
                format.width,
                format.height,
                format.fps,
                format.bitrate_kbps,
                onBroken = { scope.launch { onEncoderBroken() } },
            ) { packet ->
                // What the one before still had in it would come between the new config and its key frame.
                if (inUse.get()) sender?.offer(packet)
            }
        val rotator =
            try {
                GlFrameRotator(encoder.surface, format.width, format.height)
            } catch (e: RuntimeException) {
                encoder.stop()
                throw e
            }
        Log.i(TAG, "Picture ${format.width}×${format.height}, ${format.bitrate_kbps} kbps")
        return Picture(
            format,
            encoder,
            rotator,
            BitrateController(format.bitrate_kbps, floorKbps),
            inUse,
        )
    }

    /**
     * Applies [settings]; another picture size starts another encoder on the same connection. The camera lets go of
     * the old one first: not every phone runs two encoders of these sizes at once.
     */
    private suspend fun change(settings: CameraSettings) =
        changing.withLock {
            val camera = session ?: return@withLock
            val before = picture ?: return@withLock
            // The height the PC and the screen were told comes back with every other setting: that is no new wish.
            val height = settings.picture_height
            if (height > 0 && height != before.format.height) asked = height
            val facing =
                settings.facing.takeIf { it != CameraFacing.CAMERA_FACING_UNSPECIFIED } ?: camera.current().facing
            limit.supported = PictureSupport.takesUhd(this, facing, ordinary.codec, ordinary.fps)
            val uhd = limit.pick(asked) >= PictureLimit.UHD
            if (before.uhd == uhd) {
                camera.apply(settings)
                return@withLock
            }
            camera.detach(nextUhd = uhd)
            // The stream can have ended in the meantime.
            if (session !== camera) return@withLock
            picture = null
            before.release()
            val next =
                try {
                    openPicture(uhd)
                } catch (e: RuntimeException) {
                    fail("The video encoder did not start: ${e.message}")
                    return@withLock
                }
            picture = next
            sender?.changeFormat(next.format)
            camera.apply(settings)
            camera.attach(next.rotator.inputSurface, next.uhd)
            turnUpright()
        }

    /** The camera does not take its outputs: with 4K that can be the size, and the ordinary picture is tried. */
    private suspend fun onNotConfigured(reason: String) {
        if (picture?.uhd != true) {
            if (session != null) fail(reason)
            return
        }
        Log.w(TAG, "No 4K from the camera: $reason")
        limit.fail()
        changeToLimit()
    }

    private suspend fun onEncoderBroken() {
        if (picture?.uhd != true) return
        Log.w(TAG, "The 4K encoder gave up")
        limit.fail()
        changeToLimit()
    }

    private suspend fun changeToLimit() {
        val camera = session ?: return
        change(camera.current().copy(picture_height = asked))
        reportStreaming()
    }

    private fun watchHeat() {
        val power = getSystemService(PowerManager::class.java)
        limit.onThermalStatus(power.currentThermalStatus)
        val listener =
            PowerManager.OnThermalStatusChangedListener { status ->
                if (limit.onThermalStatus(status)) {
                    Log.i(TAG, "Thermal status $status, up to ${limit.max} lines")
                    scope.launch { changeToLimit() }
                }
            }
        power.addThermalStatusListener(mainExecutor, listener)
        heat = listener
    }

    override fun setPreview(surface: Surface?) {
        session?.setPreview(surface)
    }

    override fun applySettings(settings: CameraSettings) {
        if (session == null) return
        scope.launch {
            change(settings)
            delay(SETTINGS_REPORT_MS)
            reportStreaming()
        }
    }

    private suspend fun reportStreaming() = report(CameraState.CAMERA_STATE_STREAMING)

    private suspend fun report(state: CameraState) {
        val camera = session ?: return
        val notice = limit.notice(asked)
        coordinator.report(
            state,
            streamId,
            picture?.format,
            camera,
            limit,
            notice,
            reason =
                when (notice) {
                    PictureNotice.NONE -> ""
                    PictureNotice.HOT -> "The phone is too hot for 4K"
                    PictureNotice.FAILED -> "4K did not start on this phone"
                },
        )
    }

    override fun requestKeyFrame(streamId: String) {
        if (streamId == this.streamId || streamId.isEmpty()) picture?.encoder?.requestKeyFrame()
    }

    override fun stopStream() {
        scope.launch {
            release()
            coordinator.report(CameraState.CAMERA_STATE_STOPPED, streamId)
            finish()
        }
    }

    private suspend fun fail(reason: String) {
        Log.w(TAG, "Camera failed: $reason")
        release()
        coordinator.report(CameraState.CAMERA_STATE_FAILED, streamId, reason = reason)
        finish()
    }

    private fun release() {
        streaming = false
        wifi.release()
        orientation?.disable()
        orientation = null
        sender?.close()
        sender = null
        session?.stop()
        session = null
        picture?.release()
        picture = null
        heat?.let { getSystemService(PowerManager::class.java).removeThermalStatusListener(it) }
        heat = null
    }

    private fun finish() {
        coordinator.detach(this)
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    override fun onDestroy() {
        release()
        coordinator.detach(this)
        scope.cancel()
        super.onDestroy()
    }

    private fun notification(): Notification {
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_ID,
                getString(R.string.camera_live_channel_name),
                NotificationManager.IMPORTANCE_LOW,
            ),
        )
        val open = PendingIntent.getActivity(this, 0, CameraActivity.intent(this), PendingIntent.FLAG_IMMUTABLE)
        val stop =
            PendingIntent.getService(
                this,
                1,
                Intent(this, CameraStreamService::class.java).setAction(ACTION_STOP),
                PendingIntent.FLAG_IMMUTABLE,
            )
        return NotificationCompat
            .Builder(this, CHANNEL_ID)
            .setSmallIcon(DesignR.drawable.ic_notification)
            .setContentTitle(getString(R.string.camera_live_title))
            .setContentText(
                coordinator.ui.value.consumer
                    .ifEmpty { getString(R.string.camera_live_text) },
            ).setContentIntent(open)
            .setOngoing(true)
            .setSilent(true)
            .addAction(0, getString(R.string.camera_stop), stop)
            .build()
    }

    companion object {
        private const val TAG = "FenpoCamera"
        private const val CHANNEL_ID = "camera_live"
        private const val NOTIFICATION_ID = 5
        private const val ACTION_STOP = "com.fenpo.android.action.STOP_CAMERA"
        private const val DEFAULT_WIDTH = 1920
        private const val DEFAULT_HEIGHT = 1080
        private const val DEFAULT_FPS = 30
        private const val TARGET_KBPS = 6000
        private const val FLOOR_KBPS = 1500
        private const val UHD_TARGET_KBPS = 25_000
        private const val UHD_FLOOR_KBPS = 10_000
        private const val BITRATE_TICK_MS = 2_000L
        private const val STREAMING_AFTER_MS = 1_500L
        private const val SETTINGS_REPORT_MS = 500L
        private const val HALF_TURN = 180
        private const val TURN_MARGIN = 60

        /** Starts the stream; call only from the visible camera screen (camera FGS rule). */
        fun start(context: Context) {
            ContextCompat.startForegroundService(context, Intent(context, CameraStreamService::class.java))
        }

        fun stop(context: Context) {
            context.startService(Intent(context, CameraStreamService::class.java).setAction(ACTION_STOP))
        }
    }
}
