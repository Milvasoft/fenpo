package com.fenpo.android.core.connection

import android.app.Activity
import android.bluetooth.BluetoothManager
import android.content.Context
import android.content.Intent
import android.content.IntentSender
import android.util.Log
import com.fenpo.android.core.ble.GattConnection
import com.fenpo.android.core.data.pc.PairedPcRepository
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton

/**
 * The Bluetooth half of pairing, after the Wi‑Fi half stored the PC: companion device
 * association (step "Bu bilgisayarı tanı"), then a first GATT connection whose encrypted CCCD
 * write makes Android bond with the PC (step "Bluetooth eşleşmesi"), then presence observation. The
 * running connection adds the Bluetooth path once the address is stored. Also undoes all of it.
 */
@Singleton
class PcLinkSetup
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val association: CompanionAssociation,
        private val pairedPcRepository: PairedPcRepository,
        private val starter: ConnectionStarter,
    ) {
        /** Whether Bluetooth is turned on; the system's dialog finds nothing without it. */
        val bluetoothOn: Boolean
            get() = context.getSystemService(BluetoothManager::class.java).adapter?.isEnabled == true

        /** Shows the system dialog through [launch]; [bondAndActivate] stores the chosen PC's address. */
        suspend fun associate(
            activity: Activity,
            launch: (IntentSender) -> Unit,
        ): AssociationOutcome {
            val pc = pairedPcRepository.pairedPc.first()
            return association.associate(activity, pc?.name.orEmpty(), launch)
        }

        /** Passes the companion dialog's activity result (needed on Android 12). */
        fun onDialogResult(
            resultCode: Int,
            data: Intent?,
        ) = association.onDialogResult(resultCode, data)

        /**
         * Connects once in the foreground so Android bonds with the PC (its pairing dialog appears
         * the first time), then stores the address, so the connection takes over.
         *
         * @return `true` when the Fenpo service answered with notifications on.
         */
        suspend fun bondAndActivate(
            associationId: Int,
            address: String,
        ): Boolean {
            if (!bond(address)) return false
            // Stored only now: before, the connection would reach for the PC next to this first attempt.
            pairedPcRepository.saveBleLink(associationId, address)
            // Earlier attempts and earlier pairings leave outdated associations behind.
            val paired = pairedPcRepository.pcs.first()
            attempt("drop old associations") { association.forgetAllBut(paired) }
            attempt("observe the PC's presence") { association.observePresence(associationId, address) }
            starter.pairingChanged()
            return true
        }

        /**
         * Forgets the PC with [id] on this phone: ends the links and removes the keys and the association.
         * The PC's side and Android's Bluetooth pairing are left to the user.
         */
        suspend fun forget(id: String) =
            withContext(NonCancellable) {
                if (pairedPcRepository.pairedPc.first()?.id == id) {
                    starter.changePc { pairedPcRepository.remove(id) }
                } else {
                    pairedPcRepository.remove(id)
                }
                val left = pairedPcRepository.pcs.first()
                attempt("remove the association") { association.forgetAllBut(left) }
            }

        private suspend fun bond(address: String): Boolean {
            val device = context.getSystemService(BluetoothManager::class.java).adapter.getRemoteDevice(address)
            val gatt = GattConnection(context, device)
            return try {
                gatt.connect(autoConnect = false)
                true
            } catch (e: Exception) {
                // GATT timeouts are cancellations too; only a closed screen ends this.
                currentCoroutineContext().ensureActive()
                Log.w(TAG, "First BLE connection failed: ${e.message}")
                false
            } finally {
                gatt.close()
            }
        }

        private fun attempt(
            what: String,
            action: () -> Unit,
        ) {
            runCatching(action).onFailure { Log.w(TAG, "Could not $what: ${it.message}") }
        }

        private companion object {
            const val TAG = "FenpoLinkSetup"
        }
    }
