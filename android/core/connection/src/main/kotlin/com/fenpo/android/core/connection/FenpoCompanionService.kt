package com.fenpo.android.core.connection

import android.companion.AssociationInfo
import android.companion.CompanionDeviceService
import android.companion.DevicePresenceEvent
import android.util.Log
import androidx.annotation.RequiresApi

/**
 * Bound by the system while the associated PC is in range (docs/ANDROID.md §1). Fenpo does not need
 * to be running: the system starts it here when the PC's advertisement appears, and the
 * association allows starting the foreground connection service from the background.
 *
 * "Disappeared" only means that Android did not hear the advertisement for a while; the connection
 * goes on ([ConnectionPolicy]).
 */
class FenpoCompanionService : CompanionDeviceService() {
    // Android 16+; the system calls this instead of onDeviceAppeared there.
    @RequiresApi(ANDROID_16)
    override fun onDevicePresenceEvent(event: DevicePresenceEvent) {
        Log.i(TAG, "Presence event ${event.event} for association ${event.associationId}")
        when (event.event) {
            DevicePresenceEvent.EVENT_BLE_APPEARED, DevicePresenceEvent.EVENT_BT_CONNECTED -> {
                onPresence(ConnectionEvent.PC_APPEARED, event.associationId)
            }

            DevicePresenceEvent.EVENT_BLE_DISAPPEARED -> {
                onPresence(ConnectionEvent.PC_DISAPPEARED, event.associationId)
            }

            DevicePresenceEvent.EVENT_ASSOCIATION_REMOVED -> {
                connectionStarter(this).associationRemoved(event.associationId)
            }
        }
    }

    // Android 13–15.
    @RequiresApi(ANDROID_13)
    @Deprecated("Replaced by onDevicePresenceEvent on Android 16")
    override fun onDeviceAppeared(associationInfo: AssociationInfo) {
        Log.i(TAG, "PC appeared: association ${associationInfo.id}")
        onPresence(ConnectionEvent.PC_APPEARED, associationInfo.id, associationInfo.deviceMacAddress?.toString())
    }

    @RequiresApi(ANDROID_13)
    @Deprecated("Replaced by onDevicePresenceEvent on Android 16")
    override fun onDeviceDisappeared(associationInfo: AssociationInfo) {
        Log.i(TAG, "PC disappeared: association ${associationInfo.id}")
        onPresence(ConnectionEvent.PC_DISAPPEARED, associationInfo.id, associationInfo.deviceMacAddress?.toString())
    }

    // Android 12.
    @Deprecated("Replaced by the AssociationInfo overload on Android 13")
    override fun onDeviceAppeared(address: String) {
        Log.i(TAG, "PC appeared at $address")
        onPresence(ConnectionEvent.PC_APPEARED, address = address)
    }

    @Deprecated("Replaced by the AssociationInfo overload on Android 13")
    override fun onDeviceDisappeared(address: String) {
        Log.i(TAG, "PC disappeared at $address")
        onPresence(ConnectionEvent.PC_DISAPPEARED, address = address)
    }

    private fun onPresence(
        event: ConnectionEvent,
        associationId: Int = 0,
        address: String? = null,
    ) = connectionStarter(this).onPresence(event, associationId, address)

    private companion object {
        const val TAG = "FenpoPresence"
        const val ANDROID_13 = 33
        const val ANDROID_16 = 36
    }
}
