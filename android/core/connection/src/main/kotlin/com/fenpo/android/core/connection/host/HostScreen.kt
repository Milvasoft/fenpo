package com.fenpo.android.core.connection.host

import com.fenpo.android.core.host.Guest
import com.fenpo.android.core.host.GuestSession
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.MediaStreamOpen
import kotlinx.coroutines.flow.StateFlow

/**
 * This phone's screen for the phones that may use it. The feature module with the screen capture has it,
 * so this module needs no dependency on that one.
 */
interface HostScreen {
    /** Android's capture is allowed and runs: the screen can be shown without asking. */
    val ready: StateFlow<Boolean>

    /** Who looks at the screen now. */
    val watcher: StateFlow<String?>

    /**
     * Handles what [session] sent when it is about the screen or its control.
     *
     * @param control The user lets others touch and type.
     */
    suspend fun onMessage(
        session: GuestSession,
        envelope: Envelope,
        control: Boolean,
    )

    /** Writes the picture on [data], which [guest] opened for the stream it was told. */
    suspend fun stream(
        guest: Guest,
        open: MediaStreamOpen,
        data: DataConnection,
    )

    /** The connection of [session] ended. */
    suspend fun left(session: GuestSession)

    /** Nobody may look any more: gives Android's capture back. */
    fun stop()
}
