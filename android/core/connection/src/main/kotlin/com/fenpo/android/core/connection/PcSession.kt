package com.fenpo.android.core.connection

import android.util.Log
import com.fenpo.android.core.transport.session.Heartbeat
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.Pong
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.withTimeoutOrNull
import kotlin.time.Duration
import kotlin.time.Duration.Companion.seconds

/** The two ways the phone reaches the PC (docs/ARCHITECTURE.md, ③ and ④). */
enum class LinkPath { BLUETOOTH, WIFI }

/**
 * What every channel to the PC does with the PC's messages, whichever path it runs on: `Hello`,
 * `Ping`/`Pong`, `PcStatus` and the PC's addresses in `DeviceState`. Everything else goes to
 * [onOther] for the features.
 *
 * @param transport Sends one body on this channel, answering the envelope id given (0 if none), and
 *   returns the new envelope's id.
 * @param onAddresses Called with the PC's current data channel addresses.
 * @param openData Opens a file transfer data connection to the PC on this path (Wi-Fi only);
 *   the argument is `TransferAccept.data_port`, 0 for the control port.
 * @param onWifiWanted Called when the PC needs the Wi-Fi channel for something too large for
 *   Bluetooth (`WifiWanted`, sent only on Bluetooth), with its reason.
 */
internal class PcSession(
    val path: LinkPath,
    private val status: ConnectionStatus,
    private val transport: suspend (Envelope.Body, Long) -> Long,
    private val onAddresses: suspend (List<String>) -> Unit,
    private val onOther: (Envelope, LinkPath) -> Unit = { _, _ -> },
    val openData: (suspend (Int) -> DataConnection)? = null,
    private val onWifiWanted: (String) -> Unit = {},
) {
    private val hello = CompletableDeferred<Hello>()

    /** Started by the link once the PC's `Hello` arrived; only answered Pings keep the channel. */
    val heartbeat = Heartbeat { transport(it, 0) }

    /** Waits for the PC's `Hello` on this channel. */
    suspend fun awaitHello(): Hello = hello.await()

    /**
     * The PC's `Hello`, or `null` if it stayed silent for [limit]. A channel counts as connected
     * only with it: a Bluetooth link opens to a PC that forgot this phone too.
     */
    suspend fun helloWithin(limit: Duration = HELLO_LIMIT): Hello? = withTimeoutOrNull(limit) { awaitHello() }

    /** The PC's `Hello` on this channel, if it arrived. */
    @OptIn(ExperimentalCoroutinesApi::class)
    fun helloOrNull(): Hello? = if (hello.isCompleted) hello.getCompleted() else null

    /** Sends [body] on this channel, answering [replyTo] (0 if none); returns the envelope id. */
    suspend fun send(
        body: Envelope.Body,
        replyTo: Long = 0,
    ): Long = transport(body, replyTo)

    suspend fun onEnvelope(envelope: Envelope) {
        when (val body = envelope.body) {
            is Envelope.Body.Hello -> {
                val offered = body.value.capabilities.joinToString { it.name.removePrefix("CAPABILITY_") }
                Log.i(TAG, "Hello from the PC on $path: ${body.value.os_version}, offers $offered")
                hello.complete(body.value)
                status.update { it.copy(remote = body.value) }
            }

            is Envelope.Body.Ping -> {
                transport(Envelope.Body.Pong(Pong(nonce = body.value.nonce)), envelope.id)
            }

            is Envelope.Body.Pong -> {
                heartbeat.onPong(body.value.nonce)
            }

            is Envelope.Body.PcStatus -> {
                status.update { it.copy(pcStatus = body.value) }
            }

            is Envelope.Body.WifiWanted -> {
                Log.i(TAG, "Wi-Fi wanted by PC for ${body.value.reason}")
                onWifiWanted(body.value.reason)
            }

            is Envelope.Body.DeviceState -> {
                if (body.value.addresses.isNotEmpty()) onAddresses(body.value.addresses)
            }

            else -> {
                onOther(envelope, path)
            }
        }
    }

    private companion object {
        const val TAG = "FenpoConnection"
        val HELLO_LIMIT = 15.seconds
    }
}
