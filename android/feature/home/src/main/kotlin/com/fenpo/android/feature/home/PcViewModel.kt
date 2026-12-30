package com.fenpo.android.feature.home

import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.media.MediaBridge
import com.fenpo.android.core.connection.notes.NotesSync
import com.fenpo.android.core.connection.openitem.PcPage
import com.fenpo.android.core.connection.openitem.PcPageAnswer
import com.fenpo.android.core.connection.openitem.PcPages
import com.fenpo.android.core.connection.pcload.PcLoadState
import com.fenpo.android.core.connection.pcload.PcLoads
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.media.PcSound
import com.fenpo.android.core.media.PcSoundState
import com.fenpo.android.core.media.PhoneMic
import com.fenpo.android.core.media.PhoneMicState
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.LockPc
import com.fenpo.protocol.v1.MediaAction
import com.fenpo.protocol.v1.MediaCommand
import com.fenpo.protocol.v1.MediaState
import com.fenpo.protocol.v1.RingDevice
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.onStart
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TimeMark
import kotlin.time.TimeSource

/** Whether this phone can look at the PC's screen and use it. */
enum class ScreenAccess {
    /** The PC allows it. */
    READY,

    /** Its user can be asked. */
    ASK,

    /** Switched off there, or an older Fenpo that cannot be asked. */
    OFF,

    /** No Wi-Fi path to the PC. */
    NO_WIFI,
}

/**
 * The PC tab: what the PC plays, if it says, and what the phone can ask of it.
 *
 * @property media The PC's player, or `null` when nothing plays there or the PC does not report it.
 * @property notes The PC keeps notes too, or there are some on the phone.
 * @property screen Whether the PC lets this phone look at its screen; the way there always shows.
 * @property extra The PC can add a screen of its own for this phone.
 * @property pad The PC takes this phone as a game controller.
 * @property mic This phone as the PC's microphone, or `null` while that cannot be.
 * @property rawMic Its sound goes as it is, for music.
 * @property sound The PC's sound on this phone, or `null` while the PC cannot be asked for it.
 */
data class PcTabState(
    val media: MediaState? = null,
    val sound: PcSoundState? = null,
    val screen: ScreenAccess = ScreenAccess.NO_WIFI,
    val extra: Boolean = false,
    val notes: Boolean = false,
    val pad: Boolean = false,
    val mic: PhoneMicState? = null,
    val rawMic: Boolean = false,
)

/** What a PC tab action came to; the screen turns it into a short message. */
enum class PcActionResult { DONE, NOT_CONNECTED, UNSUPPORTED }

@HiltViewModel
class PcViewModel
    @Inject
    constructor(
        private val messenger: PcMessenger,
        private val mediaBridge: MediaBridge,
        private val pcSound: PcSound,
        private val notesSync: NotesSync,
        private val phoneMic: PhoneMic,
        private val settings: SettingsRepository,
        private val pcPages: PcPages,
        pcLoads: PcLoads,
    ) : ViewModel() {
        val state: StateFlow<PcTabState> =
            combine(mediaBridge.pcMedia, sound(), screen(), notes(), pad(), ::tabState)
                .combine(microphone()) { tab, (mic, raw) -> tab.copy(mic = mic, rawMic = raw) }
                .combine(onWifi(Capability.CAPABILITY_EXTRA_SCREEN)) { tab, extra ->
                    tab.copy(
                        extra =
                            extra && tab.screen == ScreenAccess.READY,
                    )
                }.stateIn(
                    viewModelScope,
                    SharingStarted.WhileSubscribed(5_000),
                    tabState(mediaBridge.pcMedia.value, null, ScreenAccess.NO_WIFI, false, false),
                )

        /** How loud the microphone is; many times a second, so not in [state]. */
        val micLevel: StateFlow<Float> = phoneMic.level

        /** How busy the PC is; asked for only while somebody collects this. */
        val load: StateFlow<PcLoadState?> =
            pcLoads.watch().stateIn(viewModelScope, SharingStarted.WhileSubscribed(LOOKS_AWAY, 0), null)

        private val _page = MutableStateFlow<PcPage?>(null)

        /** The page open on the PC, when it told one the last time this tab came to the screen. */
        val page: StateFlow<PcPage?> = _page.asStateFlow()

        private val looking = MutableStateFlow(false)
        private var askedAt: TimeMark? = null

        init {
            viewModelScope.launch {
                combine(pcPages.offered, looking) { offered, looking -> offered to looking }
                    .collectLatest { (offered, looking) -> onPage(offered, looking) }
            }
        }

        /** The tab came to the screen, or left it. The PC is asked for its page once each time, not over and over. */
        fun look(on: Boolean) {
            looking.value = on
        }

        private suspend fun onPage(
            offered: Boolean,
            looking: Boolean,
        ) {
            if (!offered) {
                _page.value = null
                askedAt = null
                return
            }
            if (!looking || askedAt?.let { it.elapsedNow() < ASK_AGAIN } == true) return
            askedAt = TimeSource.Monotonic.markNow()
            _page.value = (pcPages.ask() as? PcPageAnswer.Found)?.page
        }

        private fun tabState(
            media: MediaState?,
            sound: PcSoundState?,
            screen: ScreenAccess,
            notes: Boolean,
            pad: Boolean,
        ) = PcTabState(
            media = media?.takeIf { it.active },
            sound = sound,
            screen = screen,
            notes = notes,
            pad = pad,
        )

        private fun notes() =
            combine(messenger.capabilities, notesSync.items) { offered, notes ->
                Capability.CAPABILITY_NOTES in offered || notes.isNotEmpty()
            }.onStart { emit(false) }

        private fun microphone() =
            combine(phoneMic.available, phoneMic.state, settings.settings) { there, now, settings ->
                now.takeIf { there } to settings.rawMicrophone
            }

        private fun pad() = onWifi(Capability.CAPABILITY_PAD)

        private fun screen() =
            combine(messenger.capabilities, messenger.wifi) { offered, wifi ->
                when {
                    !wifi -> ScreenAccess.NO_WIFI
                    Capability.CAPABILITY_PC_SCREEN in offered -> ScreenAccess.READY
                    Capability.CAPABILITY_PC_SCREEN_ASK in offered -> ScreenAccess.ASK
                    else -> ScreenAccess.OFF
                }
            }

        private fun onWifi(capability: Capability) =
            combine(messenger.capabilities, messenger.wifi) { offered, wifi -> wifi && capability in offered }

        private fun sound() = combine(pcSound.available, pcSound.state) { there, now -> now.takeIf { there } }

        fun setSound(on: Boolean) = if (on) pcSound.start() else pcSound.stop()

        val micActions =
            PhoneMicActions(
                onUse = { on -> if (on) phoneMic.start() else phoneMic.stop() },
                onMute = phoneMic::mute,
                onRaw = { raw -> viewModelScope.launch { settings.setRawMicrophone(raw) } },
            )

        /** Makes the PC play a sound until stopped there or after half a minute (device.proto). */
        suspend fun ring(): PcActionResult =
            result(messenger.send(Envelope.Body.Ring(RingDevice()), Capability.CAPABILITY_RING))

        suspend fun lock(): PcActionResult =
            result(messenger.send(Envelope.Body.LockPc(LockPc()), Capability.CAPABILITY_LOCK_PC))

        suspend fun media(action: MediaAction): PcActionResult =
            result(mediaBridge.controlPc(MediaCommand(action = action)))

        /** Volume up or down by a tenth of the PC's scale. */
        suspend fun volume(up: Boolean): PcActionResult {
            val current = state.value.media?.volume_percent ?: return PcActionResult.UNSUPPORTED
            val next = (current + if (up) VOLUME_STEP else -VOLUME_STEP).coerceIn(0, MAX_VOLUME)
            val command = MediaCommand(action = MediaAction.MEDIA_ACTION_SET_VOLUME, volume_percent = next)
            return result(mediaBridge.controlPc(command))
        }

        private fun result(sent: Boolean): PcActionResult =
            when {
                sent -> PcActionResult.DONE
                messenger.connected -> PcActionResult.UNSUPPORTED
                else -> PcActionResult.NOT_CONNECTED
            }

        private companion object {
            /** Turning the phone is not looking away. */
            const val LOOKS_AWAY = 1_500L
            val ASK_AGAIN = 5.seconds
            const val VOLUME_STEP = 10
            const val MAX_VOLUME = 100
        }
    }
