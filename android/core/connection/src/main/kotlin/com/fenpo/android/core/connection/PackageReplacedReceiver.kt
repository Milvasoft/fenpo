package com.fenpo.android.core.connection

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent

/**
 * After an app update Android kills the process, and the companion device service only wakes
 * Fenpo again when the PC's presence changes. Restart the connection service right away instead
 * (device test, 16 October: three minutes without a connection after reinstalling).
 */
class PackageReplacedReceiver : BroadcastReceiver() {
    override fun onReceive(
        context: Context,
        intent: Intent,
    ) {
        if (intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) handle(context, ConnectionEvent.UPDATED)
    }
}
