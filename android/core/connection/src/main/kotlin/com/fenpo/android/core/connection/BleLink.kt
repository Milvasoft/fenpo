package com.fenpo.android.core.connection

import android.annotation.SuppressLint
import android.bluetooth.BluetoothAdapter
import android.bluetooth.BluetoothDevice
import android.bluetooth.BluetoothManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.util.Log
import androidx.core.content.ContextCompat
import com.fenpo.android.core.ble.BleChannel
import com.fenpo.android.core.ble.BleCounterStore
import com.fenpo.android.core.ble.GattConnection
import com.fenpo.android.core.ble.GattState
import com.fenpo.android.core.transport.ble.BleChannelCrypto
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.async
import kotlinx.coroutines.cancelChildren
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.sync.Mutex
import kotlin.time.Duration.Companion.seconds

/**
 * The BLE channel's key and counters of one pairing. One object serves every BLE link of that
 * pairing while the process lives: a message still being sent on the old link and one on the new
 * link take their counters from the same place, so no AES-GCM nonce repeats.
 */
internal class BleKeys(
    val pairing: String,
    val crypto: BleChannelCrypto,
    val counters: BleCounterStore,
) {
    val sendLock = Mutex()
}

/**
 * The ③ Fenpo BLE channel to the paired PC at [address]: connects, says `Hello`, and connects again
 * when the link drops, Bluetooth comes back or the PC stops answering. Runs next to [WifiLink].
 *
 * Callers must hold `BLUETOOTH_CONNECT`.
 */
@SuppressLint("MissingPermission")
internal class BleLink(
    private val context: Context,
    private val pcId: String,
    private val address: String,
    private val keys: BleKeys,
    private val localHello: () -> Hello,
    private val status: ConnectionStatus,
    private val pace: RetryPace,
    private val onAddresses: suspend (List<String>) -> Unit,
    private val onWifiWanted: () -> Unit,
    private val onOther: (Envelope, LinkPath) -> Unit,
    private val onHelloAgain: () -> Unit,
    private val onWrongPc: () -> Unit,
    private val onSession: (PcSession?) -> Unit,
) {
    private val adapter = context.getSystemService(BluetoothManager::class.java).adapter

    /** Runs until cancelled. */
    suspend fun run() {
        val device = adapter.getRemoteDevice(address)
        try {
            bluetoothOn().collectLatest { on ->
                if (!on) {
                    status.update { it.copy(bluetooth = LinkState.OFF) }
                    return@collectLatest
                }
                pace.reset()
                val bond = BondWatch()
                bondStates(device).map(bond::isLost).distinctUntilChanged().collectLatest { lost ->
                    if (lost) {
                        // Trying on would fail or ask for a new Bluetooth pairing again and again.
                        Log.w(TAG, "The Bluetooth pairing with the PC is gone")
                        status.update { it.copy(bluetooth = LinkState.BOND_LOST) }
                    } else {
                        keepLinked(device)
                    }
                }
            }
        } finally {
            status.update { it.copy(bluetooth = LinkState.OFF, rssi = null) }
        }
    }

    private suspend fun keepLinked(device: BluetoothDevice) {
        var silences = 0
        while (true) {
            when (connectOnce(device)) {
                Outcome.ENDED -> {
                    silences = 0
                    pace.pause()
                }

                Outcome.FAILED -> {
                    pace.pause()
                }

                Outcome.SILENT -> {
                    // The PC cannot say "not paired" here: it cannot read a message without the key and
                    // drops it. Repeated silence means that only when Wi-Fi heard it from the PC.
                    silences++
                    val forgotten = silences > 1 && status.snapshot.value.wifi == LinkState.NOT_PAIRED
                    val state = if (forgotten) LinkState.NOT_PAIRED else LinkState.NO_ANSWER
                    status.update { it.copy(bluetooth = state) }
                    pace.pause(if (forgotten) RetryPace.RARELY else RetryPace.AFTER_SILENCE)
                }

                Outcome.WRONG_PC -> {
                    onWrongPc()
                    return
                }
            }
        }
    }

    private suspend fun connectOnce(device: BluetoothDevice): Outcome {
        val gatt = GattConnection(context, device)
        val channel = BleChannel(gatt, keys.crypto, keys.counters, keys.sendLock)
        val session =
            PcSession(
                LinkPath.BLUETOOTH,
                status,
                transport = { body, replyTo -> channel.send(body, replyTo = replyTo) },
                onAddresses = onAddresses,
                onOther = onOther,
                // The PC has a file or a large clipboard item and waits 10 s for Wi-Fi.
                onWifiWanted = { onWifiWanted() },
                onHelloAgain = onHelloAgain,
            )
        status.update { it.copy(bluetooth = it.bluetooth.trying()) }
        try {
            // autoConnect: waits quietly until the PC is reachable instead of failing.
            channel.open(autoConnect = true)
            Log.i(TAG, "BLE link open")
            return coroutineScope {
                launch { channel.incoming.collect { session.onEnvelope(it) } }
                launch { measureSignal(gatt) }
                val dropped =
                    async {
                        gatt.state.first { it is GattState.Disconnected }
                        Outcome.ENDED
                    }
                val talk = async { talk(session) }
                val outcome =
                    select<Outcome> {
                        dropped.onAwait { it }
                        talk.onAwait { it }
                    }
                coroutineContext.cancelChildren()
                outcome
            }
        } catch (e: Exception) {
            // GATT timeouts and a closed GattConnection arrive as cancellations too; only our own ends the loop.
            currentCoroutineContext().ensureActive()
            Log.w(TAG, "BLE link failed: ${e.message}")
            return Outcome.FAILED
        } finally {
            onSession(null)
            channel.close()
            status.update { it.copy(bluetooth = it.bluetooth.ended(), rssi = null) }
        }
    }

    /** Says `Hello`, then checks that the PC keeps answering; returns when it does not. */
    private suspend fun talk(session: PcSession): Outcome {
        session.sayHello(localHello())
        val answer = session.helloWithin()
        if (answer == null) {
            Log.w(TAG, "The PC did not answer on Bluetooth")
            return Outcome.SILENT
        }
        // The channel's key belongs to this pairing, so another PC mostly stays silent; one that does
        // answer with another identity is dropped.
        if (answer.device_id != pcId) {
            Log.w(TAG, "Bluetooth reached another PC: ${answer.device_name}")
            return Outcome.WRONG_PC
        }
        status.update { it.copy(bluetooth = LinkState.CONNECTED) }
        pace.reset()
        onSession(session)
        // Once the PC has spoken the protocol, only answered Pings keep the link (device test A2).
        session.heartbeat.run()
        Log.w(TAG, "PC stopped answering Ping, reconnecting")
        return Outcome.ENDED
    }

    private suspend fun measureSignal(gatt: GattConnection) {
        while (true) {
            val rssi =
                try {
                    gatt.readRssi()
                } catch (e: TimeoutCancellationException) {
                    Log.d(TAG, "RSSI: ${e.message}")
                    null
                }
            status.update { it.copy(rssi = rssi) }
            delay(RSSI_INTERVAL)
        }
    }

    private fun bluetoothOn(): Flow<Boolean> =
        onBroadcast(BluetoothAdapter.ACTION_STATE_CHANGED) { adapter.isEnabled }.distinctUntilChanged()

    private fun bondStates(device: BluetoothDevice): Flow<Int> =
        onBroadcast(BluetoothDevice.ACTION_BOND_STATE_CHANGED) { device.bondState }

    /** Emits [read] now and after every [action]. */
    private fun <T> onBroadcast(
        action: String,
        read: () -> T,
    ): Flow<T> =
        callbackFlow {
            val receiver =
                object : BroadcastReceiver() {
                    override fun onReceive(
                        context: Context,
                        intent: Intent,
                    ) {
                        trySend(read())
                    }
                }
            // Only the system may send these, but the Bluetooth process is not the system's own uid: a
            // receiver that is not exported does not get them.
            ContextCompat.registerReceiver(context, receiver, IntentFilter(action), ContextCompat.RECEIVER_EXPORTED)
            trySend(read())
            awaitClose { context.unregisterReceiver(receiver) }
        }

    private enum class Outcome { ENDED, FAILED, SILENT, WRONG_PC }

    private companion object {
        const val TAG = "FenpoConnection"
        val RSSI_INTERVAL = 5.seconds
    }
}

/**
 * Tells a removed Bluetooth pairing from one that was never seen: the PC's address may be one that
 * Android does not list as paired, so "not paired" counts only after "paired".
 */
internal class BondWatch {
    private var wasBonded = false
    private var lost = false

    /** @param state `BluetoothDevice.BOND_*` */
    fun isLost(state: Int): Boolean {
        when (state) {
            BluetoothDevice.BOND_BONDED -> {
                wasBonded = true
                lost = false
            }

            BluetoothDevice.BOND_NONE -> {
                lost = wasBonded
            }
        }
        return lost
    }
}
