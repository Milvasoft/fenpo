package com.fenpo.android.feature.settings

import android.net.Uri
import androidx.lifecycle.ViewModel
import androidx.lifecycle.viewModelScope
import com.fenpo.android.core.connection.host.GuestSendResult
import com.fenpo.android.core.connection.host.HostScreen
import com.fenpo.android.core.connection.host.PhoneHost
import com.fenpo.android.core.connection.host.PhoneHostStarter
import com.fenpo.android.core.data.device.PhoneControl
import com.fenpo.android.core.data.host.HostGuest
import com.fenpo.android.core.data.host.HostRepository
import dagger.hilt.android.lifecycle.HiltViewModel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.SharingStarted
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.stateIn
import kotlinx.coroutines.launch
import javax.inject.Inject
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/** A phone that was allowed to use this one. */
data class SharedWith(
    val guest: HostGuest,
    val connected: Boolean,
)

/**
 * @property control The others may touch and type here.
 * @property service The accessibility service that does it is on.
 * @property screenReady Android allowed the capture of the screen, and it holds.
 * @property asking Name of a phone that wants to pair now.
 */
data class SharePhoneState(
    val on: Boolean = false,
    val control: Boolean = false,
    val service: Boolean = false,
    val screenReady: Boolean = false,
    val guests: List<SharedWith> = emptyList(),
    val asking: String? = null,
)

/** Settings > Share this phone: who may use it, and the code that lets another one in. */
@HiltViewModel
class SharePhoneViewModel
    @Inject
    constructor(
        private val repository: HostRepository,
        private val host: PhoneHost,
        private val starter: PhoneHostStarter,
        private val screen: HostScreen,
        phoneControl: PhoneControl,
    ) : ViewModel() {
        /** `null` until read. */
        val state: StateFlow<SharePhoneState?> =
            combine(repository.settings, host.state, phoneControl.available, screen.ready) { all, now, service, ready ->
                SharePhoneState(
                    on = all.on,
                    control = all.control,
                    service = service,
                    screenReady = ready,
                    guests = all.guests.map { SharedWith(it, it.certificateSha256 in now.connected) },
                    asking = now.asking,
                )
            }.stateIn(viewModelScope, SharingStarted.WhileSubscribed(5_000), null)

        private val _code = MutableStateFlow<String?>(null)

        /** What the QR code says, or `null` while there is none to show. */
        val code: StateFlow<String?> = _code.asStateFlow()

        private val looking = MutableStateFlow(false)

        init {
            viewModelScope.launch {
                // A code works once: a phone that came in by it makes a new one.
                val guests = repository.settings.map { all -> all.guests.map { it.certificateSha256 } }
                combine(looking, host.state.map { it.listening }, guests) { looking, listening, guests ->
                    Triple(looking, listening, guests)
                }.distinctUntilChanged().collectLatest { (looking, listening) ->
                    _code.value = null
                    while (looking && listening) {
                        val uri = host.code()
                        _code.value = uri?.text()
                        delay(if (uri == null) LOOK_AGAIN else CODE_LASTS)
                    }
                }
            }
        }

        /** The page is in front, or is left: a code nobody sees is worth nothing. */
        fun look(on: Boolean) {
            looking.value = on
            if (!on) host.hideCode()
        }

        fun setOn(on: Boolean) {
            viewModelScope.launch {
                repository.setOn(on)
                if (on) starter.start()
            }
        }

        fun setControl(allowed: Boolean) {
            viewModelScope.launch { repository.setControl(allowed) }
        }

        fun answer(allowed: Boolean) = host.answer(allowed)

        fun stopScreen() = screen.stop()

        fun remove(guest: HostGuest) {
            viewModelScope.launch { host.remove(guest) }
        }

        suspend fun sendClipboard(guest: HostGuest): GuestSendResult = host.sendClipboard(guest)

        fun sendFiles(
            guest: HostGuest,
            uris: List<Uri>,
        ): GuestSendResult = host.sendFiles(guest, uris)

        private companion object {
            val LOOK_AGAIN = 2.seconds

            /** Less than the five minutes a code holds. */
            val CODE_LASTS = 4.minutes
        }
    }
