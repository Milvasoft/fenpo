package com.fenpo.android.core.media

import android.util.Log
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.WifiLine
import com.fenpo.android.core.transport.tls.DataConnection
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import java.io.IOException
import kotlin.time.Duration
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TimeMark
import kotlin.time.TimeSource

/** What a media connection needs of the session it belongs to. */
internal interface StreamWay {
    /** The connection below the session; a media connection ends and is opened again with it. */
    val line: Flow<WifiLine?>

    /** Whether the session, and so its streams, go on after a break. */
    val goesOn: Boolean

    suspend fun open(): DataConnection?
}

internal class PcStreamWay(
    private val messenger: PcMessenger,
) : StreamWay {
    override val line get() = messenger.wifiLine
    override val goesOn get() = messenger.wifiGoesOn

    override suspend fun open() = messenger.openDataConnection(0)
}

/** One connection that is there already; there is no other after it. */
internal class GivenStreamWay(
    private val data: DataConnection,
) : StreamWay {
    override val line = MutableStateFlow<WifiLine?>(WifiLine(data, 1, open = true))
    override val goesOn = false

    override suspend fun open() = data
}

/**
 * How long a stream whose connection keeps breaking is opened again (protocol/README, "A session that goes
 * on"): as long as the other side keeps it open. A session that got another connection starts that anew.
 */
internal class StreamBreaks(
    private val time: TimeSource = TimeSource.Monotonic,
) {
    private var since: TimeMark? = null

    /**
     * @param moved The session's own connection broke or was replaced as well.
     * @param lived How long this media connection had worked.
     */
    fun mayTryAgain(
        moved: Boolean,
        lived: Duration,
    ): Boolean {
        if (moved || lived >= LIMIT) since = null
        val first = since ?: time.markNow().also { since = it }
        return first.elapsedNow() < LIMIT
    }

    private companion object {
        val LIMIT = 12.seconds
    }
}

/** How one media connection ended. */
internal enum class StreamEnd {
    /** The stream is over: either side ended it. */
    ENDED,
    BROKE,
}

/**
 * Runs [use] on one connection after the other for the same stream, until it is over.
 *
 * @param closed Whether the stream was ended here.
 * @param use Uses the connection for as long as the session stays on the [WifiLine] given.
 * @return `false` when the connection could not be opened (again).
 */
internal suspend fun StreamWay.keepOpen(
    streamId: String,
    closed: () -> Boolean,
    use: suspend (DataConnection, WifiLine) -> StreamEnd,
): Boolean {
    val breaks = StreamBreaks()
    while (true) {
        // Also `null` when the session is over.
        val now = line.first { it == null || it.open || closed() }
        if (closed()) return true
        if (now == null) return false
        val began = TimeSource.Monotonic.markNow()
        val end =
            try {
                open()?.let { use(it, now) } ?: StreamEnd.BROKE
            } catch (e: IOException) {
                Log.i(TAG, "Media connection $streamId not opened: ${e.message}")
                StreamEnd.BROKE
            }
        if (closed() || end == StreamEnd.ENDED) return true
        if (!goesOn) return false
        val moved = line.first() != now
        if (!breaks.mayTryAgain(moved, began.elapsedNow())) return false
        Log.i(TAG, "Opening the media connection $streamId again")
        if (!moved) delay(AGAIN)
    }
}

private const val TAG = "FenpoMedia"
private val AGAIN = 300.milliseconds
