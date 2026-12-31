package com.fenpo.android.core.data.pc

import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.booleanPreferencesKey
import androidx.datastore.preferences.core.intPreferencesKey
import androidx.datastore.preferences.core.longPreferencesKey
import androidx.datastore.preferences.core.stringPreferencesKey

internal const val SEPARATOR = ","
internal const val PART_SEPARATOR = "|"
private const val WAKE_PARTS = 3

/**
 * Where the PC with this number in the phone's list is stored. Number 0 has the names from when there
 * could be one PC only: that pairing needs no moving, so none can be lost.
 */
internal class PcKeys(
    number: Int,
) {
    private val end = if (number == 0) "" else "_$number"

    val id = stringPreferencesKey("paired_pc_id$end")
    val pairing = stringPreferencesKey("paired_pc_pairing$end")
    val name = stringPreferencesKey("paired_pc_name$end")
    val certificate = stringPreferencesKey("paired_pc_certificate_sha256$end")
    val addresses = stringPreferencesKey("paired_pc_addresses$end")
    val bleKey = stringPreferencesKey("paired_pc_ble_channel_key_sealed$end")
    val bleAddress = stringPreferencesKey("paired_pc_ble_address$end")
    val association = intPreferencesKey("paired_pc_association_id$end")
    val wake = stringPreferencesKey("paired_pc_wake_addresses$end")
    val phone = booleanPreferencesKey("paired_pc_is_phone$end")
    val sendCounter = longPreferencesKey("ble_next_send_counter$end")
    val receivedCounter = longPreferencesKey("ble_last_received_counter$end")

    val all =
        listOf(
            id,
            pairing,
            name,
            certificate,
            addresses,
            bleKey,
            bleAddress,
            association,
            wake,
            phone,
            sendCounter,
            receivedCounter,
        )

    companion object {
        /** The numbers of the paired PCs, in the order they were paired; missing before there could be two. */
        val NUMBERS = stringPreferencesKey("paired_pcs")
        val IN_USE = intPreferencesKey("paired_pc_in_use")
        val LAST_NUMBER = intPreferencesKey("paired_pc_last_number")
    }
}

internal fun Preferences.pairedPcs(): List<PairedPc> {
    val numbers = this[PcKeys.NUMBERS]?.split(SEPARATOR)?.mapNotNull { it.toIntOrNull() } ?: listOf(0)
    return numbers.mapNotNull(::pairedPc)
}

/** The chosen PC, else the first one: a PC that is stored is never out of reach. */
internal fun Preferences.pcInUse(): PairedPc? {
    val pcs = pairedPcs()
    return pcs.firstOrNull { it.number == this[PcKeys.IN_USE] } ?: pcs.firstOrNull()
}

internal fun Preferences.keysOf(pairing: String): PcKeys? =
    pairedPcs().firstOrNull { it.pairing == pairing }?.let { PcKeys(it.number) }

private fun Preferences.pairedPc(number: Int): PairedPc? {
    val keys = PcKeys(number)
    return PairedPc(
        id = this[keys.id] ?: return null,
        name = this[keys.name].orEmpty(),
        certificateSha256 = this[keys.certificate].orEmpty(),
        addresses = this[keys.addresses]?.split(SEPARATOR)?.filter { it.isNotEmpty() }.orEmpty(),
        bleAddress = this[keys.bleAddress].orEmpty(),
        associationId = this[keys.association] ?: 0,
        pairing = this[keys.pairing].orEmpty(),
        wakeAddresses =
            this[keys.wake]
                ?.split(SEPARATOR)
                ?.map { it.split(PART_SEPARATOR) }
                ?.filter { it.size == WAKE_PARTS }
                ?.map { (mac, address, broadcast) -> WakeAddress(mac, address, broadcast) }
                .orEmpty(),
        number = number,
        phone = this[keys.phone] ?: false,
    )
}
