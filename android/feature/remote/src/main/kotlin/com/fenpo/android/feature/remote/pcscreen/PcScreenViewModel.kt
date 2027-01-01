package com.fenpo.android.feature.remote.pcscreen

import android.os.SystemClock
import android.util.Log
import android.view.Surface
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.media.MediaStreamReceiver
import com.fenpo.android.core.media.VideoPlayer
import com.fenpo.android.feature.remote.PcInputSender
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.PcButton
import com.fenpo.protocol.v1.PcClick
import com.fenpo.protocol.v1.PcClickKind
import com.fenpo.protocol.v1.PcInput
import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcMonitor
import com.fenpo.protocol.v1.PcScreenStart
import com.fenpo.protocol.v1.PcScreenState
import com.fenpo.protocol.v1.PcScreenStatus
import com.fenpo.protocol.v1.PcScreenStop
import com.fenpo.protocol.v1.PcScroll
import com.fenpo.protocol.v1.RequestKeyFrame
import com.fenpo.protocol.v1.StreamKind
import com.fenpo.protocol.v1.StreamTrack
import com.fenpo.protocol.v1.VideoCodec
import com.fenpo.protocol.v1.VideoFormat
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import javax.inject.Inject
import kotlin.math.roundToInt
import kotlin.time.Duration.Companion.seconds

/** Where the PC's screen on the phone stands. */
enum class PcScreenPhase {
    CONNECTING,

    /** The PC asks its user whether this phone may. */
    ASKING,
    SHOWING,

    /** The PC is locked; its lock screen cannot be shown. */
    LOCKED,

    /** The PC's user said no, or turned it off. */
    NOT_ALLOWED,

    /** Switched off there, or an older Fenpo that cannot be asked. */
    NOT_OFFERED,

    /** Ended on the PC. */
    ENDED,
    FAILED,

    /** No Wi-Fi path to the PC. */
    NO_WIFI,

    /** The PC cannot add a screen for this phone; its own ones can still be shown. */
    NO_EXTRA,
}

/** One of the PC's monitors as the phone lists it; [name] may be empty. */
data class MonitorChoice(
    val number: Int,
    val name: String,
)

/**
 * What the viewer shows.
 *
 * @property width Size of the picture as the PC sends it; 0 until known.
 * @property monitor Number of the shown monitor.
 * @property canControl The PC takes this phone's touches and typing.
 * @property extra The phone is a screen of its own beside the PC's (or is to become one).
 * @property extraOffered The PC can add such a screen.
 * @property phone The other side is a phone: it is used by touch, and its picture turns with it.
 */
data class PcScreenUiState(
    val phase: PcScreenPhase = PcScreenPhase.CONNECTING,
    val width: Int = 0,
    val height: Int = 0,
    val monitors: List<MonitorChoice> = emptyList(),
    val monitor: Int = 0,
    val canControl: Boolean = true,
    val extra: Boolean = false,
    val extraOffered: Boolean = false,
    val phone: Boolean = false,
) {
    /** A keyboard attached here types there. */
    val takesKeys get() = phase == PcScreenPhase.SHOWING && canControl
}

/** The PC's screen (pc_screen.proto): asks for it, plays the stream and sends touches back. */
@HiltViewModel
class PcScreenViewModel
    @Inject
    constructor(
        private val messenger: PcMessenger,
    ) : ViewModel() {
        private val _state = MutableStateFlow(PcScreenUiState())
        val state: StateFlow<PcScreenUiState> = _state.asStateFlow()

        private val input =
            PcInputSender(viewModelScope) { messenger.send(Envelope.Body.PcInput(it), Capability.CAPABILITY_PC_INPUT) }
        private var job: Job? = null
        private var receiver: MediaStreamReceiver? = null

        /** Read where the packets come in. */
        @Volatile private var player: VideoPlayer? = null
        private var stream = ""
        private var surface: Surface? = null
        private var fps = USUAL_FPS

        /** The phone's own drawing area as it is held, and the one the added screen was asked for with. */
        private var area: ScreenArea? = null
        private var asked: ScreenArea? = null
        private var areaSince = 0L
        private var turning: Job? = null

        /** Takes what the PC's user said; completes with `null` when the connection went. */
        private var permission: CompletableDeferred<PcScreenStatus?>? = null

        init {
            viewModelScope.launch {
                messenger.incoming.collect { envelope ->
                    val status = (envelope.body as? Envelope.Body.PcScreenStatus)?.value ?: return@collect
                    if (status.state == PcScreenState.PC_SCREEN_STATE_ASKING) return@collect
                    if (permission?.complete(status) == true) return@collect
                    if (status.state == PcScreenState.PC_SCREEN_STATE_STREAMING) {
                        turned(status)
                    } else {
                        val opening = _state.value.phase == PcScreenPhase.CONNECTING
                        ended(phaseOf(status.state, _state.value.extra && opening))
                    }
                }
            }
            viewModelScope.launch {
                messenger.capabilities.collect { offered ->
                    _state.update {
                        it.copy(
                            canControl = Capability.CAPABILITY_PC_INPUT in offered,
                            extraOffered = Capability.CAPABILITY_EXTRA_SCREEN in offered,
                        )
                    }
                }
            }
        }

        /** How often the phone's display draws. */
        fun onDisplay(refreshRate: Float) {
            fps = fpsFor(refreshRate)
        }

        /** What the first [show] is for. */
        fun choose(
            extra: Boolean,
            phone: Boolean = false,
        ) = _state.update { it.copy(extra = extra, phone = phone) }

        /**
         * Shows [monitor], or the one before when 0; also after an end, and to change the monitor.
         *
         * @param extra Adds a screen for this phone and shows that one.
         */
        fun show(
            monitor: Int = 0,
            extra: Boolean = _state.value.extra,
        ) {
            turning?.cancel()
            // The page turns with the phone as a second screen and not otherwise, so its size may change now.
            if (extra != _state.value.extra) areaSince = SystemClock.elapsedRealtime()
            val number = if (monitor > 0) monitor else _state.value.monitor
            val before = job
            receiver?.close()
            job =
                viewModelScope.launch {
                    before?.cancelAndJoin()
                    _state.update { it.copy(phase = PcScreenPhase.CONNECTING, extra = extra) }
                    val phase =
                        if (extra) {
                            streamExtra()
                        } else {
                            stream(
                                startOf(MAX_SIDE, MAX_SIDE, monitor = number, fps = fps),
                            )
                        }
                    // What the PC said about the end counts, not that the connection went with it.
                    _state.update { if (it.phase in RUNNING) it.copy(phase = phase) else it }
                }
        }

        /** The phone was laid out, or turned: an added screen has the shape of the phone. */
        fun onArea(
            width: Int,
            height: Int,
        ) {
            area = ScreenArea.of(width, height) ?: return
            areaSince = SystemClock.elapsedRealtime()
            turning?.cancel()
            turning =
                viewModelScope.launch {
                    // Turning goes through sizes in between; each new one is a new screen for Windows.
                    delay(TURN_RESTS)
                    val now = _state.first { it.phase != PcScreenPhase.CONNECTING }
                    if (now.extra && now.phase == PcScreenPhase.SHOWING && area != asked) show()
                }
        }

        private suspend fun streamExtra(): PcScreenPhase {
            if (!messenger.wifiOpen) return PcScreenPhase.NO_WIFI
            if (Capability.CAPABILITY_EXTRA_SCREEN !in messenger.capabilities.value) return PcScreenPhase.NO_EXTRA
            // The first start comes before the first layout, and the page may still turn.
            val size =
                withTimeoutOrNull(LAYOUT_TAKES) {
                    while (area == null || SystemClock.elapsedRealtime() - areaSince < TURN_RESTS) delay(LAYOUT_LOOK)
                    area
                } ?: return PcScreenPhase.FAILED
            asked = size
            return stream(startOf(size.width, size.height, extra = true, fps = fps))
        }

        private suspend fun stream(start: PcScreenStart): PcScreenPhase {
            if (!messenger.wifiOpen) return PcScreenPhase.NO_WIFI
            val offer = offer() ?: return PcScreenPhase.NOT_OFFERED
            // Its user may be quicker than the PC's first answer.
            val said =
                if (offer == Capability.CAPABILITY_PC_SCREEN_ASK) CompletableDeferred<PcScreenStatus?>() else null
            permission = said
            try {
                return stream(start, messenger.request(Envelope.Body.PcScreenStart(start), offer), said)
            } finally {
                if (permission === said) permission = null
            }
        }

        /** What a start may be sent for: the PC allows it, or can ask its user; `null` for neither. */
        private fun offer(): Capability? =
            listOf(Capability.CAPABILITY_PC_SCREEN, Capability.CAPABILITY_PC_SCREEN_ASK)
                .firstOrNull { it in messenger.capabilities.value }

        private suspend fun answerOfTheUser(said: CompletableDeferred<PcScreenStatus?>): PcScreenStatus? =
            coroutineScope {
                _state.update { it.copy(phase = PcScreenPhase.ASKING) }
                val gone =
                    launch {
                        messenger.wifi.first { !it }
                        said.complete(null)
                    }
                withTimeoutOrNull(USER_TAKES) { said.await() }.also { gone.cancel() }
            }

        private suspend fun stream(
            start: PcScreenStart,
            answer: Envelope?,
            said: CompletableDeferred<PcScreenStatus?>?,
        ): PcScreenPhase {
            if (answer == null) {
                // The PC takes the feature back as soon as its user turns it off.
                val offered = Capability.CAPABILITY_PC_SCREEN in messenger.capabilities.value
                return when {
                    !messenger.connected -> PcScreenPhase.FAILED
                    !offered -> PcScreenPhase.NOT_ALLOWED
                    else -> phaseOf(PcScreenState.PC_SCREEN_STATE_FAILED, start.extra)
                }
            }
            val failed = phaseOf(PcScreenState.PC_SCREEN_STATE_FAILED, start.extra)
            var status = (answer.body as? Envelope.Body.PcScreenStatus)?.value ?: return failed
            if (status.state == PcScreenState.PC_SCREEN_STATE_ASKING && said != null) {
                status = answerOfTheUser(said)
                    ?: return if (messenger.wifiOpen) PcScreenPhase.NOT_ALLOWED else PcScreenPhase.NO_WIFI
            }
            permission = null
            if (status.state != PcScreenState.PC_SCREEN_STATE_STREAMING) return phaseOf(status.state, start.extra)
            val video = status.video
            if (video == null || !video.usable() || status.stream_id.isBlank()) return failed
            _state.update {
                it.copy(
                    width = video.width,
                    height = video.height,
                    // The PC's own monitors stay as they were, for the way back to them.
                    monitors = if (start.extra) it.monitors else monitorsOf(status),
                    monitor = if (start.extra) it.monitor else status.monitor.coerceAtLeast(0),
                )
            }
            return play(status.stream_id, video)
        }

        private suspend fun play(
            streamId: String,
            video: VideoFormat,
        ): PcScreenPhase {
            val screen = playerFor(streamId, video)
            val connection =
                MediaStreamReceiver(
                    messenger,
                    MediaStreamOpen(stream_id = streamId, kind = StreamKind.STREAM_KIND_PC_SCREEN, video = video),
                )
            player = screen
            stream = streamId
            receiver = connection
            screen.show(surface)
            _state.update { it.copy(phase = PcScreenPhase.SHOWING) }
            try {
                val ok =
                    connection.run { packet ->
                        if (packet.track != StreamTrack.STREAM_TRACK_AUDIO) player?.offer(packet)
                    }
                Log.i(TAG, "The PC's screen ended${if (ok) "" else ", connection lost"}")
                return if (ok) PcScreenPhase.ENDED else PcScreenPhase.FAILED
            } finally {
                // Another one than [screen] when a phone was turned meanwhile.
                if (receiver === connection) {
                    player?.release()
                    player = null
                    receiver = null
                }
                screen.release()
            }
        }

        private fun playerFor(
            streamId: String,
            video: VideoFormat,
        ) = VideoPlayer(video.width, video.height) { wishKeyFrame(streamId) }

        private fun wishKeyFrame(streamId: String) {
            viewModelScope.launch {
                val wish = Envelope.Body.RequestKeyFrame(RequestKeyFrame(stream_id = streamId))
                messenger.send(wish, Capability.CAPABILITY_PC_SCREEN)
            }
        }

        /** A phone was turned: the same stream goes on with pictures of another size. */
        private fun turned(status: PcScreenStatus) {
            val video = status.video ?: return
            val now = _state.value
            val same = video.width == now.width && video.height == now.height
            if (now.phase != PcScreenPhase.SHOWING || status.stream_id != stream || same || !video.usable()) return
            val before = player ?: return
            player = playerFor(status.stream_id, video).also { it.show(null) }
            before.release()
            _state.update { it.copy(width = video.width, height = video.height) }
            player?.show(surface)
            wishKeyFrame(status.stream_id)
        }

        private fun ended(phase: PcScreenPhase) {
            if (job?.isActive != true) return
            _state.update { it.copy(phase = phase) }
            receiver?.close()
        }

        /** The viewer is no longer looked at: the PC stops at once. */
        fun hide() {
            turning?.cancel()
            job?.cancel()
            job = null
            receiver?.close()
            // Outlives this view model, which may end right after.
            CoroutineScope(Dispatchers.Default).launch {
                offer()?.let { messenger.send(Envelope.Body.PcScreenStop(PcScreenStop()), it) }
            }
        }

        fun drawOn(surface: Surface?) {
            this.surface = surface
            player?.show(surface)
        }

        fun point(place: Pair<Float, Float>) = input.point(place.first, place.second)

        fun click(
            button: PcButton = PcButton.PC_BUTTON_LEFT,
            kind: PcClickKind = PcClickKind.PC_CLICK_KIND_CLICK,
        ) = send(PcInput.Action.Click(PcClick(button = button, kind = kind)))

        /** A button of a real mouse; only the left one can be held on a phone. */
        fun button(
            button: PcButton,
            down: Boolean,
        ) = when {
            _state.value.phone && button != PcButton.PC_BUTTON_LEFT -> if (down) click(button) else Unit
            down -> click(button, PcClickKind.PC_CLICK_KIND_PRESS)
            else -> click(button, PcClickKind.PC_CLICK_KIND_RELEASE)
        }

        /** Notches of a real wheel. */
        fun wheel(
            dx: Float,
            dy: Float,
        ) = send(PcInput.Action.Scroll(PcScroll(dx = dx, dy = dy)))

        /** Two-finger movement in phone pixels, as wheel notches; the content follows the fingers. */
        fun scroll(
            dx: Float,
            dy: Float,
        ) = send(PcInput.Action.Scroll(PcScroll(dx = -dx / NOTCH_PX, dy = -dy / NOTCH_PX)))

        fun key(key: PcKey) = send(PcInput.Action.Key(key))

        fun text(text: String) {
            if (text.isNotEmpty()) send(PcInput.Action.Text(text))
        }

        private fun send(action: PcInput.Action) = input.send(PcInput(action = action))

        internal companion object {
            private const val TAG = "FenpoPcScreen"
            private const val MAX_SIDE = 1920
            private const val MIN_SIDE = 16
            private const val USUAL_FPS = 60
            private const val MAX_FPS = 120
            private const val TURN_RESTS = 500L
            private val LAYOUT_TAKES = 3.seconds
            private const val LAYOUT_LOOK = 20L

            /** The PC gives its user 60 seconds. */
            private val USER_TAKES = 75.seconds
            private const val MAX_MONITORS = 16
            private const val MAX_NAME = 40
            private const val NOTCH_PX = 40f
            private val RUNNING = setOf(PcScreenPhase.CONNECTING, PcScreenPhase.ASKING, PcScreenPhase.SHOWING)

            fun startOf(
                width: Int,
                height: Int,
                monitor: Int = 0,
                extra: Boolean = false,
                fps: Int = USUAL_FPS,
            ) = PcScreenStart(
                max =
                    VideoFormat(
                        codec = VideoCodec.VIDEO_CODEC_H264,
                        width = width,
                        height = height,
                        // The PC lowers it when it cannot keep up, and chooses the bitrate itself.
                        fps = fps,
                    ),
                monitor = monitor,
                extra = extra,
            )

            /** Pictures a second for a display: more than it shows would only cost battery. */
            fun fpsFor(refreshRate: Float): Int = refreshRate.roundToInt().coerceIn(USUAL_FPS, MAX_FPS)

            /** @param extra An added screen was asked for and has not come yet. */
            fun phaseOf(
                state: PcScreenState,
                extra: Boolean = false,
            ): PcScreenPhase =
                when (state) {
                    PcScreenState.PC_SCREEN_STATE_LOCKED -> PcScreenPhase.LOCKED
                    PcScreenState.PC_SCREEN_STATE_NOT_ALLOWED -> PcScreenPhase.NOT_ALLOWED
                    PcScreenState.PC_SCREEN_STATE_STOPPED -> PcScreenPhase.ENDED
                    else -> if (extra) PcScreenPhase.NO_EXTRA else PcScreenPhase.FAILED
                }

            /** A size this phone can be asked to decode, whatever the PC says. */
            fun VideoFormat.usable(): Boolean = width in MIN_SIDE..MAX_SIDE && height in MIN_SIDE..MAX_SIDE

            fun monitorsOf(status: PcScreenStatus): List<MonitorChoice> =
                status.monitors
                    .take(MAX_MONITORS)
                    .filter { it.number > 0 }
                    .distinctBy(PcMonitor::number)
                    .map {
                        MonitorChoice(
                            it.number,
                            it.name
                                .filterNot(Char::isISOControl)
                                .trim()
                                .take(MAX_NAME),
                        )
                    }
        }
    }
