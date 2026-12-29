package com.fenpo.android.core.media

import android.util.Log
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.transport.MediaFraming
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.StreamPacket
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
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
 * tells that it is gone.
 */
class MediaStreamReceiver(
    private val messenger: PcMessenger,
    private val open: MediaStreamOpen,
) {
    @Volatile private var connection: DataConnection? = null

    @Volatile private var closed = false

    /**
     * Opens the connection and hands every packet to [onPacket] on an IO thread, until either side ends it.
     *
     * @return `false` when the connection could not be opened or broke.
     */
    suspend fun run(onPacket: (StreamPacket) -> Unit): Boolean =
        coroutineScope {
            val watch = launch { closeWithTheSession() }
            try {
                withContext(Dispatchers.IO) { read(onPacket) }
            } finally {
                watch.cancel()
                close()
            }
        }

    private suspend fun read(onPacket: (StreamPacket) -> Unit): Boolean {
        try {
            val data = messenger.openDataConnection(0) ?: return false
            connection = data
            if (closed) return true
            data.use {
                data.setReadTimeout(QUIET)
                MediaFraming.writeOpen(data.sink, open)
                data.sink.flush()
                while (!closed) onPacket(MediaFraming.readPacket(data.source) ?: break)
            }
            return true
        } catch (e: CancellationException) {
            throw e
        } catch (e: IOException) {
            // Ending it from here breaks the read that waits.
            if (closed) return true
            Log.i(TAG, "Media connection ${open.stream_id} ended: ${e.message}")
            return false
        }
    }

    private suspend fun CoroutineScope.closeWithTheSession() {
        messenger.wifi.first { !it }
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
