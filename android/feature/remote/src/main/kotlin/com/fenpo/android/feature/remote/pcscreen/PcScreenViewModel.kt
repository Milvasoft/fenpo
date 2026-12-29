package com.fenpo.android.feature.remote.pcscreen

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
import com.fenpo.protocol.v1.PcKeyCode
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
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject

/** Where the PC's screen on the phone stands. */
enum class PcScreenPhase {
    CONNECTING,
    SHOWING,

    /** The PC is locked; its lock screen cannot be shown. */
    LOCKED,

    /** Turned off on the PC. */
    NOT_ALLOWED,

    /** Ended on the PC. */
    ENDED,
    FAILED,

    /** No Wi-Fi path to the PC. */
    NO_WIFI,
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
 */
data class PcScreenUiState(
    val phase: PcScreenPhase = PcScreenPhase.CONNECTING,
    val width: Int = 0,
    val height: Int = 0,
    val monitors: List<MonitorChoice> = emptyList(),
    val monitor: Int = 0,
    val canControl: Boolean = true,
)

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
        private var player: VideoPlayer? = null
        private var surface: Surface? = null

        init {
            viewModelScope.launch {
                messenger.incoming.collect { envelope ->
                    val status = (envelope.body as? Envelope.Body.PcScreenStatus)?.value ?: return@collect
                    if (status.state != PcScreenState.PC_SCREEN_STATE_STREAMING) ended(phaseOf(status.state))
                }
            }
            viewModelScope.launch {
                messenger.capabilities.collect { offered ->
                    _state.update { it.copy(canControl = Capability.CAPABILITY_PC_INPUT in offered) }
                }
            }
        }

        /** Shows [monitor], or the one before when 0; also after an end, and to change the monitor. */
        fun show(monitor: Int = 0) {
            val number = if (monitor > 0) monitor else _state.value.monitor
            val before = job
            receiver?.close()
            job =
                viewModelScope.launch {
                    before?.cancelAndJoin()
                    _state.update { it.copy(phase = PcScreenPhase.CONNECTING) }
                    val phase = stream(number)
                    // What the PC said about the end counts, not that the connection went with it.
                    _state.update { if (it.phase in RUNNING) it.copy(phase = phase) else it }
                }
        }

        private suspend fun stream(monitor: Int): PcScreenPhase {
            if (!messenger.wifiOpen) return PcScreenPhase.NO_WIFI
            val start =
                PcScreenStart(
                    max =
                        VideoFormat(
                            codec = VideoCodec.VIDEO_CODEC_H264,
                            width = MAX_SIDE,
                            height = MAX_SIDE,
                            fps = MAX_FPS,
                            bitrate_kbps = MAX_KBPS,
                        ),
                    monitor = monitor,
                )
            val answer = messenger.request(Envelope.Body.PcScreenStart(start), Capability.CAPABILITY_PC_SCREEN)
            if (answer == null) {
                // The PC takes the feature back as soon as its user turns it off.
                val offered = Capability.CAPABILITY_PC_SCREEN in messenger.capabilities.value
                return if (offered || !messenger.connected) PcScreenPhase.FAILED else PcScreenPhase.NOT_ALLOWED
            }
            val status = (answer.body as? Envelope.Body.PcScreenStatus)?.value ?: return PcScreenPhase.FAILED
            if (status.state != PcScreenState.PC_SCREEN_STATE_STREAMING) return phaseOf(status.state)
            val video = status.video
            if (video == null || !video.usable() || status.stream_id.isBlank()) return PcScreenPhase.FAILED
            _state.update {
                it.copy(
                    width = video.width,
                    height = video.height,
                    monitors = monitorsOf(status),
                    monitor = status.monitor.coerceAtLeast(0),
                )
            }
            return play(status.stream_id, video)
        }

        private suspend fun play(
            streamId: String,
            video: VideoFormat,
        ): PcScreenPhase {
            val screen =
                VideoPlayer(video.width, video.height) {
                    viewModelScope.launch {
                        val wish = Envelope.Body.RequestKeyFrame(RequestKeyFrame(stream_id = streamId))
                        messenger.send(wish, Capability.CAPABILITY_PC_SCREEN)
                    }
                }
            val connection =
                MediaStreamReceiver(
                    messenger,
                    MediaStreamOpen(stream_id = streamId, kind = StreamKind.STREAM_KIND_PC_SCREEN, video = video),
                )
            player = screen
            receiver = connection
            screen.show(surface)
            _state.update { it.copy(phase = PcScreenPhase.SHOWING) }
            try {
                val ok =
                    connection.run { packet ->
                        if (packet.track != StreamTrack.STREAM_TRACK_AUDIO) screen.offer(packet)
                    }
                Log.i(TAG, "The PC's screen ended${if (ok) "" else ", connection lost"}")
                return if (ok) PcScreenPhase.ENDED else PcScreenPhase.FAILED
            } finally {
                screen.release()
                if (player === screen) player = null
                if (receiver === connection) receiver = null
            }
        }

        private fun ended(phase: PcScreenPhase) {
            if (job?.isActive != true) return
            _state.update { it.copy(phase = phase) }
            receiver?.close()
        }

        /** The viewer is no longer looked at: the PC stops at once. */
        fun hide() {
            job?.cancel()
            job = null
            receiver?.close()
            // Outlives this view model, which may end right after.
            CoroutineScope(Dispatchers.Default).launch {
                messenger.send(Envelope.Body.PcScreenStop(PcScreenStop()), Capability.CAPABILITY_PC_SCREEN)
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

        /** Two-finger movement in phone pixels, as wheel notches; the content follows the fingers. */
        fun scroll(
            dx: Float,
            dy: Float,
        ) = send(PcInput.Action.Scroll(PcScroll(dx = -dx / NOTCH_PX, dy = -dy / NOTCH_PX)))

        fun key(code: PcKeyCode) = send(PcInput.Action.Key(PcKey(code = code)))

        fun text(text: String) {
            if (text.isNotEmpty()) send(PcInput.Action.Text(text))
        }

        private fun send(action: PcInput.Action) = input.send(PcInput(action = action))

        internal companion object {
            private const val TAG = "FenpoPcScreen"
            private const val MAX_SIDE = 1920
            private const val MIN_SIDE = 16
            private const val MAX_FPS = 30
            private const val MAX_KBPS = 8000
            private const val MAX_MONITORS = 16
            private const val MAX_NAME = 40
            private const val NOTCH_PX = 40f
            private val RUNNING = setOf(PcScreenPhase.CONNECTING, PcScreenPhase.SHOWING)

            fun phaseOf(state: PcScreenState): PcScreenPhase =
                when (state) {
                    PcScreenState.PC_SCREEN_STATE_LOCKED -> PcScreenPhase.LOCKED
                    PcScreenState.PC_SCREEN_STATE_NOT_ALLOWED -> PcScreenPhase.NOT_ALLOWED
                    PcScreenState.PC_SCREEN_STATE_STOPPED -> PcScreenPhase.ENDED
                    else -> PcScreenPhase.FAILED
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
