package com.fenpo.android.core.media

import android.Manifest
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.pm.PackageManager
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.fenpo.android.core.designsystem.R as DesignR

/** The two notifications of the PC's sound: "it plays here" with a stop button, and "tap to hear it". */
internal object PcSoundNotifications {
    const val PLAYING_ID = 12
    private const val ASK_ID = 13
    private const val CHANNEL_ID = "pc_sound"
    private const val ASK_CHANNEL_ID = "pc_sound_ask"

    fun playing(context: Context): Notification {
        channel(context, CHANNEL_ID, R.string.pc_sound_channel, NotificationManager.IMPORTANCE_LOW)
        val stop =
            PendingIntent.getService(context, 1, PcSoundService.stopIntent(context), PendingIntent.FLAG_IMMUTABLE)
        return NotificationCompat
            .Builder(context, CHANNEL_ID)
            .setSmallIcon(DesignR.drawable.ic_notification)
            .setContentTitle(context.getString(R.string.pc_sound_playing))
            .setContentText(context.getString(R.string.pc_sound_playing_text))
            // Nothing private in it, and stopping has to work on the lock screen.
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setCategory(NotificationCompat.CATEGORY_TRANSPORT)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .setOngoing(true)
            .setSilent(true)
            .addAction(0, context.getString(R.string.pc_sound_stop), stop)
            .build()
    }

    fun ask(context: Context) {
        if (ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) !=
            PackageManager.PERMISSION_GRANTED
        ) {
            return
        }
        channel(context, ASK_CHANNEL_ID, R.string.pc_sound_ask_channel, NotificationManager.IMPORTANCE_HIGH)
        val play =
            PendingIntent.getForegroundService(
                context,
                2,
                PcSoundService.playIntent(context, null),
                PendingIntent.FLAG_IMMUTABLE,
            )
        val notification =
            NotificationCompat
                .Builder(context, ASK_CHANNEL_ID)
                .setSmallIcon(DesignR.drawable.ic_notification)
                .setContentTitle(context.getString(R.string.pc_sound_ask))
                .setContentText(context.getString(R.string.pc_sound_ask_text))
                .setContentIntent(play)
                .setAutoCancel(true)
                .setTimeoutAfter(ASK_MS)
                .build()
        context.getSystemService(NotificationManager::class.java).notify(ASK_ID, notification)
    }

    fun forgetAsking(context: Context) {
        context.getSystemService(NotificationManager::class.java).cancel(ASK_ID)
    }

    private fun channel(
        context: Context,
        id: String,
        name: Int,
        importance: Int,
    ) {
        context
            .getSystemService(NotificationManager::class.java)
            .createNotificationChannel(NotificationChannel(id, context.getString(name), importance))
    }

    private const val ASK_MS = 60_000L
}
