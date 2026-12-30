package com.fenpo.android.feature.remote.pad

import android.util.Log
import com.fenpo.android.core.connection.PcReach
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PadClose
import com.fenpo.protocol.v1.PadMode
import com.fenpo.protocol.v1.PadOpen
import com.fenpo.protocol.v1.PadResult
import com.fenpo.protocol.v1.PadRumble
import com.fenpo.protocol.v1.PadStatus
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull

/** Where the controller stands. */
enum class PadPhase {
    OPENING,
    OPEN,

    /** The connection is gone; the controller opens again with it. */
    LOST,

    /** Turned off on the PC, or its Fenpo has no controller. */
    NOT_ALLOWED,

    /** Closed on the PC. */
    ENDED,
    FAILED,
}

/**
 * What the PC says about the controller.
 *
 * @property keys The PC presses keys and moves its mouse: games see no controller.
 * @property controllerMissing It could be one, if the PC's user installed what it takes.
 * @property player Which player the games see, 1 to 4; 0 when not known.
 */
data class PadUiState(
    val phase: PadPhase = PadPhase.OPENING,
    val keys: Boolean = false,
    val controllerMissing: Boolean = false,
    val player: Int = 0,
)

/**
 * The controller's talk with the PC (pad.proto): opens it, again after a lost connection, and sends what
 * is held: at most [PER_SECOND] times a second, where the newest state wins, and at least once a second
 * while anything is held, because the PC lets go of everything after three seconds of silence.
 *
 * @param outlives Runs the goodbye, which must go out even when [scope] ends with the screen.
 * @param deliver Sends one message on the best open path; `false` when it did not go.
 */
internal class PadLink(
    private val scope: CoroutineScope,
    private val outlives: CoroutineScope,
    private val reach: Flow<PcReach>,
    private val incoming: Flow<Envelope.Body?>,
    private val deliver: suspend (Envelope.Body) -> Boolean,
) {
    private val _state = MutableStateFlow(PadUiState())
    val state: StateFlow<PadUiState> = _state.asStateFlow()

    private val _rumble = MutableStateFlow(PadRumble() to 0)

    /** What the game wants the controller to do now; the number makes each word of the PC a new one. */
    val rumble: StateFlow<Pair<PadRumble, Int>> = _rumble.asStateFlow()

    private val reading = MutableStateFlow(PadReading.REST)
    private val tries = MutableStateFlow(0)
    private var job: Job? = null
    private var goodbye: Job? = null

    /** What the hands hold now. */
    fun hold(now: PadReading) {
        reading.value = now
    }

    fun open() {
        if (job?.isActive == true) return
        _state.value = PadUiState()
        job =
            scope.launch {
                // It must not overtake the goodbye of the last time.
                goodbye?.join()
                launch(start = CoroutineStart.UNDISPATCHED) { incoming.collect(::onMessage) }
                combine(reach, tries) { reach, _ -> reach }.collectLatest { reach ->
                    stopRumble()
                    when (reach) {
                        PcReach.Away -> _state.value = PadUiState(PadPhase.LOST)
                        PcReach.NotOffered -> _state.value = PadUiState(PadPhase.NOT_ALLOWED)
                        is PcReach.Open -> run()
                    }
                }
            }
    }

    /** The user wants it once more after an end. */
    fun again() = tries.update { it + 1 }

    /** Leaving the screen or the app: the PC lets go of everything at once. */
    fun close() {
        val running = job ?: return
        job = null
        running.cancel()
        reading.value = PadReading.REST
        stopRumble()
        goodbye =
            outlives.launch {
                running.join()
                deliver(Envelope.Body.PadClose(PadClose()))
            }
    }

    private suspend fun run() {
        _state.value = PadUiState(PadPhase.OPENING)
        val open = Envelope.Body.PadOpen(PadOpen(wanted = PadMode.PAD_MODE_UNSPECIFIED))
        val answered =
            deliver(open) &&
                withTimeoutOrNull(ANSWER_MILLIS) { _state.first { it.phase != PadPhase.OPENING } } != null
        if (!answered) _state.value = PadUiState(PadPhase.FAILED)
        _state.map { it.phase == PadPhase.OPEN }.distinctUntilChanged().collectLatest { if (it) send() }
    }

    private suspend fun send() {
        var last = PadReading.REST
        while (true) {
            val next =
                if (last.resting) {
                    reading.first { it != last }
                } else {
                    withTimeoutOrNull(REPEAT_MILLIS) { reading.first { it != last } } ?: last
                }
            if (deliver(Envelope.Body.PadState(next.toState()))) last = next else delay(REPEAT_MILLIS / 10)
            delay(GAP_MILLIS)
        }
    }

    private fun onMessage(body: Envelope.Body?) {
        when (body) {
            is Envelope.Body.PadStatus -> {
                onStatus(body.value)
            }

            is Envelope.Body.PadRumble -> {
                if (_state.value.phase == PadPhase.OPEN) _rumble.update { body.value to it.second + 1 }
            }

            else -> {
                Unit
            }
        }
    }

    private fun onStatus(status: PadStatus) {
        val phase =
            when (status.result) {
                PadResult.PAD_RESULT_OPEN -> PadPhase.OPEN
                PadResult.PAD_RESULT_NOT_ALLOWED -> PadPhase.NOT_ALLOWED
                PadResult.PAD_RESULT_CLOSED -> PadPhase.ENDED
                else -> PadPhase.FAILED
            }
        // The answer to the goodbye of the last time comes after a new beginning.
        if (phase == PadPhase.ENDED && _state.value.phase == PadPhase.OPENING) return
        Log.i(TAG, "Controller: ${status.result}, ${status.mode}")
        if (phase != PadPhase.OPEN) stopRumble()
        val controller = status.mode == PadMode.PAD_MODE_CONTROLLER
        _state.value =
            if (phase == PadPhase.OPEN) {
                PadUiState(
                    phase = phase,
                    keys = !controller,
                    controllerMissing = !controller && status.controller_missing,
                    player = if (controller && status.number in 1..MAX_PLAYER) status.number else 0,
                )
            } else {
                PadUiState(phase)
            }
    }

    private fun stopRumble() = _rumble.update { PadRumble() to it.second + 1 }

    companion object {
        private const val TAG = "FenpoPad"
        private const val PER_SECOND = 120
        private const val MAX_PLAYER = 4

        /** Rounded up: never more often than [PER_SECOND]. */
        internal const val GAP_MILLIS = 1_000L / PER_SECOND + 1

        /** A little under the second, so that a slow network does not make it more. */
        internal const val REPEAT_MILLIS = 900L
        internal const val ANSWER_MILLIS = 6_000L
    }
}
