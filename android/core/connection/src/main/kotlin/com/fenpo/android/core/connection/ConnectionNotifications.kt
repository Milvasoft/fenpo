package com.fenpo.android.core.connection

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import androidx.annotation.StringRes
import androidx.core.app.NotificationCompat
import com.fenpo.android.core.connection.clipboard.ClipboardSendActivity
import com.fenpo.android.core.designsystem.R as DesignR

/** The connection's notifications: the persistent one of [ConnectionService] and "pair again". */
internal object ConnectionNotifications {
    const val PERSISTENT_ID = 1
    private const val REPAIR_ID = 10
    private const val AWAY_ID = 8
    private const val CHANNEL_ID = "connection"
    private const val AWAY_CHANNEL_ID = "away"

    /** What the persistent notification says: the open paths, else why there is none. */
    @StringRes
    fun text(snapshot: ConnectionSnapshot): Int {
        val bluetooth = snapshot.bluetooth == LinkState.CONNECTED
        val wifi = snapshot.wifi == LinkState.CONNECTED
        return when {
            bluetooth && wifi -> {
                when (snapshot.wifiKind) {
                    LinkKind.WIFI -> R.string.connection_connected_both
                    LinkKind.VPN -> R.string.connection_connected_both_vpn
                    LinkKind.USB -> R.string.connection_connected_both_usb
                    LinkKind.HOTSPOT -> R.string.connection_connected_both_hotspot
                }
            }

            bluetooth -> {
                R.string.connection_connected_bluetooth
            }

            wifi -> {
                when (snapshot.wifiKind) {
                    LinkKind.WIFI -> R.string.connection_connected_wifi
                    LinkKind.VPN -> R.string.connection_connected_vpn
                    LinkKind.USB -> R.string.connection_connected_usb
                    LinkKind.HOTSPOT -> R.string.connection_connected_hotspot
                }
            }

            snapshot.problem == ConnectionProblem.NOT_PAIRED -> {
                R.string.connection_not_paired
            }

            snapshot.problem == ConnectionProblem.BOND_LOST -> {
                R.string.connection_bond_lost
            }

            snapshot.problem == ConnectionProblem.NO_ANSWER -> {
                R.string.connection_no_answer
            }

            snapshot.quiet -> {
                R.string.connection_waiting
            }

            else -> {
                R.string.connection_connecting
            }
        }
    }

    /** The persistent notification, which the design turns into something useful. */
    fun persistent(
        context: Context,
        pcName: String,
        @StringRes text: Int,
        connected: Boolean,
    ): Notification {
        createChannel(context)
        val builder =
            NotificationCompat
                .Builder(context, CHANNEL_ID)
                .setSmallIcon(DesignR.drawable.ic_notification)
                .setContentTitle(pcName.ifEmpty { null })
                .setContentText(context.getString(text))
                .setContentIntent(openApp(context, 0))
                .setOngoing(true)
                .setSilent(true)
                .setCategory(NotificationCompat.CATEGORY_SERVICE)
        // The two shortcuts from the design ("Bildirimler ve Hızlı Ayarlar"), only while connected.
        if (connected) {
            val clipboard =
                PendingIntent.getActivity(
                    context,
                    1,
                    ClipboardSendActivity.intent(context),
                    PendingIntent.FLAG_IMMUTABLE,
                )
            builder
                .addAction(0, context.getString(R.string.connection_action_send_clipboard), clipboard)
                .addAction(
                    0,
                    context.getString(R.string.connection_action_lock_pc),
                    ConnectionService.lockPcIntent(context),
                )
        }
        return builder.build()
    }

    /**
     * The Bluetooth address Fenpo keeps leads to a PC that answers with another identity: another
     * Fenpo PC in the house. Wi-Fi keeps working; pairing again fixes Bluetooth.
     */
    fun askToPairAgain(
        context: Context,
        pcName: String,
    ) {
        createChannel(context)
        val text = context.getString(R.string.connection_wrong_pc_text, pcName)
        val notification =
            NotificationCompat
                .Builder(context, CHANNEL_ID)
                .setSmallIcon(DesignR.drawable.ic_notification)
                .setContentTitle(context.getString(R.string.connection_wrong_pc_title))
                .setContentText(text)
                .setStyle(NotificationCompat.BigTextStyle().bigText(text))
                .setContentIntent(openApp(context, REPAIR_ID))
                .setAutoCancel(true)
                .build()
        context.getSystemService(NotificationManager::class.java).notify(REPAIR_ID, notification)
    }

    /** "Tell me when the PC is gone": [DisconnectAlert]. */
    fun tellAway(
        context: Context,
        pcName: String,
        minutes: Int,
    ) {
        val manager = context.getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(
                AWAY_CHANNEL_ID,
                context.getString(R.string.away_channel_name),
                NotificationManager.IMPORTANCE_DEFAULT,
            ),
        )
        val text = context.resources.getQuantityString(R.plurals.away_text, minutes, minutes)
        manager.notify(
            AWAY_ID,
            NotificationCompat
                .Builder(context, AWAY_CHANNEL_ID)
                .setSmallIcon(DesignR.drawable.ic_notification)
                .setContentTitle(context.getString(R.string.away_title, pcName))
                .setContentText(text)
                .setContentIntent(openApp(context, AWAY_ID))
                .setAutoCancel(true)
                .build(),
        )
    }

    fun cancelAway(context: Context) = context.getSystemService(NotificationManager::class.java).cancel(AWAY_ID)

    private fun openApp(
        context: Context,
        requestCode: Int,
    ): PendingIntent? =
        context.packageManager.getLaunchIntentForPackage(context.packageName)?.let {
            PendingIntent.getActivity(context, requestCode, it, PendingIntent.FLAG_IMMUTABLE)
        }

    private fun createChannel(context: Context) {
        val channel =
            NotificationChannel(
                CHANNEL_ID,
                context.getString(R.string.connection_channel_name),
                NotificationManager.IMPORTANCE_LOW,
            ).apply { description = context.getString(R.string.connection_channel_description) }
        context.getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
    }
}
