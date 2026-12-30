package com.fenpo.android.core.media

import android.Manifest
import android.app.ForegroundServiceStartNotAllowedException
import android.content.Context
import android.content.pm.PackageManager
import android.media.AudioManager
import android.util.Log
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.PC_KNOWS_THE_NEW
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.isFenpoInFront
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PhoneMicPlace
import com.fenpo.protocol.v1.PhoneMicStatus
import com.fenpo.protocol.v1.ScreenState
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.seconds

/** Where the phone's microphone on the PC stands. */
enum class PhoneMicPhase {
    OFF,

    /** The user is asked, or it is on its way. */
    STARTING,
    ON,

    /** Android does not let Fenpo hear; the user can change that. */
    NOT_ALLOWED,

    /** The last start came to nothing. */
    FAILED,
}

/**
 * Where the PC plays the microphone.
 *
 * @property microphone Its name in the PC's apps, or `null` while the PC has no virtual cable and nothing
 *   there can hear it. Empty when the PC does not say the name.
 */
data class MicPlace(
    val microphone: String?,
)

/**
 * @property muted The user muted it here; the connection stays.
 * @property inCall A call pauses it.
 * @property place Where the PC plays it, once it said so.
 */
data class PhoneMicState(
    val phase: PhoneMicPhase = PhoneMicPhase.OFF,
    val muted: Boolean = false,
    val inCall: Boolean = false,
    val place: MicPlace? = null,
)

/**
 * The phone as the PC's microphone (sound.proto): either side starts it, [PhoneMicService] listens. In
 * the background Android wants a tap first, so a request of the PC becomes a notification then.
 */
@Singleton
class PhoneMic
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
    ) : PcFeature {
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
        private val _state = MutableStateFlow(PhoneMicState())
        val state: StateFlow<PhoneMicState> = _state.asStateFlow()

        private val _level = MutableStateFlow(0f)

        /** How loud it is, 0 to 1, for the meter. */
        val level: StateFlow<Float> = _level.asStateFlow()

        /** Whether it can be started now: it needs a microphone, the Wi-Fi path and a PC that takes it. */
        val available: Flow<Boolean> =
            combine(messenger.capabilities, messenger.wifi) { offered, wifi ->
                wifi && PC_KNOWS_THE_NEW in offered && hasMicrophone
            }

        private val hasMicrophone: Boolean
            get() = context.packageManager.hasSystemFeature(PackageManager.FEATURE_MICROPHONE)

        /** What a running [PhoneMicService] does for this class. */
        internal interface Running {
            val streamId: String

            fun mute(muted: Boolean)

            fun stop()
        }

        @Volatile private var running: Running? = null

        /** Ends the question to the user when nobody answers. */
        private var asking: Job? = null

        /** Replaced in tests, as are [show] and [listen]. */
        internal var inFront: () -> Boolean = { isFenpoInFront() }
        internal var listen: () -> Unit = { PhoneMicService.start(context) }
        internal var show: () -> Unit = { context.startActivity(PhoneMicActivity.intent(context)) }

        override suspend fun run() {
            messenger.incoming.collect { onMessage(it.body) }
        }

        internal suspend fun onMessage(body: Envelope.Body?) {
            when (body) {
                is Envelope.Body.PhoneMicRequest -> {
                    if (body.value.on) onStart() else onStop()
                }

                is Envelope.Body.PhoneMicPlace -> {
                    if (running !=
                        null
                    ) {
                        _state.update { it.copy(place = placeOf(body.value)) }
                    }
                }

                else -> {
                    Unit
                }
            }
        }

        override suspend fun leavePc() {
            if (asking != null) answered(PhoneMicPhase.OFF)
            running?.stop()
        }

        private suspend fun onStart() {
            val now = running
            if (now != null) {
                report(ScreenState.SCREEN_STATE_STREAMING, now.streamId)
                return
            }
            if (!hasMicrophone) {
                report(ScreenState.SCREEN_STATE_FAILED, reason = "No microphone")
                return
            }
            Log.i(TAG, "The PC asked for the microphone")
            report(ScreenState.SCREEN_STATE_WAITING_FOR_CONSENT)
            if (inFront()) start() else ask()
        }

        private suspend fun onStop() {
            val now = running
            if (now != null) {
                now.stop()
            } else {
                answered(PhoneMicPhase.OFF)
                report(ScreenState.SCREEN_STATE_STOPPED)
            }
        }

        /** From one of Fenpo's screens: Android's question comes first where it is still open. */
        fun start() {
            if (running != null) return
            _state.value = PhoneMicState(PhoneMicPhase.STARTING)
            if (!mayListen) {
                show()
                return
            }
            try {
                listen()
            } catch (e: ForegroundServiceStartNotAllowedException) {
                Log.i(TAG, "No longer on the screen: ${e.message}")
                refused(PhoneMicPhase.FAILED, "In the background")
            }
        }

        fun stop() {
            running?.stop() ?: refused(PhoneMicPhase.OFF)
        }

        fun mute(muted: Boolean) {
            running?.mute(muted)
        }

        internal val mayListen: Boolean
            get() =
                ContextCompat.checkSelfPermission(context, Manifest.permission.RECORD_AUDIO) ==
                    PackageManager.PERMISSION_GRANTED

        private suspend fun ask() {
            if (!PhoneMicNotifications.ask(context)) {
                // Nobody can answer what nobody sees; Fenpo's own screen is the way then.
                answered(PhoneMicPhase.OFF)
                report(ScreenState.SCREEN_STATE_FAILED, reason = "No notification")
                return
            }
            _state.value = PhoneMicState(PhoneMicPhase.STARTING)
            asking?.cancel()
            asking =
                scope.launch {
                    delay(ASK)
                    asking = null
                    refused(PhoneMicPhase.OFF, "No answer")
                }
        }

        /** The user, or the time that went by, said no. */
        internal fun refused(
            phase: PhoneMicPhase,
            reason: String = "",
        ) {
            if (running != null) return
            answered(phase)
            scope.launch { report(ScreenState.SCREEN_STATE_STOPPED, reason = reason) }
        }

        private fun answered(phase: PhoneMicPhase) {
            asking?.cancel()
            asking = null
            PhoneMicNotifications.forgetAsking(context)
            _state.value = PhoneMicState(phase)
        }

        internal fun attach(service: Running) {
            running = service
            answered(PhoneMicPhase.STARTING)
        }

        internal suspend fun listens() {
            _state.update { it.copy(phase = PhoneMicPhase.ON) }
            report(ScreenState.SCREEN_STATE_STREAMING, running?.streamId.orEmpty())
        }

        /** Muted by the user or paused by a call; the PC only needs to know that nothing comes. */
        internal suspend fun quiet(
            muted: Boolean,
            inCall: Boolean,
        ) {
            val before = _state.value
            if (before.muted == muted && before.inCall == inCall) return
            _state.update { it.copy(muted = muted, inCall = inCall) }
            if (before.phase == PhoneMicPhase.ON) {
                report(ScreenState.SCREEN_STATE_STREAMING, running?.streamId.orEmpty())
            }
        }

        internal suspend fun detach(
            service: Running,
            failed: Boolean,
            reason: String = "",
        ) {
            if (running !== service) return
            running = null
            _level.value = 0f
            _state.value = PhoneMicState(if (failed) PhoneMicPhase.FAILED else PhoneMicPhase.OFF)
            val state = if (failed) ScreenState.SCREEN_STATE_FAILED else ScreenState.SCREEN_STATE_STOPPED
            report(state, service.streamId, reason)
        }

        internal fun heard(level: Float) = _level.update { MicLevel.shown(it, level) }

        private suspend fun report(
            state: ScreenState,
            streamId: String = "",
            reason: String = "",
        ) {
            val now = _state.value
            val muted = state == ScreenState.SCREEN_STATE_STREAMING && (now.muted || now.inCall)
            val status = PhoneMicStatus(state = state, stream_id = streamId, muted = muted, reason = reason)
            messenger.send(Envelope.Body.PhoneMicStatus(status), PC_KNOWS_THE_NEW)
        }

        internal companion object {
            private const val TAG = "FenpoMic"
            private const val MAX_NAME = 60

            /** Somebody at the PC waits for the answer. */
            val ASK = 60.seconds

            /** The name comes from the PC and lands on the screen as it is. */
            fun placeOf(place: PhoneMicPlace): MicPlace {
                if (!place.as_microphone) return MicPlace(null)
                val name =
                    place.name
                        .filterNot(Char::isISOControl)
                        .trim()
                        .take(MAX_NAME)
                return MicPlace(name)
            }

            /** Whether somebody talks through the phone; ringing is not talking yet. */
            fun isCall(mode: Int): Boolean =
                when (mode) {
                    AudioManager.MODE_NORMAL, AudioManager.MODE_RINGTONE, AudioManager.MODE_CALL_SCREENING -> false
                    else -> mode > 0
                }
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class PhoneMicModule {
    @Binds
    @IntoSet
    abstract fun feature(mic: PhoneMic): PcFeature
}
