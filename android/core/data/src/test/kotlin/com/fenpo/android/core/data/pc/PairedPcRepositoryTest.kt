package com.fenpo.android.core.data.pc

import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.data.InMemoryPreferences
import com.fenpo.android.core.data.photobackup.DataStorePhotoBackupRepository
import com.fenpo.android.core.data.photobackup.PhotoBackupProgress
import com.fenpo.android.core.data.photobackup.PhotoBackupSettings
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

    private val preferences = InMemoryPreferences()
    private val repository = DataStorePairedPcRepository(preferences, PlainBox)
    private val laptop = PairedPc(id = "laptop", name = "BUGRA-LAPTOP", addresses = listOf("10.0.0.7:1"))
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
            repository.remove(pc.id)

            repository.saveBleSendCounter(pairing, 7)
            repository.saveAddresses(pairing, listOf("10.0.0.9:1"))

            assertNull(repository.pairedPc.first())
            assertNull(repository.bleSecrets(pairing))
        }

    private suspend fun names() = repository.pcs.first().map { it.name }

    private suspend fun inUse() = repository.pairedPc.first()?.name

    @Test
    fun anotherPcIsAddedAndUsed() =
        runTest {
            val first = pair(1)
            repository.saveBleSendCounter(first, 40)
            repository.save(laptop, ByteArray(32) { 2 })
            assertEquals(listOf("BUGRA-PC", "BUGRA-LAPTOP"), names())
            assertEquals("BUGRA-LAPTOP", inUse())

            repository.saveBleLink(7, "AA:BB")
            repository.use(pc.id)
            val back = assertNotNull(repository.pairedPc.first())
            assertEquals(first, back.pairing, "The same pairing as before")
            assertEquals("", back.bleAddress)
            assertEquals(
                7,
                repository.pcs
                    .first()
                    .last()
                    .associationId,
            )
            val secrets = assertNotNull(repository.bleSecrets(first))
            assertContentEquals(ByteArray(32) { 1 }, secrets.key)
            assertEquals(40L, secrets.counters.nextSend)
        }

    @Test
    fun aCounterThatComesLateIsKeptForThePcItBelongsTo() =
        runTest {
            val first = pair(1)
            repository.save(laptop, ByteArray(32) { 2 })
            repository.saveBleSendCounter(first, 90)
            repository.saveBleReceivedCounter(first, 80)
            assertEquals(BleCounters(90, 80), assertNotNull(repository.bleSecrets(first)).counters)
            val laptopPairing = assertNotNull(repository.pairedPc.first()).pairing
            assertEquals(BleCounters(), assertNotNull(repository.bleSecrets(laptopPairing)).counters)
        }

    @Test
    fun aPcThatIsPairedAgainTakesItsOwnPlace() =
        runTest {
            pair(1)
            repository.save(laptop, ByteArray(32) { 2 })
            pair(3)
            assertEquals(listOf("BUGRA-PC", "BUGRA-LAPTOP"), names())
            assertEquals("BUGRA-PC", inUse())
        }

    @Test
    fun remembersThatTheOtherSideIsAPhone() =
        runTest {
            repository.save(pc, ByteArray(32) { 1 })
            repository.save(PairedPc(id = "phone", name = "S10", phone = true), ByteArray(32) { 2 })
            assertEquals(listOf("pc" to false, "phone" to true), repository.pcs.first().map { it.id to it.phone })
        }

    @Test
    fun removingLeavesTheOthersAlone() =
        runTest {
            pair(1)
            repository.save(laptop, ByteArray(32) { 2 })
            repository.save(PairedPc(id = "work", name = "WORK"), ByteArray(32) { 3 })
            repository.use(laptop.id)

            repository.remove("work")
            assertEquals("BUGRA-LAPTOP", inUse())
            repository.remove(laptop.id)
            assertEquals("BUGRA-PC", inUse())
            repository.remove("unknown")
            assertEquals(listOf("BUGRA-PC"), names())

            repository.save(laptop, ByteArray(32) { 4 })
            assertEquals(3, repository.pairedPc.first()?.number, "A number is not given to another PC")
            repository.remove(pc.id)
            repository.remove(laptop.id)
            assertNull(repository.pairedPc.first())
        }

    /** What Fenpo stored while there could be one PC only. */
    private suspend fun fromBefore() =
        preferences.edit {
            it[stringPreferencesKey("paired_pc_id")] = "pc"
            it[stringPreferencesKey("paired_pc_name")] = "BUGRA-PC"
            it[stringPreferencesKey("paired_pc_pairing")] = "p1"
            it[stringPreferencesKey("paired_pc_addresses")] = "10.0.0.5:1,10.0.0.6:1"
            it[stringPreferencesKey("paired_pc_ble_channel_key_sealed")] = "AQID"
            it[longPreferencesKey("ble_next_send_counter")] = 12
        }

    @Test
    fun aPairingFromBeforeIsTheFirstPcAsItIs() =
        runTest {
            fromBefore()
            assertEquals(listOf("BUGRA-PC"), names())
            assertEquals(12L, assertNotNull(repository.bleSecrets("p1")).counters.nextSend)

            repository.save(laptop, ByteArray(32) { 2 })
            repository.use("pc")
            val old = assertNotNull(repository.pairedPc.first())
            assertEquals("p1", old.pairing)
            assertEquals(listOf("10.0.0.5:1", "10.0.0.6:1"), old.addresses)
            assertContentEquals(byteArrayOf(1, 2, 3), assertNotNull(repository.bleSecrets("p1")).key)
        }

    @Test
    fun aListThatCannotBeReadDoesNotHideAPc() =
        runTest {
            fromBefore()
            preferences.edit { it[intPreferencesKey("paired_pc_in_use")] = 9 }
            assertEquals("BUGRA-PC", inUse())
        }

    @Test
    fun eachPcHasItsOwnPhotoBackup() =
        runTest {
            val backup = DataStorePhotoBackupRepository(preferences)
            fromBefore()
            // Turned on by a version that knew one PC only.
            preferences.edit { it[booleanPreferencesKey("photo_backup_enabled")] = true }
            backup.saveProgress(PhotoBackupProgress(version = "v1", generation = 9))
            assertEquals(true, backup.settings.first().enabled)

            repository.save(laptop, ByteArray(32) { 2 })
            assertEquals(PhotoBackupSettings(), backup.settings.first())
            assertEquals(PhotoBackupProgress(), backup.progress.first())
            backup.setEnabled(true)

            repository.use("pc")
            assertEquals(9L, backup.progress.first().generation)
            repository.use(laptop.id)
            assertEquals(true, backup.settings.first().enabled)

            repository.remove(laptop.id)
            repository.remove("pc")
            pair(4)
            assertEquals(false, backup.settings.first().enabled, "Paired again, it has to be asked for again")
        }
}
