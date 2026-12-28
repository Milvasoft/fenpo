package com.fenpo.android.core.connection

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * Which of the phone's local networks the Wi-Fi link uses. A network that comes up does not take
 * over from one with a working link; the link moves when its network is lost or the PC cannot be
 * reached there. Used on the main thread only.
 */
internal class NetworkChoice<N : Any> {
    private val available = LinkedHashSet<N>()
    private val _current = MutableStateFlow<N?>(null)

    /** The network to use, or `null` without any. */
    val current: StateFlow<N?> = _current.asStateFlow()

    /** @param linked Whether the PC is connected on the current network. */
    fun onAvailable(
        network: N,
        linked: Boolean,
    ) {
        available += network
        if (_current.value == null || !linked) _current.value = network
    }

    fun onLost(network: N) {
        available -= network
        if (_current.value == network) _current.value = available.lastOrNull()
    }

    /** The PC did not answer on [failed]: use the next network, if there is another one. */
    fun tryNext(failed: N) {
        if (_current.value != failed) return
        val all = available.toList()
        if (all.size > 1) _current.value = all[(all.indexOf(failed) + 1) % all.size]
    }
}
