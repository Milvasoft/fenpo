package com.fenpo.android.core.data.pc

import android.util.Base64
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.MutablePreferences
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey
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
 * The paired PC, if any. Pairing writes it; home, PC and the connection read it.
 *
 * What a connection writes names its [PairedPc.pairing]; a late write of a connection from before
 * the last pairing is ignored, so it cannot touch the new pairing's counters or addresses.
 */
interface PairedPcRepository {
    /** The paired PC, or `null` before the first pairing. */
    val pairedPc: Flow<PairedPc?>

    /** Remembers [pc] as the paired PC, replacing any earlier one, with its BLE channel key. Counters restart. */
    suspend fun save(
        pc: PairedPc,
        bleChannelKey: ByteArray,
    )

    /** Stores the result of the companion device association. */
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
     * counters of another pairing; `null` if [pairing] is not the current one or has no key.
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

    /** Forgets the paired PC. */
    suspend fun clear()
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
        override val pairedPc: Flow<PairedPc?> =
            dataStore.data.map { prefs ->
                val id = prefs[PC_ID] ?: return@map null
                PairedPc(
                    id = id,
                    name = prefs[PC_NAME].orEmpty(),
                    certificateSha256 = prefs[PC_CERT].orEmpty(),
                    addresses = prefs[PC_ADDRESSES]?.split(SEPARATOR)?.filter { it.isNotEmpty() }.orEmpty(),
                    bleAddress = prefs[PC_BLE_ADDRESS].orEmpty(),
                    associationId = prefs[PC_ASSOCIATION] ?: 0,
                    pairing = prefs[PC_PAIRING].orEmpty(),
                    wakeAddresses =
                        prefs[PC_WAKE]
                            ?.split(SEPARATOR)
                            ?.map { it.split(PART_SEPARATOR) }
                            ?.filter { it.size == WAKE_PARTS }
                            ?.map { (mac, address, broadcast) -> WakeAddress(mac, address, broadcast) }
                            .orEmpty(),
                )
            }

        override suspend fun save(
            pc: PairedPc,
            bleChannelKey: ByteArray,
        ) {
            val sealed = withContext(Dispatchers.IO) { secretBox.seal(bleChannelKey) }
            dataStore.edit {
                it[PC_ID] = pc.id
                it[PC_PAIRING] = UUID.randomUUID().toString()
                it[PC_NAME] = pc.name
                it[PC_CERT] = pc.certificateSha256
                it[PC_ADDRESSES] = pc.addresses.joinToString(SEPARATOR)
                it[PC_BLE_KEY] = Base64.encodeToString(sealed, Base64.NO_WRAP)
                it.remove(PC_BLE_ADDRESS)
                it.remove(PC_ASSOCIATION)
                it.remove(PC_WAKE)
                it[SEND_COUNTER] = BleCounters().nextSend
                it[RECEIVED_COUNTER] = BleCounters().lastReceived
            }
        }

        override suspend fun saveBleLink(
            associationId: Int,
            address: String,
        ) {
            dataStore.edit {
                it[PC_ASSOCIATION] = associationId
                it[PC_BLE_ADDRESS] = address
            }
        }

        override suspend fun saveAddresses(
            pairing: String,
            addresses: List<String>,
        ) = editPairing(pairing) { it[PC_ADDRESSES] = addresses.joinToString(SEPARATOR) }

        override suspend fun saveWakeAddresses(
            pairing: String,
            addresses: List<WakeAddress>,
        ) = editPairing(pairing) { prefs ->
            prefs[PC_WAKE] =
                addresses.joinToString(
                    SEPARATOR,
                ) { "${it.mac}$PART_SEPARATOR${it.address}$PART_SEPARATOR${it.broadcast}" }
        }

        override suspend fun saveName(
            pairing: String,
            name: String,
        ) = editPairing(pairing) { it[PC_NAME] = name }

        override suspend fun bleSecrets(pairing: String): BleSecrets? {
            val prefs = dataStore.data.first()
            if (!prefs.holds(pairing)) return null
            val stored = prefs[PC_BLE_KEY] ?: return null
            val defaults = BleCounters()
            val counters =
                BleCounters(
                    prefs[SEND_COUNTER] ?: defaults.nextSend,
                    prefs[RECEIVED_COUNTER] ?: defaults.lastReceived,
                )
            val key = withContext(Dispatchers.IO) { secretBox.open(Base64.decode(stored, Base64.NO_WRAP)) }
            return BleSecrets(key, counters)
        }

        override suspend fun saveBleSendCounter(
            pairing: String,
            nextSend: Long,
        ) = editPairing(pairing) { it[SEND_COUNTER] = maxOf(nextSend, it[SEND_COUNTER] ?: 0) }

        override suspend fun saveBleReceivedCounter(
            pairing: String,
            lastReceived: Long,
        ) = editPairing(pairing) { it[RECEIVED_COUNTER] = maxOf(lastReceived, it[RECEIVED_COUNTER] ?: 0) }

        /** Applies [change] only while [pairing] is still the stored one. */
        private suspend fun editPairing(
            pairing: String,
            change: (MutablePreferences) -> Unit,
        ) {
            dataStore.edit { prefs -> if (prefs.holds(pairing)) change(prefs) }
        }

        private fun Preferences.holds(pairing: String): Boolean =
            this[PC_ID] != null && this[PC_PAIRING].orEmpty() == pairing

        override suspend fun clear() {
            dataStore.edit { prefs -> KEYS.forEach { prefs.remove(it) } }
        }

        private companion object {
            const val SEPARATOR = ","
            const val PART_SEPARATOR = "|"
            const val WAKE_PARTS = 3
            val PC_ID = stringPreferencesKey("paired_pc_id")
            val PC_PAIRING = stringPreferencesKey("paired_pc_pairing")
            val PC_NAME = stringPreferencesKey("paired_pc_name")
            val PC_CERT = stringPreferencesKey("paired_pc_certificate_sha256")
            val PC_ADDRESSES = stringPreferencesKey("paired_pc_addresses")
            val PC_BLE_KEY = stringPreferencesKey("paired_pc_ble_channel_key_sealed")
            val PC_BLE_ADDRESS = stringPreferencesKey("paired_pc_ble_address")
            val PC_ASSOCIATION = intPreferencesKey("paired_pc_association_id")
            val PC_WAKE = stringPreferencesKey("paired_pc_wake_addresses")
            val SEND_COUNTER = longPreferencesKey("ble_next_send_counter")
            val RECEIVED_COUNTER = longPreferencesKey("ble_last_received_counter")
            val KEYS =
                listOf(
                    PC_ID,
                    PC_PAIRING,
                    PC_NAME,
                    PC_CERT,
                    PC_ADDRESSES,
                    PC_BLE_KEY,
                    PC_BLE_ADDRESS,
                    PC_ASSOCIATION,
                    PC_WAKE,
                    SEND_COUNTER,
                    RECEIVED_COUNTER,
                )
        }
    }
