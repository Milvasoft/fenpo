package com.fenpo.android.core.media

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import androidx.core.app.NotificationCompat
import com.fenpo.android.core.designsystem.R as DesignR

/** The notifications of the microphone: "the PC hears you" with mute and stop, and "tap to speak". */
internal object PhoneMicNotifications {
    const val LISTENING_ID = 16
    private const val ASK_ID = 17
    private const val CHANNEL_ID = "phone_mic"
    private const val ASK_CHANNEL_ID = "phone_mic_ask"

    fun listening(
        context: Context,
        muted: Boolean,
        inCall: Boolean,
    ): Notification {
        channel(context, CHANNEL_ID, R.string.phone_mic_channel, NotificationManager.IMPORTANCE_LOW)
        val title =
            when {
                inCall -> R.string.phone_mic_in_call
                muted -> R.string.phone_mic_muted
                else -> R.string.phone_mic_on
            }
        val flags = PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
        val mute = PendingIntent.getService(context, 3, PhoneMicService.muteIntent(context, !muted), flags)
        val stop = PendingIntent.getService(context, 4, PhoneMicService.stopIntent(context), flags)
        val open =
            context.packageManager.getLaunchIntentForPackage(context.packageName)?.let {
                PendingIntent.getActivity(context, 5, it, flags)
            }
        return NotificationCompat
            .Builder(context, CHANNEL_ID)
            .setSmallIcon(DesignR.drawable.ic_mic)
            .setContentTitle(context.getString(title))
            .setContentText(context.getString(R.string.phone_mic_on_text))
            // Nothing private in it, and muting has to work on the lock screen.
            .setVisibility(NotificationCompat.VISIBILITY_PUBLIC)
            .setForegroundServiceBehavior(NotificationCompat.FOREGROUND_SERVICE_IMMEDIATE)
            .setContentIntent(open)
            .setOngoing(true)
            .setSilent(true)
            .addAction(0, context.getString(if (muted) R.string.phone_mic_unmute else R.string.phone_mic_mute), mute)
            .addAction(0, context.getString(R.string.phone_mic_stop), stop)
            .build()
    }

    /** @return `false` when it would not be seen. */
    fun ask(context: Context): Boolean {
        val manager = context.getSystemService(NotificationManager::class.java)
        channel(context, ASK_CHANNEL_ID, R.string.phone_mic_ask_channel, NotificationManager.IMPORTANCE_HIGH)
        if (!manager.areNotificationsEnabled() ||
            manager.getNotificationChannel(ASK_CHANNEL_ID)?.importance == NotificationManager.IMPORTANCE_NONE
        ) {
            return false
        }
        // An activity and not the service: Android lets only what the user sees turn the microphone on.
        val speak =
            PendingIntent.getActivity(
                context,
                6,
                PhoneMicActivity.intent(context),
                PendingIntent.FLAG_IMMUTABLE,
            )
        val dismissed =
            PendingIntent.getBroadcast(
                context,
                7,
                PhoneMicDismissReceiver.intent(context),
                PendingIntent.FLAG_IMMUTABLE,
            )
        val text = context.getString(R.string.phone_mic_ask_text)
        val notification =
            NotificationCompat
                .Builder(context, ASK_CHANNEL_ID)
                .setSmallIcon(DesignR.drawable.ic_mic)
                .setContentTitle(context.getString(R.string.phone_mic_ask))
                .setContentText(text)
                .setStyle(NotificationCompat.BigTextStyle().bigText(text))
                .setPriority(NotificationCompat.PRIORITY_HIGH)
                .setContentIntent(speak)
                .setDeleteIntent(dismissed)
                .setAutoCancel(true)
                .build()
        manager.notify(ASK_ID, notification)
        return true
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
}
