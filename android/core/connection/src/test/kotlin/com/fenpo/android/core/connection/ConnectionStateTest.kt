package com.fenpo.android.core.connection

import android.bluetooth.BluetoothDevice
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.currentTime
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/** What the app says about the connection, and which pairing the links belong to. */
@OptIn(ExperimentalCoroutinesApi::class)
@RunWith(RobolectricTestRunner::class)
class ConnectionStateTest {
    private val pc = PairedPc(id = "pc", name = "BUGRA-PC", certificateSha256 = "aa", pairing = "first")

    @Test
    fun aNewPairingReplacesTheLinks() =
        runTest {
            val stored = MutableStateFlow<PairedPc?>(pc)
            val log = mutableListOf<String>()
            backgroundScope.launch {
                stored.forEachPairing { current ->
                    log += "start ${current.pairing}"
                    try {
                        awaitCancellation()
                    } finally {
                        log += "end ${current.pairing}"
                    }
                }
            }
            runCurrent()

            // What the links learn themselves does not restart them.
            stored.value = pc.copy(name = "BUGRA", addresses = listOf("10.0.0.5:1"), bleAddress = "AA:BB")
            runCurrent()
            assertEquals(listOf("start first"), log)

            // The same PC again: a new key.
            stored.value = pc.copy(pairing = "second")
            runCurrent()
            assertEquals(listOf("start first", "end first", "start second"), log)

            stored.value = null
            runCurrent()
            assertEquals("end second", log.last())
        }

    @Test
    fun helloHasALimit() =
        runTest {
            val session = PcSession(LinkPath.BLUETOOTH, ConnectionStatus(), { _, _ -> 1L }, {})
            assertNull(session.helloWithin())
            assertEquals(15_000L, currentTime)

            launch {
                delay(1_000)
                session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(Hello(device_id = "pc"))))
            }
            assertEquals("pc", session.helloWithin()?.device_id)
        }

    @Test
    fun notPairedShowsUntilAPathWorks() {
        val snapshot = ConnectionSnapshot(wifi = LinkState.NOT_PAIRED)
        assertEquals(ConnectionProblem.NOT_PAIRED, snapshot.problem)
        assertEquals(ConnectionProblem.NOT_PAIRED, snapshot.copy(bluetooth = LinkState.NO_ANSWER).problem)
        assertNull(snapshot.copy(bluetooth = LinkState.CONNECTED).problem)

        // It stays through the rare new attempts.
        assertEquals(LinkState.NOT_PAIRED, LinkState.NOT_PAIRED.trying())
        assertEquals(LinkState.NOT_PAIRED, LinkState.NOT_PAIRED.ended())
        assertEquals(LinkState.CONNECTING, LinkState.NO_ANSWER.trying())
        assertEquals(LinkState.OFF, LinkState.CONNECTED.ended())
    }

    @Test
    fun anOpenChannelAloneIsNotAConnection() {
        assertFalse(ConnectionSnapshot(bluetooth = LinkState.CONNECTING).connected)
        val silent = ConnectionSnapshot(bluetooth = LinkState.NO_ANSWER)
        assertFalse(silent.connected)
        assertEquals(ConnectionProblem.NO_ANSWER, silent.problem)
        assertNull(silent.copy(wifi = LinkState.CONNECTED).problem)
    }

    @Test
    fun whatOnlyTheUserCanFixShowsNextToAWorkingPath() {
        val connected = ConnectionSnapshot(wifi = LinkState.CONNECTED)
        assertNull(connected.problem)
        assertEquals(ConnectionProblem.NEARBY_DEVICES_OFF, connected.copy(nearbyDevicesOff = true).problem)
        assertEquals(ConnectionProblem.BOND_LOST, connected.copy(bluetooth = LinkState.BOND_LOST).problem)
    }

    @Test
    fun aBondIsLostOnlyAfterThereWasOne() {
        val bond = BondWatch()
        assertFalse(bond.isLost(BluetoothDevice.BOND_NONE))
        assertFalse(bond.isLost(BluetoothDevice.BOND_BONDING))
        assertFalse(bond.isLost(BluetoothDevice.BOND_BONDED))
        assertTrue(bond.isLost(BluetoothDevice.BOND_NONE))
        assertTrue(bond.isLost(BluetoothDevice.BOND_BONDING))
        assertFalse(bond.isLost(BluetoothDevice.BOND_BONDED))
    }

    @Test
    fun theNotificationSaysWhyNothingIsConnected() {
        fun text(snapshot: ConnectionSnapshot) = ConnectionNotifications.text(snapshot)
        assertEquals(R.string.connection_connecting, text(ConnectionSnapshot()))
        assertEquals(R.string.connection_waiting, text(ConnectionSnapshot(quiet = true)))
        assertEquals(
            R.string.connection_not_paired,
            text(ConnectionSnapshot(wifi = LinkState.NOT_PAIRED, quiet = true)),
        )
        assertEquals(
            R.string.connection_connected_wifi,
            text(ConnectionSnapshot(wifi = LinkState.CONNECTED, bluetooth = LinkState.BOND_LOST)),
        )
    }
}
