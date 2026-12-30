package com.fenpo.android.core.connection

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow

/**
 * Which of the phone's networks the Wi-Fi link uses. A network that comes up does not take over from
 * one with a working link; the link moves when its network is lost or the PC cannot be reached there.
 * Used on the main thread only.
 *
 * @param rank 0 for the networks to prefer, more for those that are only a way out: one of them never
 *   takes over by itself from a network of a lower rank.
 */
internal class NetworkChoice<N : Any>(
    private val rank: (N) -> Int = { 0 },
) {
    private val _available = MutableStateFlow<Set<N>>(emptySet())
    private val _current = MutableStateFlow<N?>(null)

    /** The network to use, or `null` without any. */
    val current: StateFlow<N?> = _current.asStateFlow()

    /** Every network there is, in the order they came. */
    val available: StateFlow<Set<N>> = _available.asStateFlow()

    /** @param linked Whether the PC is connected on the current network. */
    fun onAvailable(
        network: N,
        linked: Boolean,
    ) {
        _available.value += network
        val now = _current.value
        if (now == null || (!linked && rank(network) <= rank(now))) _current.value = network
    }

    fun onLost(network: N) {
        _available.value -= network
        if (_current.value == network) _current.value = inOrder().firstOrNull()
    }

    /** Whether every network has had its turn once the PC did not answer on [network]. */
    fun isLast(network: N): Boolean = inOrder().lastOrNull() == network

    /** The PC did not answer on [failed]: use the next network, if there is another one. */
    fun tryNext(failed: N) {
        if (_current.value != failed) return
        val all = inOrder()
        if (all.size > 1) _current.value = all[(all.indexOf(failed) + 1) % all.size]
    }

    /** Those to prefer to [network], which the link uses only for want of them. */
    fun betterThan(network: N): List<N> = inOrder().filter { rank(it) < rank(network) }

    /** Those as good as [network] that came after it: the phone may be about to leave the older one. */
    fun newerThan(network: N): List<N> {
        val all = _available.value.toList()
        return all.drop(all.indexOf(network) + 1).filter { network in all && rank(it) == rank(network) }.reversed()
    }

    /** The PC can be reached on [network] too: move the link there. */
    fun prefer(network: N) {
        if (network in _available.value) _current.value = network
    }

    /** The best first, among equals the newest. */
    private fun inOrder(): List<N> = _available.value.reversed().sortedBy(rank)
}
