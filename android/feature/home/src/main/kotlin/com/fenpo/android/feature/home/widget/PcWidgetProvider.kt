package com.fenpo.android.feature.home.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.Context
import android.content.Intent
import android.widget.Toast
import com.fenpo.android.core.connection.ConnectionStarter
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.clipboard.ClipboardSync
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.protocol.v1.Capability
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import javax.inject.Inject
import kotlin.time.Duration.Companion.seconds
import com.fenpo.android.core.connection.R as ConnectionR

/** The home screen widget; "Get clipboard" works right here, without any screen. */
@AndroidEntryPoint
class PcWidgetProvider : AppWidgetProvider() {
    @Inject lateinit var updater: PcWidgetUpdater

    @Inject lateinit var clipboardSync: ClipboardSync

    @Inject lateinit var messenger: PcMessenger

    @Inject lateinit var settingsRepository: SettingsRepository

    @Inject lateinit var connectionStarter: ConnectionStarter

    override fun onReceive(
        context: Context,
        intent: Intent,
    ) {
        super.onReceive(context, intent)
        if (intent.action == ACTION_GET_CLIPBOARD) finishing { getClipboard(context) }
    }

    override fun onUpdate(
        context: Context,
        manager: AppWidgetManager,
        ids: IntArray,
    ) = finishing { updater.update() }

    /** Keeps the process alive until [block] is done. */
    private fun finishing(block: suspend () -> Unit) {
        val result = goAsync()
        CoroutineScope(Dispatchers.Main).launch {
            try {
                block()
            } finally {
                result.finish()
            }
        }
    }

    /** The PC's clipboard arrives through [ClipboardSync], which says so in a notification. */
    private suspend fun getClipboard(context: Context) {
        val message =
            if (!settingsRepository.settings
                    .first()
                    .features.clipboardSharing
            ) {
                ConnectionR.string.clipboard_turned_off
            } else {
                if (!messenger.connected) {
                    connectionStarter.connectNow()
                    withTimeoutOrNull(CONNECT_WAIT) {
                        messenger.capabilities.first { Capability.CAPABILITY_CLIPBOARD in it }
                    }
                }
                when {
                    clipboardSync.requestFromPc() -> return
                    messenger.connected -> ConnectionR.string.pc_update_needed
                    else -> ConnectionR.string.pc_not_connected
                }
            }
        Toast.makeText(context.applicationContext, message, Toast.LENGTH_SHORT).show()
    }

    internal companion object {
        private const val ACTION_GET_CLIPBOARD = "com.fenpo.android.action.WIDGET_GET_CLIPBOARD"

        /** A broadcast has ten seconds. */
        private val CONNECT_WAIT = 7.seconds

        fun getClipboardIntent(context: Context): PendingIntent =
            PendingIntent.getBroadcast(
                context,
                0,
                Intent(context, PcWidgetProvider::class.java).setAction(ACTION_GET_CLIPBOARD),
                PendingIntent.FLAG_IMMUTABLE,
            )
    }
}
