package com.fenpo.android.core.connection.remote

import android.Manifest
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.R
import com.fenpo.protocol.v1.DialNumber
import com.fenpo.protocol.v1.Envelope
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import javax.inject.Inject
import javax.inject.Singleton
import com.fenpo.android.core.designsystem.R as DesignR

/**
 * "Call" on the PC (`DialNumber`): a notification with the number, and a tap opens the phone's
 * dialer with it. Fenpo never calls by itself, so it needs no permission for it.
 */
@Singleton
internal class DialRequests
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
    ) : PcFeature {
        override suspend fun run() {
            messenger.incoming.collect { envelope ->
                (envelope.body as? Envelope.Body.DialNumber)?.let { ask(it.value) }
            }
        }

        /** The last request counts: it takes the place of the one before. */
        private fun ask(request: DialNumber) {
            val number = DialableNumber.of(request.number) ?: return
            if (ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) !=
                PackageManager.PERMISSION_GRANTED
            ) {
                return
            }
            val manager = context.getSystemService(NotificationManager::class.java)
            manager.createNotificationChannel(
                NotificationChannel(
                    CHANNEL_ID,
                    context.getString(R.string.dial_channel_name),
                    NotificationManager.IMPORTANCE_HIGH,
                ),
            )
            val dial =
                PendingIntent.getActivity(
                    context,
                    0,
                    Intent(Intent.ACTION_DIAL, DialableNumber.uri(number)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
                    PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT,
                )
            val name = request.name.trim().take(MAX_NAME)
            val text =
                if (name.isEmpty()) {
                    context.getString(R.string.dial_tap)
                } else {
                    // The name is only what the PC says; this is what the dialer gets.
                    context.getString(R.string.dial_tap_number, number)
                }
            val notification =
                NotificationCompat
                    .Builder(context, CHANNEL_ID)
                    .setSmallIcon(DesignR.drawable.ic_notification)
                    .setContentTitle(context.getString(R.string.dial_title, name.ifEmpty { number }))
                    .setContentText(text)
                    .setPriority(NotificationCompat.PRIORITY_HIGH)
                    .setContentIntent(dial)
                    .setAutoCancel(true)
                    .build()
            manager.notify(NOTIFICATION_ID, notification)
        }

        internal companion object {
            const val CHANNEL_ID = "dial"
            const val NOTIFICATION_ID = 9
            private const val MAX_NAME = 60
        }
    }

/** A phone number from the PC, checked before it gets near the dialer. */
internal object DialableNumber {
    private const val MAX = 32
    private const val DIGITS = "0123456789"
    private const val SIGNS = "+*#"

    /** Dashes and brackets people write in numbers; spaces come on top. */
    private const val PUNCTUATION = "-()[]\u2010\u2011\u2012\u2013\u2014"

    /** @return [text] without spaces, dashes and brackets, or `null` when the rest is not a number. */
    fun of(text: String): String? =
        text
            .filterNot { it.isWhitespace() || it in PUNCTUATION }
            .takeIf { number ->
                number.length <= MAX && number.any { it in DIGITS } && number.all { it in DIGITS || it in SIGNS }
            }

    /** Encodes `#`, which would otherwise end the address. */
    fun uri(number: String): Uri = Uri.fromParts("tel", number, null)
}

@Module
@InstallIn(SingletonComponent::class)
internal abstract class DialModule {
    @Binds
    @IntoSet
    abstract fun feature(requests: DialRequests): PcFeature
}
