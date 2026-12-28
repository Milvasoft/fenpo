package com.fenpo.android.core.connection

import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.time.Duration
import kotlin.time.Duration.Companion.minutes

/**
 * How long one link waits between two attempts: from [min], doubling up to [max]. [hurry] ends the
 * wait at once, e.g. when the PC appears; while [quiet] the link only tries now and then and relies
 * on such events. Used on the main thread only.
 */
internal class RetryPace(
    private val min: Duration,
    private val max: Duration,
) {
    private val hurries = Channel<Unit>(Channel.CONFLATED)
    private var next = min

    /** Nothing answered for a long time ([quietAfter]): save the battery. */
    var quiet = false

    /** Try now, and quickly again if that fails. */
    fun hurry() {
        next = min
        hurries.trySend(Unit)
    }

    /** The link worked: the next wait is short again. */
    fun reset() {
        next = min
    }

    /** The PC seems to be away: wait as long as this link ever does, until [hurry]. */
    fun slowDown() {
        next = max
    }

    /** Waits before the next attempt: [atLeast] when given, else the growing wait. */
    suspend fun pause(atLeast: Duration? = null) {
        val wait = maxOf(atLeast ?: next, if (quiet) RARELY else Duration.ZERO)
        next = if (withTimeoutOrNull(wait) { hurries.receive() } != null) min else (next * 2).coerceAtMost(max)
    }

    companion object {
        /** Wait while [quiet], and when only the user can help (the PC forgot this phone). */
        val RARELY = 15.minutes

        /** Wait after the PC accepted a channel but said nothing on it. */
        val AFTER_SILENCE = 2.minutes
    }
}

/**
 * Calls [setQuiet] with `true` once [connected] stayed `false` for [limit], and with `false` as soon
 * as it is `true` or [restarts] changes (the user opened Fenpo, the PC appeared).
 */
internal suspend fun quietAfter(
    limit: Duration,
    connected: Flow<Boolean>,
    restarts: Flow<Int>,
    setQuiet: (Boolean) -> Unit,
) {
    combine(connected.distinctUntilChanged(), restarts, ::Pair).collectLatest { (isConnected, _) ->
        setQuiet(false)
        if (!isConnected) {
            delay(limit)
            setQuiet(true)
        }
    }
}
