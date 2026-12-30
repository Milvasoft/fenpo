package com.fenpo.android.core.connection.transfer

import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import java.util.concurrent.ConcurrentHashMap

/**
 * Which running transfers are paused (`TransferPause`). Either side may pause and go on, the newer wish
 * counts; one the PC did not hear is told once it is back.
 */
internal class TransferHolds {
    private val holds = ConcurrentHashMap<String, MutableStateFlow<Boolean>>()
    private val unheard = ConcurrentHashMap.newKeySet<String>()

    fun open(id: String) {
        holds.putIfAbsent(id, MutableStateFlow(false))
    }

    fun close(id: String) {
        holds.remove(id)
        unheard -= id
    }

    /** Follows whether the transfer is paused; one nobody opened never is. */
    fun of(id: String): StateFlow<Boolean> = holds[id] ?: NEVER

    fun isHeld(id: String): Boolean = of(id).value

    /**
     * The user's wish on this phone.
     *
     * @return `false` when nothing changes.
     */
    fun wish(
        id: String,
        paused: Boolean,
    ): Boolean {
        val hold = holds[id] ?: return false
        if (!hold.compareAndSet(!paused, paused)) return false
        unheard += id
        return true
    }

    /** The PC's wish, which is newer than what it has not heard yet. */
    fun take(
        id: String,
        paused: Boolean,
    ): Boolean {
        val hold = holds[id] ?: return false
        unheard -= id
        return hold.compareAndSet(!paused, paused)
    }

    /** The PC heard that the transfer is [paused]. */
    fun heard(
        id: String,
        paused: Boolean,
    ) {
        if (isHeld(id) == paused) unheard -= id
    }

    fun unheard(): List<String> = unheard.toList()

    private companion object {
        val NEVER = MutableStateFlow(false)
    }
}
