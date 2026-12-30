package com.fenpo.android.core.media

import android.util.Log
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.WifiLine
import com.fenpo.android.core.transport.MediaFraming
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.MediaStreamOpen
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
 */
class MediaStreamReceiver internal constructor(
    private val way: StreamWay,
    private val open: MediaStreamOpen,
) {
    constructor(messenger: PcMessenger, open: MediaStreamOpen) : this(PcStreamWay(messenger), open)

    @Volatile private var connection: DataConnection? = null

    @Volatile private var closed = false

    /**
     * Opens the connection and hands every packet to [onPacket] on an IO thread, until either side ends it.
     *
     * @return `false` when the connection could not be opened or broke for good.
     */
    suspend fun run(onPacket: (StreamPacket) -> Unit): Boolean =
        coroutineScope {
            val watch = launch { closeWithTheSession() }
            try {
                withContext(Dispatchers.IO) {
                    way.keepOpen(open.stream_id, { closed }) { data, line -> readUntilMoved(data, line, onPacket) }
                }
            } finally {
                watch.cancel()
                close()
            }
        }

    private suspend fun readUntilMoved(
        data: DataConnection,
        line: WifiLine,
        onPacket: (StreamPacket) -> Unit,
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
                val end = read(data, onPacket)
                if (moved) StreamEnd.BROKE else end
            } finally {
                watch.cancel()
            }
        }

    private fun read(
        data: DataConnection,
        onPacket: (StreamPacket) -> Unit,
    ): StreamEnd {
        connection = data
        try {
            if (closed) return StreamEnd.ENDED
            data.use {
                data.setReadTimeout(QUIET)
                MediaFraming.writeOpen(data.sink, open)
                data.sink.flush()
                while (!closed) onPacket(MediaFraming.readPacket(data.source) ?: break)
            }
            return StreamEnd.ENDED
        } catch (e: IOException) {
            // Ending it from here breaks the read that waits.
            if (closed) return StreamEnd.ENDED
            Log.i(TAG, "Media connection ${open.stream_id} ended: ${e.message}")
            return StreamEnd.BROKE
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
