package com.fenpo.android.core.media

import android.app.ForegroundServiceStartNotAllowedException
import android.content.Context
import android.util.Log
import com.fenpo.android.core.connection.PC_KNOWS_THE_NEW
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PcSoundRequest
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import javax.inject.Inject
import javax.inject.Singleton

/** Where the PC's sound on this phone stands. */
enum class PcSoundState {
    OFF,

    /** Asked for; the PC has not begun yet. */
    STARTING,
    PLAYING,

    /** The last start came to nothing. */
    FAILED,
}

/** The PC's sound on this phone (sound.proto): either side starts it, [PcSoundService] plays it. */
@Singleton
class PcSound
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
    ) : PcFeature {
        private val _state = MutableStateFlow(PcSoundState.OFF)
        val state: StateFlow<PcSoundState> = _state.asStateFlow()

        /** Whether the PC can be asked for its sound now; it needs the Wi-Fi path. */
        val available: Flow<Boolean> =
            combine(messenger.capabilities, messenger.wifi) { offered, wifi -> wifi && PC_KNOWS_THE_NEW in offered }

        override suspend fun run() {
            messenger.incoming.collect { envelope ->
                val sound = (envelope.body as? Envelope.Body.PcSound)?.value ?: return@collect
                when {
                    sound.on -> begin(sound.stream_id)
                    _state.value == PcSoundState.PLAYING -> PcSoundService.end(context)
                }
            }
        }

        override suspend fun leavePc() {
            if (_state.value == PcSoundState.STARTING || _state.value == PcSoundState.PLAYING) stop()
        }

        /** The user wants to hear the PC here. */
        fun start() {
            if (_state.value == PcSoundState.STARTING || _state.value == PcSoundState.PLAYING) return
            PcSoundService.play(context, null)
        }

        fun stop() = PcSoundService.stop(context)

        /** The PC turned it on. In the background Android may want a tap first. */
        private fun begin(streamId: String) {
            if (!isStreamId(streamId)) return
            try {
                PcSoundService.play(context, streamId)
            } catch (e: ForegroundServiceStartNotAllowedException) {
                Log.i(TAG, "Sound needs a tap first: ${e.message}")
                PcSoundNotifications.ask(context)
            }
        }

        /** Asks the PC for the id of a new stream; `null` when it does not want to. */
        internal suspend fun ask(): String? {
            val answer = messenger.request(Envelope.Body.PcSoundRequest(PcSoundRequest(on = true)), PC_KNOWS_THE_NEW)
            val sound = (answer?.body as? Envelope.Body.PcSound)?.value
            return sound?.takeIf { it.on }?.stream_id?.takeIf(::isStreamId)
        }

        internal suspend fun tellStopped() {
            messenger.send(Envelope.Body.PcSoundRequest(PcSoundRequest(on = false)), PC_KNOWS_THE_NEW)
        }

        internal fun set(state: PcSoundState) {
            _state.value = state
        }

        internal companion object {
            private const val TAG = "FenpoSound"
            private const val MAX_ID = 64

            fun isStreamId(id: String) = id.isNotBlank() && id.length <= MAX_ID
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class PcSoundModule {
    @Binds
    @IntoSet
    abstract fun feature(sound: PcSound): PcFeature
}
