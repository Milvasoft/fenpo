package com.fenpo.android.core.connection

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/**
 * Connects after the phone restarted: the companion device service wakes Fenpo only when it notices
 * the PC over Bluetooth, which may take long or not happen with a PC on Wi-Fi only. Android lets
 * `BOOT_COMPLETED` start a `connectedDevice` service (docs/ANDROID.md §2).
 */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(
        context: Context,
        intent: Intent,
    ) {
        if (intent.action == Intent.ACTION_BOOT_COMPLETED) handle(context, ConnectionEvent.BOOTED)
    }
}
