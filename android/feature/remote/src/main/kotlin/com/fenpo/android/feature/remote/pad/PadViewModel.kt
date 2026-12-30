package com.fenpo.android.feature.remote.pad

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.PadRumble
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject

/** The phone as a game controller: adds up the screen and a real controller and keeps [PadLink] open. */
@HiltViewModel
class PadViewModel
    @Inject
    constructor(
        messenger: PcMessenger,
        private val settings: SettingsRepository,
    ) : ViewModel() {
        private val link =
            PadLink(
                scope = viewModelScope,
                outlives = CoroutineScope(Dispatchers.Default),
                reach = messenger.reach(Capability.CAPABILITY_PAD),
                incoming = messenger.incoming.map { it.body },
                deliver = { messenger.send(it, Capability.CAPABILITY_PAD) },
            )
        val state: StateFlow<PadUiState> = link.state

        /** What the game last said about shaking. */
        val rumble: Flow<PadRumble> = link.rumble.map { it.first }

        /** Whether a press is felt in the fingers. */
        val feedback: StateFlow<Boolean> =
            settings.settings
                .map { it.padFeedback }
                .stateIn(viewModelScope, SharingStarted.WhileSubscribed(STAYS), true)

        private val _hasRealPad = MutableStateFlow(false)

        /** A controller is connected to the phone; the one on the screen steps back. */
        val hasRealPad: StateFlow<Boolean> = _hasRealPad.asStateFlow()

        internal val realPad = RealPad()
        private var touched = PadReading.REST

        fun open() = link.open()

        fun again() = link.again()

        fun close() {
            touched = PadReading.REST
            realPad.clear()
            link.close()
        }

        internal fun touch(reading: PadReading) {
            touched = reading
            realPadMoved()
        }

        /** Something changed on the real controller. */
        fun realPadMoved() = link.hold(touched + realPad.reading)

        fun realPadThere(there: Boolean) {
            _hasRealPad.value = there
            if (!there) {
                realPad.clear()
                realPadMoved()
            }
        }

        fun setFeedback(on: Boolean) {
            viewModelScope.launch { settings.setPadFeedback(on) }
        }

        private companion object {
            const val STAYS = 5_000L
        }
    }
