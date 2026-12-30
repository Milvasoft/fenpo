package com.fenpo.android.core.connection.notifications

import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.Intent
import android.util.Log
import androidx.core.app.NotificationCompat
import com.fenpo.android.core.connection.R
import com.fenpo.android.core.designsystem.R as DesignR

/**
 * A reply typed on the PC that its app did not take, because the notification was gone by then. The
 * phone keeps it in a notification: "Copy", and a tap opens the app to paste it.
 */
internal object UnsentReply {
    private const val CHANNEL_ID = "replies"
    private const val TAG = "unsent_reply"

    fun show(
        context: Context,
        key: String,
        reply: String,
    ) {
        val manager = context.getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_ID,
                context.getString(R.string.unsent_reply_channel),
                NotificationManager.IMPORTANCE_DEFAULT,
            ),
        )
        val id = (key + reply).hashCode()
        val copy =
            PendingIntent.getBroadcast(
                context,
                id,
                Intent(context, CopyReplyReceiver::class.java)
                    .putExtra(CopyReplyReceiver.EXTRA_REPLY, reply)
                    .putExtra(CopyReplyReceiver.EXTRA_ID, id),
                PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
            )
        val app =
            appOf(key)?.let(context.packageManager::getLaunchIntentForPackage)?.let {
                PendingIntent.getActivity(context, id, it, PendingIntent.FLAG_IMMUTABLE)
            }
        val notification =
            NotificationCompat
                .Builder(context, CHANNEL_ID)
                .setSmallIcon(DesignR.drawable.ic_notification)
                .setContentTitle(context.getString(R.string.unsent_reply_title))
                .setContentText(reply)
                .setStyle(NotificationCompat.BigTextStyle().bigText(reply))
                .setVisibility(NotificationCompat.VISIBILITY_PRIVATE)
                .setAutoCancel(true)
                .setContentIntent(app)
                .addAction(0, context.getString(R.string.unsent_reply_copy), copy)
                .build()
        try {
            manager.notify(TAG, id, notification)
        } catch (e: SecurityException) {
            Log.w(TAG, "No notification for an unsent reply: ${e.message}")
        }
    }

    fun cancel(
        context: Context,
        id: Int,
    ) = context.getSystemService(NotificationManager::class.java).cancel(TAG, id)

    /** The package in a `StatusBarNotification` key, "user|package|id|tag|uid". */
    fun appOf(key: String): String? = key.split('|').getOrNull(1)?.takeIf { it.isNotEmpty() }
}

/** "Copy" on the notification of an unsent reply. */
internal class CopyReplyReceiver : BroadcastReceiver() {
    override fun onReceive(
        context: Context,
        intent: Intent,
    ) {
        val reply = intent.getStringExtra(EXTRA_REPLY) ?: return
        context
            .getSystemService(ClipboardManager::class.java)
            .setPrimaryClip(ClipData.newPlainText(context.getString(R.string.unsent_reply_title), reply))
        UnsentReply.cancel(context, intent.getIntExtra(EXTRA_ID, 0))
    }

    companion object {
        const val EXTRA_REPLY = "reply"
        const val EXTRA_ID = "id"
    }
}
