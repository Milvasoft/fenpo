package com.fenpo.android.core.data.pc

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.data.InMemoryPreferences
import com.fenpo.android.core.security.SecretBox
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertNotEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull

@RunWith(AndroidJUnit4::class)
class PairedPcRepositoryTest {
    private object PlainBox : SecretBox {
        override fun seal(plaintext: ByteArray): ByteArray = plaintext

        override fun open(sealed: ByteArray): ByteArray = sealed
    }

    private val repository = DataStorePairedPcRepository(InMemoryPreferences(), PlainBox)
    private val pc = PairedPc(id = "pc", name = "BUGRA-PC", addresses = listOf("10.0.0.5:1"))

    private suspend fun pair(key: Byte): String {
        repository.save(pc, ByteArray(32) { key })
        return assertNotNull(repository.pairedPc.first()).pairing
    }

    @Test
    fun pairingTheSamePcAgainIsANewPairingWithNewCounters() =
        runTest {
            val first = pair(1)
            repository.saveBleSendCounter(first, 40)
            val second = pair(2)

            assertNotEquals(first, second)
            val secrets = assertNotNull(repository.bleSecrets(second))
            assertContentEquals(ByteArray(32) { 2 }, secrets.key)
            assertEquals(BleCounters(), secrets.counters)
            assertNull(repository.bleSecrets(first), "the old key is gone")
        }

    @Test
    fun lateWritesOfAnOldPairingAreIgnored() =
        runTest {
            val old = pair(1)
            val current = pair(2)
            repository.saveBleSendCounter(current, 3)

            repository.saveBleSendCounter(old, 500)
            repository.saveBleReceivedCounter(old, 500)
            repository.saveAddresses(old, listOf("10.0.0.99:1"))

            assertEquals(BleCounters(nextSend = 3), assertNotNull(repository.bleSecrets(current)).counters)
            assertEquals(pc.addresses, repository.pairedPc.first()?.addresses)
        }

    @Test
    fun remembersHowToWakeThePcUntilItIsPairedAgain() =
        runTest {
            val pairing = pair(1)
            val cable = WakeAddress("0a1b2c3d4e5f", "192.168.1.20", "192.168.1.255")
            val wifi = WakeAddress("0a1b2c3d4e60", "", "10.0.0.255")
            repository.saveWakeAddresses(pairing, listOf(cable, wifi))
            assertEquals(listOf(cable, wifi), repository.pairedPc.first()?.wakeAddresses)

            repository.saveWakeAddresses(pairing, emptyList())
            assertEquals(emptyList(), repository.pairedPc.first()?.wakeAddresses)

            repository.saveWakeAddresses(pairing, listOf(cable))
            pair(2)
            assertEquals(emptyList(), repository.pairedPc.first()?.wakeAddresses)
        }

    @Test
    fun countersNeverGoBack() =
        runTest {
            val pairing = pair(1)
            repository.saveBleSendCounter(pairing, 9)
            repository.saveBleSendCounter(pairing, 4)

            assertEquals(9L, assertNotNull(repository.bleSecrets(pairing)).counters.nextSend)
        }

    @Test
    fun nothingIsWrittenAfterThePcWasForgotten() =
        runTest {
            val pairing = pair(1)
            repository.clear()

            repository.saveBleSendCounter(pairing, 7)
            repository.saveAddresses(pairing, listOf("10.0.0.9:1"))

            assertNull(repository.pairedPc.first())
            assertNull(repository.bleSecrets(pairing))
        }
}
