package com.fenpo.android.core.connection

import com.fenpo.android.core.data.pc.BleSecrets
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.pc.WakeAddress
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.map

/** The paired PC in memory; set [pairedPc] to pair one. */
class FakePairedPc : PairedPcRepository {
    override val pairedPc = MutableStateFlow<PairedPc?>(null)
    override val pcs = pairedPc.map { listOfNotNull(it) }

    override suspend fun use(id: String) = Unit

    override suspend fun save(
        pc: PairedPc,
        bleChannelKey: ByteArray,
    ) {
        pairedPc.value = pc
    }

    override suspend fun saveBleLink(
        associationId: Int,
        address: String,
    ) = Unit

    override suspend fun saveAddresses(
        pairing: String,
        addresses: List<String>,
    ) = Unit

    override suspend fun saveWakeAddresses(
        pairing: String,
        addresses: List<WakeAddress>,
    ) = Unit

    override suspend fun saveName(
        pairing: String,
        name: String,
    ) {
        pairedPc.value = pairedPc.value?.copy(name = name)
    }

    override suspend fun bleSecrets(pairing: String): BleSecrets? = null

    override suspend fun saveBleSendCounter(
        pairing: String,
        nextSend: Long,
    ) = Unit

    override suspend fun saveBleReceivedCounter(
        pairing: String,
        lastReceived: Long,
    ) = Unit

    override suspend fun remove(id: String) {
        pairedPc.value = null
    }
}
