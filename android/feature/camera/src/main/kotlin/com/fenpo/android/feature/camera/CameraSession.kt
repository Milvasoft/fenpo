package com.fenpo.android.feature.camera

import android.annotation.SuppressLint
import android.content.Context
import android.graphics.Rect
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CameraMetadata
import android.hardware.camera2.CaptureRequest
import android.hardware.camera2.params.OutputConfiguration
import android.hardware.camera2.params.SessionConfiguration
import android.os.Handler
import android.os.HandlerThread
import android.util.Log
import android.util.Range
import android.view.Surface
import com.fenpo.protocol.v1.CameraFacing
import com.fenpo.protocol.v1.CameraSettings
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.withTimeoutOrNull
import java.util.concurrent.Executor

/**
 * Camera2 for the webcam (docs/ANDROID.md §10): one capture session feeds the encoder and, while
 * the camera screen is open, its preview. CameraX's `Preview` gives frames to a single surface,
 * which is why this uses Camera2. Zoom uses `CONTROL_ZOOM_RATIO`. (Centring on the face was
 * removed: it did not work well enough, Buğra's decision, 18 October.)
 *
 * Frames come in the sensor's orientation; [GlFrameRotator] turns them upright for the PC using
 * [sensorOrientation] and [isFront].
 *
 * Zoom is relative to the facing's main lens. Below what the main lens reaches (0,5, or the phone
 * held upright, where the rotator crops by about 1.8) the session moves to the back's ultra-wide
 * lens when the phone shows it to apps, like a webcam held upright keeps its field of view.
 *
 * @param onNotConfigured The camera is open but does not take its outputs, which can be the picture's size.
 */
class CameraSession(
    context: Context,
    private val fps: Int,
    private val onOpened: () -> Unit = {},
    private val onNotConfigured: (String) -> Unit,
    private val onFailure: (String) -> Unit,
) {
    private val manager = context.getSystemService(CameraManager::class.java)
    private val thread = HandlerThread("FenpoCamera").apply { start() }
    private val handler = Handler(thread.looper)
    private val executor = Executor { handler.post(it) }

    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var previewSurface: Surface? = null

    /** Where the PC's picture goes; `null` while the encoder changes. */
    private var output: Surface? = null

    /** The picture is 4K, which the ultra-wide lens may not have. */
    private var uhd = false

    @Volatile private var settings = CameraSettings(facing = CameraFacing.CAMERA_FACING_BACK, zoom = 1f)
    private var activeArray = Rect()
    private var zoomRange = Range(1f, 1f)
    private var lenses = Lenses(main = Lens(id = "", reach = 1f, uhd = false), wide = null)
    private var lens = lenses.main
    private var mainMinZoom = 1f
    private var opening: String? = null

    /** What the zoom setting may be with the lenses of this facing. */
    private var limits = Range(1f, 1f)

    /** Whether the lens in use has a light next to it; the ultra-wide often has none. */
    @Volatile var lightAvailable: Boolean = false
        private set

    /** The largest zoom worth offering for the current camera; 0 before one is open. */
    @Volatile var maxZoom: Float = 0f
        private set

    /** Zoom ratios worth offering for the current camera (design: 0,5 / 1× / 2). */
    var zoomPresets: List<Float> = listOf(1f)
        private set

    /** How the open camera's sensor is mounted, in degrees. */
    @Volatile var sensorOrientation: Int = 0
        private set

    /** Whether the open camera faces the user. */
    @Volatile var isFront: Boolean = false
        private set

    /** Whether the phone has a front camera to flip to. */
    val frontAvailable: Boolean
        get() = lensesFor(CameraFacing.CAMERA_FACING_FRONT) != null

    /** Opens the camera for [initial], without its light; reports problems through `onFailure`. */
    fun start(
        initial: CameraSettings,
        surface: Surface,
        uhd: Boolean,
    ) {
        handler.post {
            output = surface
            this.uhd = uhd
            open(initial.copy(light = false))
        }
    }

    /**
     * Stops sending pictures to the surface in use, which may be released when this returns. The camera stays open.
     *
     * @param nextUhd Whether 4K comes next; the lens for it is chosen from now on.
     */
    suspend fun detach(nextUhd: Boolean) {
        val idle = CompletableDeferred<Unit>()
        handler.post {
            output = null
            uhd = nextUhd
            val running = session
            session = null
            if (running == null) {
                idle.complete(Unit)
            } else {
                closing = idle
                running.close()
            }
        }
        // Some cameras never say that they are done.
        withTimeoutOrNull(CLOSE_TIMEOUT) { idle.await() }
    }

    /** Goes on with a picture of another size after [detach]. */
    fun attach(
        surface: Surface,
        uhd: Boolean,
    ) {
        handler.post {
            output = surface
            this.uhd = uhd
            limitZoom()
            settings = settings.copy(zoom = limits.clamp(settings.zoom))
            // The lens in use may be one that cannot do this size.
            if (device != null && wantedLens().id != lens.id) follow() else configure()
        }
    }

    private var closing: CompletableDeferred<Unit>? = null

    /** Applies new settings: another facing reopens the camera, the rest changes the request. */
    fun apply(next: CameraSettings) {
        handler.post {
            val facingChanged = next.facing != CameraFacing.CAMERA_FACING_UNSPECIFIED && next.facing != settings.facing
            if (facingChanged) {
                closeCamera()
                // The light is on the back; it would shine unseen while the user looks at the front.
                open(if (next.facing == CameraFacing.CAMERA_FACING_FRONT) next.copy(light = false) else next)
            } else {
                settings =
                    next.copy(
                        facing = settings.facing,
                        zoom = if (next.zoom > 0f) limits.clamp(next.zoom) else settings.zoom,
                        light = next.light && lightAvailable,
                    )
                follow()
            }
        }
    }

    @Volatile private var cropCompensation = 1f

    /**
     * How much [GlFrameRotator] crops (1 in landscape, about 1.8 when the phone is upright): the
     * camera zooms out by as much, on the ultra-wide lens when the main one cannot, so the PC sees
     * the field of view the zoom setting means instead of a close-up (device test, 16 October:
     * the S10+'s main lens stops at 1×, its ultra-wide sees about twice as wide).
     */
    fun setCropCompensation(factor: Float) {
        handler.post {
            if (factor == cropCompensation) return@post
            cropCompensation = factor
            follow()
        }
    }

    /** The zoom ratio on the open lens that gives the field of view [settings] mean. */
    private fun effectiveZoom(): Float =
        (settings.zoom * lens.reach / cropCompensation).coerceIn(zoomRange.lower, zoomRange.upper)

    /** The lens the current zoom and crop need: the ultra-wide only where the main one is too narrow. */
    private fun wantedLens(): Lens {
        val wide = usableWide ?: return lenses.main
        return if (settings.zoom / cropCompensation < mainMinZoom) wide else lenses.main
    }

    /** Moves to the lens the settings need, or changes the request on the open one. */
    private fun follow() {
        val next = wantedLens()
        if (next.id != lens.id) {
            closeCamera()
            openLens(next)
        } else {
            repeat()
        }
    }

    /** The camera screen's preview surface, or `null` when the screen is gone. */
    fun setPreview(surface: Surface?) {
        handler.post {
            if (surface == previewSurface) return@post
            previewSurface = surface
            if (device != null) configure()
        }
    }

    /** The settings as applied. */
    fun current(): CameraSettings = settings

    fun stop() {
        handler.post {
            closeCamera()
            thread.quitSafely()
        }
    }

    private fun open(wanted: CameraSettings) {
        val asked =
            if (wanted.facing ==
                CameraFacing.CAMERA_FACING_UNSPECIFIED
            ) {
                CameraFacing.CAMERA_FACING_BACK
            } else {
                wanted.facing
            }
        val facing = if (lensesFor(asked) != null) asked else CameraFacing.CAMERA_FACING_BACK
        val found = lensesFor(facing)
        if (found == null) {
            onFailure("No camera")
            return
        }
        lenses = found
        limitZoom()
        settings =
            wanted.copy(
                facing = facing,
                zoom = wanted.zoom.takeIf { it > 0f }?.let { limits.clamp(it) } ?: 1f,
            )
        openLens(wantedLens())
    }

    /** The ultra-wide, unless it lacks the picture's size. */
    private val usableWide: Lens? get() = lenses.wide?.takeIf { !uhd || it.uhd }

    /** What the zoom may be with these lenses and this picture. */
    private fun limitZoom() {
        if (lenses.main.id.isEmpty()) return
        val mainRange = zoomRangeOf(lenses.main.id)
        mainMinZoom = mainRange.lower
        // Zoom settings are on the main lens's scale; the ultra-wide reaches below its 1×.
        limits = Range(usableWide?.let { zoomRangeOf(it.id).lower / it.reach } ?: mainRange.lower, mainRange.upper)
        zoomPresets = presets(limits)
        maxZoom = maxZoom(limits)
    }

    @SuppressLint("MissingPermission") // The camera screen asks for CAMERA before this service starts.
    private fun openLens(next: Lens) {
        lens = next
        val characteristics = manager.getCameraCharacteristics(next.id)
        sensorOrientation = characteristics.get(CameraCharacteristics.SENSOR_ORIENTATION) ?: 0
        isFront = characteristics.get(CameraCharacteristics.LENS_FACING) == CameraMetadata.LENS_FACING_FRONT
        activeArray = characteristics.get(CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE) ?: Rect()
        zoomRange = zoomRangeOf(next.id)
        lightAvailable = characteristics.get(CameraCharacteristics.FLASH_INFO_AVAILABLE) == true
        if (!lightAvailable) settings = settings.copy(light = false)
        // One camera opens at a time; a lens wanted while another opens follows when that one is in.
        if (opening != null) return
        opening = next.id
        Log.i(TAG, "Opening camera ${next.id} (reach ${"%.2f".format(next.reach)}, zoom ${effectiveZoom()})")
        manager.openCamera(
            next.id,
            executor,
            object : CameraDevice.StateCallback() {
                override fun onOpened(camera: CameraDevice) {
                    opening = null
                    if (camera.id != lens.id || device != null) {
                        camera.close()
                        if (device == null) openLens(lens)
                        return
                    }
                    device = camera
                    onOpened()
                    configure()
                }

                override fun onDisconnected(camera: CameraDevice) {
                    camera.close()
                    if (opening == camera.id) opening = null
                    if (camera.id != lens.id) {
                        if (device == null && opening == null) openLens(lens)
                        return
                    }
                    device = null
                    onFailure("Another app took the camera")
                }

                override fun onError(
                    camera: CameraDevice,
                    error: Int,
                ) {
                    camera.close()
                    if (opening == camera.id) opening = null
                    if (camera.id != lens.id) {
                        if (device == null && opening == null) openLens(lens)
                        return
                    }
                    device = null
                    onFailure(
                        if (error ==
                            ERROR_CAMERA_IN_USE
                        ) {
                            "The camera is in use by another app"
                        } else {
                            "Camera error $error"
                        },
                    )
                }
            },
        )
    }

    private fun configure() {
        val camera = device ?: return
        session?.close()
        session = null
        val target = output ?: return
        val outputs = listOfNotNull(target, previewSurface).map { OutputConfiguration(it) }
        val config =
            SessionConfiguration(
                SessionConfiguration.SESSION_REGULAR,
                outputs,
                executor,
                object : CameraCaptureSession.StateCallback() {
                    override fun onConfigured(configured: CameraCaptureSession) {
                        session = configured
                        repeat()
                    }

                    override fun onConfigureFailed(failed: CameraCaptureSession) {
                        // One that was given up in the meantime says nothing about the picture now.
                        if (target === output) onNotConfigured("The camera could not be configured")
                    }

                    override fun onClosed(closed: CameraCaptureSession) {
                        closing?.complete(Unit)
                        closing = null
                    }
                },
            )
        runCatching {
            camera.createCaptureSession(
                config,
            )
        }.onFailure { onNotConfigured(it.message ?: "Camera session failed") }
    }

    private fun repeat() {
        val camera = device ?: return
        val current = session ?: return
        val target = output ?: return
        val request =
            camera.createCaptureRequest(CameraDevice.TEMPLATE_RECORD).apply {
                addTarget(target)
                previewSurface?.let { addTarget(it) }
                set(CaptureRequest.CONTROL_AE_TARGET_FPS_RANGE, Range(fps, fps))
                set(CaptureRequest.CONTROL_VIDEO_STABILIZATION_MODE, CameraMetadata.CONTROL_VIDEO_STABILIZATION_MODE_ON)
                set(CaptureRequest.CONTROL_ZOOM_RATIO, effectiveZoom())
                // The template's auto exposure leaves the flash to the app.
                set(
                    CaptureRequest.FLASH_MODE,
                    if (settings.light) CameraMetadata.FLASH_MODE_TORCH else CameraMetadata.FLASH_MODE_OFF,
                )
            }
        runCatching { current.setRepeatingRequest(request.build(), null, handler) }
            .onFailure { Log.w(TAG, "Repeating request failed: ${it.message}") }
    }

    private fun closeCamera() {
        session?.close()
        session = null
        device?.close()
        device = null
    }

    private fun lensesFor(facing: CameraFacing): Lenses? {
        val wanted =
            if (facing ==
                CameraFacing.CAMERA_FACING_FRONT
            ) {
                CameraMetadata.LENS_FACING_FRONT
            } else {
                CameraMetadata.LENS_FACING_BACK
            }
        val ids =
            manager.cameraIdList.filter {
                manager.getCameraCharacteristics(it).get(CameraCharacteristics.LENS_FACING) ==
                    wanted
            }
        val main = ids.firstOrNull() ?: return null
        val mainView = viewOf(main)
        val lenses = ids.map { Lens(id = it, reach = viewOf(it) / mainView, uhd = takesUhd(it)) }
        val wide = lenses.filter { it.reach >= WIDER_LENS }.maxByOrNull { it.reach }
        return Lenses(
            main = lenses.first(),
            wide =
                wide.takeIf {
                    facing !=
                        CameraFacing.CAMERA_FACING_FRONT
                },
        )
    }

    private fun takesUhd(id: String) = PictureSupport.takesUhd(manager.getCameraCharacteristics(id), fps)

    /** Half the horizontal field of view as a tangent: sensor width over twice the focal length. */
    private fun viewOf(id: String): Float {
        val characteristics = manager.getCameraCharacteristics(id)
        val width = characteristics.get(CameraCharacteristics.SENSOR_INFO_PHYSICAL_SIZE)?.width ?: return 1f
        val focal =
            characteristics.get(CameraCharacteristics.LENS_INFO_AVAILABLE_FOCAL_LENGTHS)?.minOrNull() ?: return 1f
        return width / (2 * focal)
    }

    private fun zoomRangeOf(id: String): Range<Float> =
        manager.getCameraCharacteristics(id).get(CameraCharacteristics.CONTROL_ZOOM_RATIO_RANGE) ?: Range(1f, 1f)

    /** One camera, how much wider than the facing's main lens it sees, and whether it has 4K. */
    private class Lens(
        val id: String,
        val reach: Float,
        val uhd: Boolean,
    )

    private class Lenses(
        val main: Lens,
        val wide: Lens?,
    )

    companion object {
        private const val TAG = "FenpoCamera"

        /** A lens counts as the ultra-wide when it sees at least this much wider than the main one. */
        private const val WIDER_LENS = 1.3f
        private const val CLOSE_TIMEOUT = 700L

        /** 0.5 when the camera goes that wide, 1, and 2 when it zooms that far. */
        fun presets(range: Range<Float>): List<Float> =
            buildList {
                if (range.lower <= WIDE + 0.05f) add(WIDE)
                add(1f)
                if (range.upper >= 2f) add(2f)
            }

        /** The end of the PC's zoom; what phones reach beyond it is too coarse for a webcam. */
        fun maxZoom(range: Range<Float>): Float = range.upper.coerceAtMost(MAX_ZOOM)

        private const val WIDE = 0.5f
        private const val MAX_ZOOM = 8f
    }
}
