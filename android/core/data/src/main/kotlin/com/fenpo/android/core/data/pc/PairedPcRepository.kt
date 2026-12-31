package com.fenpo.android.core.data.pc

import android.util.Base64
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.MutablePreferences
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import com.fenpo.android.core.data.photobackup.PhotoBackupKeys
import com.fenpo.android.core.security.SecretBox
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.withContext
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton

/**
 * A PC this phone has paired with.
 *
 * @property id Stable PC id from the pairing code.
 * @property name User visible name, e.g. "BUGRA-PC".
 * @property certificateSha256 Hex SHA-256 of the PC's TLS certificate; the pin for every connection.
 * @property addresses Last known data channel endpoints, `host:port` or `[ipv6]:port`.
 * @property bleAddress Bluetooth address of the PC from the companion device association.
 * @property associationId CompanionDeviceManager association id, 0 before association.
 * @property pairing Changes with every pairing, also with the same PC: each one brings a new BLE key.
 *   Empty for a pairing made before Fenpo stored it.
 * @property wakeAddresses The PC's network adapters that can wake it; empty when it named none.
 * @property phone It is not a PC but another Android phone that lets itself be used (DECISIONS #100).
 * @property number Its place in the phone's list; no other PC gets it while there is one in the list.
 */
data class PairedPc(
    val id: String,
    val name: String,
    val certificateSha256: String = "",
    val addresses: List<String> = emptyList(),
    val bleAddress: String = "",
    val associationId: Int = 0,
    val pairing: String = "",
    val wakeAddresses: List<WakeAddress> = emptyList(),
    val number: Int = 0,
    val phone: Boolean = false,
)

/**
 * A network adapter of the PC that Windows lets wake it.
 *
 * @property mac The adapter's address, 12 hex digits.
 * @property address The PC's last IPv4 address on it, may be empty.
 * @property broadcast Broadcast address of that network, may be empty.
 */
data class WakeAddress(
    val mac: String,
    val address: String,
    val broadcast: String,
)

/** AES-GCM counters of the BLE channel (docs/ANDROID.md §4); they never go back for one key. */
data class BleCounters(
    val nextSend: Long = 1,
    val lastReceived: Long = 0,
)

/** The BLE channel key of one pairing with the counters that belong to it. */
class BleSecrets(
    val key: ByteArray,
    val counters: BleCounters,
)

/**
 * The PCs this phone has paired with. One of them is in use; home, PC and the connection only know
 * that one. Pairing writes them.
 *
 * What a connection writes names its [PairedPc.pairing]; a late write of a connection from before
 * the last pairing is ignored, so it cannot touch the new pairing's counters or addresses. One for a
 * PC that is no longer in use still counts: its counters must not go back.
 */
interface PairedPcRepository {
    /** The PC in use, or `null` before the first pairing. */
    val pairedPc: Flow<PairedPc?>

    /** All of them, in the order they were paired. */
    val pcs: Flow<List<PairedPc>>

    /** Uses the PC with [id] from now on. */
    suspend fun use(id: String)

    /**
     * Remembers [pc] and uses it, with its BLE channel key. One with the same id is replaced and its
     * counters restart.
     */
    suspend fun save(
        pc: PairedPc,
        bleChannelKey: ByteArray,
    )

    /** Stores the result of the companion device association of the PC in use. */
    suspend fun saveBleLink(
        associationId: Int,
        address: String,
    )

    /** Replaces the PC's data channel addresses ("ip:port"), best first, as last seen on the network. */
    suspend fun saveAddresses(
        pairing: String,
        addresses: List<String>,
    )

    /** Replaces the adapters that can wake the PC. */
    suspend fun saveWakeAddresses(
        pairing: String,
        addresses: List<WakeAddress>,
    )

    /** Replaces the PC's name. */
    suspend fun saveName(
        pairing: String,
        name: String,
    )

    /**
     * The BLE channel key, decrypted, and its counters, read in one go so a key never meets the
     * counters of another pairing; `null` if there is no such [pairing] any more or it has no key.
     */
    suspend fun bleSecrets(pairing: String): BleSecrets?

    /** Stores the next send counter before a message leaves the phone. */
    suspend fun saveBleSendCounter(
        pairing: String,
        nextSend: Long,
    )

    /** Stores the last counter accepted from the PC. */
    suspend fun saveBleReceivedCounter(
        pairing: String,
        lastReceived: Long,
    )

    /** Forgets the PC with [id]. When it was in use, the one paired first of the others is. */
    suspend fun remove(id: String)
}

/**
 * [PairedPcRepository] backed by Preferences DataStore. The BLE channel key is sealed with a
 * Keystore key ([SecretBox]); the TLS key itself never leaves the Keystore.
 */
@Singleton
internal class DataStorePairedPcRepository
    @Inject
    constructor(
        private val dataStore: DataStore<Preferences>,
        private val secretBox: SecretBox,
    ) : PairedPcRepository {
        override val pairedPc: Flow<PairedPc?> = dataStore.data.map { it.pcInUse() }

        override val pcs: Flow<List<PairedPc>> = dataStore.data.map { it.pairedPcs() }

        override suspend fun use(id: String) {
            dataStore.edit { prefs ->
                prefs.pairedPcs().firstOrNull { it.id == id }?.let { prefs[PcKeys.IN_USE] = it.number }
            }
        }

        override suspend fun save(
            pc: PairedPc,
            bleChannelKey: ByteArray,
        ) {
            val sealed = withContext(Dispatchers.IO) { secretBox.seal(bleChannelKey) }
            dataStore.edit {
                val before = it.pairedPcs()
                val number = before.firstOrNull { old -> old.id == pc.id }?.number ?: it.freeNumber(before)
                val keys = PcKeys(number)
                it[keys.id] = pc.id
                it[keys.pairing] = UUID.randomUUID().toString()
                it[keys.name] = pc.name
                it[keys.certificate] = pc.certificateSha256
                it[keys.addresses] = pc.addresses.joinToString(SEPARATOR)
                it[keys.bleKey] = Base64.encodeToString(sealed, Base64.NO_WRAP)
                it.remove(keys.bleAddress)
                it.remove(keys.association)
                it.remove(keys.wake)
                it[keys.phone] = pc.phone
                it[keys.sendCounter] = BleCounters().nextSend
                it[keys.receivedCounter] = BleCounters().lastReceived
                it[PcKeys.NUMBERS] = (before.map { old -> old.number } + number).distinct().joinToString(SEPARATOR)
                it[PcKeys.LAST_NUMBER] = maxOf(number, it[PcKeys.LAST_NUMBER] ?: 0)
                it[PcKeys.IN_USE] = number
            }
        }

        override suspend fun saveBleLink(
            associationId: Int,
            address: String,
        ) {
            dataStore.edit {
                val keys = PcKeys(it.pcInUse()?.number ?: return@edit)
                it[keys.association] = associationId
                it[keys.bleAddress] = address
            }
        }

        override suspend fun saveAddresses(
            pairing: String,
            addresses: List<String>,
        ) = editPairing(pairing) { keys -> this[keys.addresses] = addresses.joinToString(SEPARATOR) }

        override suspend fun saveWakeAddresses(
            pairing: String,
            addresses: List<WakeAddress>,
        ) = editPairing(pairing) { keys ->
            this[keys.wake] =
                addresses.joinToString(
                    SEPARATOR,
                ) { "${it.mac}$PART_SEPARATOR${it.address}$PART_SEPARATOR${it.broadcast}" }
        }

        override suspend fun saveName(
            pairing: String,
            name: String,
        ) = editPairing(pairing) { keys -> this[keys.name] = name }

        override suspend fun bleSecrets(pairing: String): BleSecrets? {
            val prefs = dataStore.data.first()
            val keys = prefs.keysOf(pairing) ?: return null
            val stored = prefs[keys.bleKey] ?: return null
            val defaults = BleCounters()
            val counters =
                BleCounters(
                    prefs[keys.sendCounter] ?: defaults.nextSend,
                    prefs[keys.receivedCounter] ?: defaults.lastReceived,
                )
            val key = withContext(Dispatchers.IO) { secretBox.open(Base64.decode(stored, Base64.NO_WRAP)) }
            return BleSecrets(key, counters)
        }

        override suspend fun saveBleSendCounter(
            pairing: String,
            nextSend: Long,
        ) = editPairing(pairing) { keys -> this[keys.sendCounter] = maxOf(nextSend, this[keys.sendCounter] ?: 0) }

        override suspend fun saveBleReceivedCounter(
            pairing: String,
            lastReceived: Long,
        ) = editPairing(pairing) { keys ->
            this[keys.receivedCounter] = maxOf(lastReceived, this[keys.receivedCounter] ?: 0)
        }

        /** Applies [change] only while [pairing] is still stored. */
        private suspend fun editPairing(
            pairing: String,
            change: MutablePreferences.(PcKeys) -> Unit,
        ) {
            dataStore.edit { prefs -> prefs.keysOf(pairing)?.let { prefs.change(it) } }
        }

        override suspend fun remove(id: String) {
            dataStore.edit { prefs ->
                val before = prefs.pairedPcs()
                val gone = before.firstOrNull { it.id == id } ?: return@edit
                PcKeys(gone.number).all.forEach { prefs.remove(it) }
                // Paired again, it must not get photos without being asked for.
                PhotoBackupKeys(gone.number).all.forEach { prefs.remove(it) }
                prefs[PcKeys.NUMBERS] = (before - gone).joinToString(SEPARATOR) { it.number.toString() }
                if (prefs[PcKeys.IN_USE] == gone.number) prefs.remove(PcKeys.IN_USE)
            }
        }

        private fun Preferences.freeNumber(taken: List<PairedPc>): Int =
            if (taken.isEmpty()) 0 else maxOf(this[PcKeys.LAST_NUMBER] ?: 0, taken.maxOf { it.number }) + 1
    }
