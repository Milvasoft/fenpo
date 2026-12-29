package com.fenpo.android.feature.camera.capture

import android.app.ActivityManager
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import androidx.core.app.NotificationCompat
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.capture.CaptureRequests
import com.fenpo.android.core.connection.capture.PendingCapture
import com.fenpo.android.feature.camera.R
import com.fenpo.protocol.v1.CaptureKind
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.AndroidEntryPoint
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import javax.inject.Inject
import javax.inject.Singleton
import com.fenpo.android.core.designsystem.R as DesignR

/**
 * Asks the user for what the PC wants (capture.proto): with a notification, because Android opens no
 * screen from the background, or with the camera at once while Fenpo is on the screen.
 */
@Singleton
class CaptureNotifier
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val requests: CaptureRequests,
    ) : PcFeature {
        private val manager = context.getSystemService(NotificationManager::class.java)

        /** Whether one of Fenpo's screens is in front; replaced in tests. */
        internal var inFront: () -> Boolean = {
            val state = ActivityManager.RunningAppProcessInfo()
            ActivityManager.getMyMemoryState(state)
            state.importance == ActivityManager.RunningAppProcessInfo.IMPORTANCE_FOREGROUND
        }

        override suspend fun run() {
            try {
                requests.pending.collect { pending ->
                    if (pending == null || pending.opened) manager.cancel(NOTIFICATION_ID) else ask(pending)
                }
            } finally {
                manager.cancel(NOTIFICATION_ID)
            }
        }

        private suspend fun ask(capture: PendingCapture) {
            val intent = CaptureActivity.intent(context, capture)
            if (inFront()) {
                context.startActivity(intent)
                return
            }
            manager.createNotificationChannel(
                NotificationChannel(
                    CHANNEL_ID,
                    context.getString(R.string.capture_channel_name),
                    NotificationManager.IMPORTANCE_HIGH,
                ),
            )
            // Nothing would show, and the PC would wait for nobody.
            if (!manager.areNotificationsEnabled() ||
                manager.getNotificationChannel(CHANNEL_ID)?.importance == NotificationManager.IMPORTANCE_NONE
            ) {
                requests.fail(capture.id)
                return
            }
            val flags = PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT
            val open = PendingIntent.getActivity(context, 0, intent, flags)
            val dismissed =
                PendingIntent.getBroadcast(
                    context,
                    0,
                    CaptureDismissReceiver.intent(context, capture.id),
                    flags,
                )
            val document = capture.kind == CaptureKind.CAPTURE_KIND_DOCUMENT
            val title = if (document) R.string.capture_ask_document else R.string.capture_ask_photo
            manager.notify(
                NOTIFICATION_ID,
                NotificationCompat
                    .Builder(context, CHANNEL_ID)
                    .setSmallIcon(DesignR.drawable.ic_notification)
                    .setContentTitle(context.getString(title))
                    .setContentText(context.getString(R.string.capture_ask_text))
                    .setPriority(NotificationCompat.PRIORITY_HIGH)
                    .setContentIntent(open)
                    .setDeleteIntent(dismissed)
                    .setAutoCancel(true)
                    .build(),
            )
        }

        internal companion object {
            const val CHANNEL_ID = "capture"
            const val NOTIFICATION_ID = 11
        }
    }

/** The user swiped the question away: the PC need not wait. */
@AndroidEntryPoint
class CaptureDismissReceiver : BroadcastReceiver() {
    @Inject lateinit var requests: CaptureRequests

    override fun onReceive(
        context: Context,
        intent: Intent,
    ) {
        val id = intent.getStringExtra(CaptureViewModel.EXTRA_ID) ?: return
        val result = goAsync()
        CoroutineScope(Dispatchers.Default).launch {
            try {
                requests.refuse(id)
            } finally {
                result.finish()
            }
        }
    }

    internal companion object {
        fun intent(
            context: Context,
            id: String,
        ): Intent = Intent(context, CaptureDismissReceiver::class.java).putExtra(CaptureViewModel.EXTRA_ID, id)
    }
}

@Module
@InstallIn(SingletonComponent::class)
internal abstract class CaptureNotifierModule {
    @Binds
    @IntoSet
    abstract fun feature(notifier: CaptureNotifier): PcFeature
}
