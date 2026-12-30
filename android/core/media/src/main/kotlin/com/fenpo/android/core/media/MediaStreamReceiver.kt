package com.fenpo.android.core.media

import android.util.Log
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.WifiLine
import com.fenpo.android.core.transport.MediaFraming
import com.fenpo.android.core.transport.media.NewestFirst
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.StreamKind
import com.fenpo.protocol.v1.StreamPacket
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.IOException
import kotlin.time.Duration.Companion.hours

/**
 * A media connection the phone opens and the PC writes on (protocol/README "Media connections"): the
 * PC's sound and the PC's screen. A PC with nothing to send is quiet, so only the control session
 * tells that it is gone. In a session that goes on after a break the stream does too, with the same id.
 * The pictures of the PC's screen come as datagrams where the network lets them through.
 */
class MediaStreamReceiver internal constructor(
    private val way: StreamWay,
    private val open: MediaStreamOpen,
) {
    constructor(messenger: PcMessenger, open: MediaStreamOpen) : this(PcStreamWay(messenger), open)

    @Volatile private var connection: DataConnection? = null

    @Volatile private var closed = false

    /**
     * Opens the connection and hands every packet to [onPacket], one at a time but not always on the same
     * thread, until either side ends it.
     *
     * @return `false` when the connection could not be opened or broke for good.
     */
    suspend fun run(onPacket: (StreamPacket) -> Unit): Boolean =
        coroutineScope {
            val watch = launch { closeWithTheSession() }
            val joined = NewestFirst(onPacket)
            try {
                withContext(Dispatchers.IO) {
                    way.keepOpen(open.stream_id, { closed }) { data, line -> readUntilMoved(data, line, joined) }
                }
            } finally {
                watch.cancel()
                close()
            }
        }

    private suspend fun readUntilMoved(
        data: DataConnection,
        line: WifiLine,
        joined: NewestFirst,
    ): StreamEnd =
        coroutineScope {
            var moved = false
            val watch =
                launch {
                    way.line.first { it != null && it != line }
                    // The PC may be silent, so nothing else tells that this connection is dead.
                    moved = true
                    data.abort()
                }
            try {
                val end = read(data, joined)
                if (moved) StreamEnd.BROKE else end
            } finally {
                watch.cancel()
            }
        }

    private fun read(
        data: DataConnection,
        joined: NewestFirst,
    ): StreamEnd {
        connection = data
        val datagrams =
            if (open.kind == StreamKind.STREAM_KIND_PC_SCREEN) {
                WatchedDatagrams.open(data.bindDatagrams, joined::take)
            } else {
                null
            }
        try {
            if (closed) return StreamEnd.ENDED
            data.use {
                data.setReadTimeout(QUIET)
                MediaFraming.writeOpen(data.sink, open.copy(datagrams = datagrams?.offer))
                data.sink.flush()
                while (!closed) joined.take(MediaFraming.readPacket(data.source) ?: break)
            }
            return StreamEnd.ENDED
        } catch (e: IOException) {
            // Ending it from here breaks the read that waits.
            if (closed) return StreamEnd.ENDED
            Log.i(TAG, "Media connection ${open.stream_id} ended: ${e.message}")
            return StreamEnd.BROKE
        } finally {
            datagrams?.close()
        }
    }

    private suspend fun closeWithTheSession() {
        way.line.first { it == null }
        close()
    }

    /** Ends the stream now, from any thread. */
    fun close() {
        closed = true
        connection?.abort()
    }

    private companion object {
        const val TAG = "FenpoMedia"

        /** As long as a PC may have nothing to send. */
        val QUIET = 24.hours
    }
}
