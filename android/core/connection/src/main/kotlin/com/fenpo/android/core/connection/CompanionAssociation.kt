package com.fenpo.android.core.connection

import android.annotation.SuppressLint
import android.app.Activity
import android.bluetooth.le.ScanFilter
import android.bluetooth.le.ScanResult
import android.companion.AssociationInfo
import android.companion.AssociationRequest
import android.companion.BluetoothLeDeviceFilter
import android.companion.CompanionDeviceManager
import android.companion.ObservingDevicePresenceRequest
import android.content.Context
import android.content.Intent
import android.content.IntentSender
import android.os.Build
import android.os.ParcelUuid
import android.util.Log
import androidx.annotation.RequiresApi
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.android.core.transport.ble.FenpoBleUuids
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.withTimeoutOrNull
import java.util.regex.Pattern
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TimeSource

/** Result of [CompanionAssociation.associate]. */
sealed interface AssociationOutcome {
    /**
     * The user picked the PC.
     *
     * @property associationId CDM association id; 0 on Android 12, which has none.
     * @property address The PC's Bluetooth address as CDM saw it.
     */
    data class Associated(
        val associationId: Int,
        val address: String,
    ) : AssociationOutcome

    /** The user cancelled, or no Fenpo PC was found ([nothingFound]); [reason] is for logs. */
    data class Failed(
        val reason: String,
        val nothingFound: Boolean = false,
    ) : AssociationOutcome
}

/**
 * Registers the PC with CompanionDeviceManager (docs/ANDROID.md §1): profile-less, single-device
 * BLE association filtered by the fixed Fenpo service UUID and the PC's name. Every Fenpo PC
 * advertises the same service, so with two PCs in a house the service alone picked whichever came
 * first (device report from the iPhone, 18 October); the PC's Bluetooth name is its computer
 * name, which its QR code carries too, sometimes cut ([PcName]). The association lets Fenpo start its
 * connection service from the background, exempts it from battery optimization and wakes it when
 * the PC comes into range.
 *
 * Android 13+ reports the result through a callback with an [AssociationInfo]; Android 12 only
 * through the dialog's activity result, so the screen must pass that to [onDialogResult].
 */
@Singleton
class CompanionAssociation
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
    ) {
        private val manager: CompanionDeviceManager = context.getSystemService(CompanionDeviceManager::class.java)

        /** The searches whose dialog is open, oldest first: every dialog brings one activity result. */
        private val dialogs = ArrayDeque<Search>()

        /** The PC whose dialog the user closed after a long search; the next one looks for any Fenpo PC. */
        private var notFound: String? = null

        /** The search that may still open a dialog. */
        private var latest: Search? = null

        /**
         * Shows the system dialog (through [launch]) and waits for the user's choice. When no PC with
         * a matching name is found, searches once more for any Fenpo PC: the PC may have been renamed.
         * The dialog names what it found, and the channel's key and `Hello` tell a wrong PC later.
         * Some systems (Android 17 on a Lenovo tablet) search without an end; then the user closes the
         * dialog and the next attempt is the one for any Fenpo PC.
         *
         * @param activity The visible activity. Android 12 requires the manager to come from an
         *   Activity context (it casts it); it is only held while the dialog is open.
         * @param launch Starts the dialog's IntentSender with an activity result launcher whose
         *   result goes to [onDialogResult].
         */
        suspend fun associate(
            activity: Activity,
            pcName: String,
            launch: (IntentSender) -> Unit,
        ): AssociationOutcome {
            dialogs.clear()
            if (pcName.isNotBlank() && pcName != notFound) {
                val start = TimeSource.Monotonic.markNow()
                val outcome = search(activity, PcName.pattern(pcName), launch)
                if (outcome !is AssociationOutcome.Failed) return outcome
                if (!outcome.nothingFound) {
                    if (start.elapsedNow() >= LONG_SEARCH) notFound = pcName
                    return outcome
                }
                Log.i(TAG, "No PC with this name, searching for any Fenpo PC")
            }
            notFound = null
            return search(activity, null, launch)
        }

        private suspend fun search(
            activity: Activity,
            name: Pattern?,
            launch: (IntentSender) -> Unit,
        ): AssociationOutcome {
            val filter =
                BluetoothLeDeviceFilter
                    .Builder()
                    .setScanFilter(ScanFilter.Builder().setServiceUuid(ParcelUuid(FenpoBleUuids.SERVICE)).build())
            if (name != null) filter.setNamePattern(name)
            val request =
                AssociationRequest
                    .Builder()
                    .addDeviceFilter(filter.build())
                    .setSingleDevice(true)
                    .build()
            val activityManager = activity.getSystemService(CompanionDeviceManager::class.java)
            val search = Search(launch)
            latest = search
            try {
                if (Build.VERSION.SDK_INT >= ANDROID_13) {
                    // The system's dialog searches itself and closes with "discovery timeout".
                    activityManager.associate(request, context.mainExecutor, search)
                } else {
                    @Suppress("DEPRECATION")
                    activityManager.associate(request, search, null)
                    if (withTimeoutOrNull(SEARCH_LIMIT) { search.answered.await() } == null) {
                        return AssociationOutcome.Failed("Nothing found", nothingFound = true)
                    }
                }
                return search.outcome.await()
            } finally {
                latest = null
            }
        }

        /** Passes the dialog's activity result; required on Android 12, harmless on 13+. */
        fun onDialogResult(
            resultCode: Int,
            data: Intent?,
        ) {
            val search = dialogs.removeFirstOrNull() ?: return
            if (resultCode != Activity.RESULT_OK) {
                val nothingFound = resultCode == RESULT_DISCOVERY_TIMEOUT
                return search.finish(AssociationOutcome.Failed("Dialog closed ($resultCode)", nothingFound))
            }
            if (Build.VERSION.SDK_INT >= ANDROID_13) return // onAssociationCreated delivers the result.
            @Suppress("DEPRECATION")
            val scan = data?.getParcelableExtra<ScanResult>(CompanionDeviceManager.EXTRA_DEVICE)
            val address = scan?.device?.address?.uppercase()
            Log.i(TAG, "Associated (Android 12) at $address")
            search.finish(
                if (address == null) {
                    AssociationOutcome.Failed("No device in result")
                } else {
                    AssociationOutcome.Associated(0, address)
                },
            )
        }

        /** One request to the system; a late answer to an earlier one cannot end the next. */
        private inner class Search(
            private val launch: (IntentSender) -> Unit,
        ) : CompanionDeviceManager.Callback() {
            val outcome = CompletableDeferred<AssociationOutcome>()

            /** Android 12: the system found a PC or gave up. */
            val answered = CompletableDeferred<Unit>()

            fun finish(result: AssociationOutcome) {
                outcome.complete(result)
                answered.complete(Unit)
            }

            private fun showDialog(intentSender: IntentSender) {
                // Not after the time limit or a closed screen.
                if (this !== latest) return
                dialogs.addLast(this)
                launch(intentSender)
            }

            // Android 13+.
            override fun onAssociationPending(intentSender: IntentSender) = showDialog(intentSender)

            // Android 12.
            @Deprecated("Replaced by onAssociationPending on Android 13")
            override fun onDeviceFound(intentSender: IntentSender) {
                if (Build.VERSION.SDK_INT < ANDROID_13 && answered.complete(Unit)) showDialog(intentSender)
            }

            @RequiresApi(ANDROID_13)
            override fun onAssociationCreated(associationInfo: AssociationInfo) {
                val address = associationInfo.deviceMacAddress?.toString()?.uppercase()
                Log.i(TAG, "Associated ${associationInfo.id} at $address")
                finish(
                    if (address == null) {
                        AssociationOutcome.Failed("No address")
                    } else {
                        AssociationOutcome.Associated(associationInfo.id, address)
                    },
                )
            }

            override fun onFailure(error: CharSequence?) {
                Log.w(TAG, "Association failed: $error")
                val reason = error?.toString().orEmpty()
                finish(AssociationOutcome.Failed(reason, nothingFound = reason == DISCOVERY_TIMEOUT))
            }
        }

        /** Wakes Fenpo through [FenpoCompanionService] when the PC appears or disappears. */
        @SuppressLint("MissingPermission")
        fun observePresence(
            associationId: Int,
            address: String,
        ) {
            if (Build.VERSION.SDK_INT >= ANDROID_16) {
                manager.startObservingDevicePresence(
                    ObservingDevicePresenceRequest.Builder().setAssociationId(associationId).build(),
                )
            } else {
                @Suppress("DEPRECATION")
                manager.startObservingDevicePresence(address)
            }
        }

        /** Removes this app's associations that none of [pcs] uses. */
        fun forgetAllBut(pcs: List<PairedPc>) {
            if (Build.VERSION.SDK_INT >= ANDROID_13) {
                manager.myAssociations
                    .filterNot { isUsed(pcs, it.id, it.deviceMacAddress?.toString()) }
                    .forEach { manager.disassociate(it.id) }
            } else {
                @Suppress("DEPRECATION")
                manager.associations
                    .filterNot { isUsed(pcs, 0, it) }
                    .forEach { manager.disassociate(it) }
            }
        }

        /** The PCs this app is associated with, for logs: `id@address` on 13+, the address on 12. */
        fun associations(): List<String> =
            if (Build.VERSION.SDK_INT >= ANDROID_13) {
                manager.myAssociations.map { "${it.id}@${it.deviceMacAddress}" }
            } else {
                @Suppress("DEPRECATION")
                manager.associations
            }

        private companion object {
            const val TAG = "FenpoCdm"
            const val ANDROID_13 = 33
            const val ANDROID_16 = 36

            // CompanionDeviceManager.RESULT_DISCOVERY_TIMEOUT and the reason that comes with it (Android 13+).
            const val RESULT_DISCOVERY_TIMEOUT = 2
            const val DISCOVERY_TIMEOUT = "discovery_timeout"
            val SEARCH_LIMIT = 15.seconds

            /** A dialog open this long found nothing. */
            val LONG_SEARCH = 15.seconds
        }
    }

/**
 * Whether one of [pcs] uses this association. Android 12 has no ids; a PC from then is known by its address,
 * also after the phone got a newer Android.
 */
internal fun isUsed(
    pcs: List<PairedPc>,
    associationId: Int,
    address: String?,
): Boolean =
    pcs.any {
        if (it.associationId != 0 && associationId != 0) {
            it.associationId == associationId
        } else {
            it.bleAddress.isNotEmpty() && it.bleAddress.equals(address, ignoreCase = true)
        }
    }
