package com.fenpo.android.feature.mirror.host

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionConfig
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.util.Log
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import androidx.core.content.IntentCompat
import com.fenpo.android.feature.mirror.R
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.launch
import javax.inject.Inject
import com.fenpo.android.core.designsystem.R as DesignR

/** Holds Android's capture for [SharedScreen]: a `mediaProjection` foreground service from the consent on. */
@AndroidEntryPoint
class SharedScreenService : Service() {
    @Inject internal lateinit var screen: SharedScreen

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var projection: MediaProjection? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(
        intent: Intent?,
        flags: Int,
        startId: Int,
    ): Int {
        if (intent?.action == ACTION_STOP) {
            projection?.stop() ?: stopSelf()
            return START_NOT_STICKY
        }
        if (projection != null || intent == null) return START_NOT_STICKY
        // Android 14: in the foreground with this type before the projection is taken.
        startForeground(NOTIFICATION_ID, notification(null), ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION)
        val data = IntentCompat.getParcelableExtra(intent, EXTRA_DATA, Intent::class.java)
        val granted =
            data?.let {
                getSystemService(MediaProjectionManager::class.java)
                    .getMediaProjection(intent.getIntExtra(EXTRA_RESULT, 0), it)
            }
        if (granted == null) {
            stopSelf()
            return START_NOT_STICKY
        }
        projection = granted
        granted.registerCallback(
            object : MediaProjection.Callback() {
                override fun onStop() {
                    Log.i("FenpoHost", "The capture ended")
                    projection = null
                    screen.detach()
                    stopSelf()
                }
            },
            Handler(Looper.getMainLooper()),
        )
        screen.attach(granted)
        scope.launch {
            screen.watcher.collect {
                getSystemService(NotificationManager::class.java).notify(NOTIFICATION_ID, notification(it))
            }
        }
        return START_NOT_STICKY
    }

    override fun onDestroy() {
        scope.cancel()
        screen.detach()
        projection?.stop()
        super.onDestroy()
    }

    private fun notification(watcher: String?): Notification {
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(
                CHANNEL_ID,
                getString(R.string.mirror_live_channel_name),
                NotificationManager.IMPORTANCE_LOW,
            ),
        )
        val stop =
            PendingIntent.getService(
                this,
                0,
                Intent(this, SharedScreenService::class.java).setAction(ACTION_STOP),
                PendingIntent.FLAG_IMMUTABLE,
            )
        return NotificationCompat
            .Builder(this, CHANNEL_ID)
            .setSmallIcon(DesignR.drawable.ic_notification)
            .setContentTitle(
                watcher?.let { getString(R.string.shared_screen_watched, it) }
                    ?: getString(R.string.shared_screen_ready_title),
            ).setContentText(getString(R.string.shared_screen_ready_text))
            .setOngoing(true)
            .setSilent(true)
            .addAction(0, getString(R.string.mirror_stop), stop)
            .build()
    }

    internal companion object {
        private const val CHANNEL_ID = "mirror_live"
        private const val NOTIFICATION_ID = 20
        private const val ACTION_STOP = "com.fenpo.android.action.STOP_SHARED_SCREEN"
        private const val EXTRA_RESULT = "result"
        private const val EXTRA_DATA = "data"

        fun start(
            context: Context,
            resultCode: Int,
            data: Intent,
        ) = ContextCompat.startForegroundService(
            context,
            Intent(context, SharedScreenService::class.java)
                .putExtra(EXTRA_RESULT, resultCode)
                .putExtra(EXTRA_DATA, data),
        )
    }
}

/** Invisible step to Android's own question about capturing the screen; the answer is the user's alone. */
@AndroidEntryPoint
class SharedScreenActivity : ComponentActivity() {
    private val capture =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            val data = result.data
            if (result.resultCode == RESULT_OK && data != null) {
                SharedScreenService.start(this, result.resultCode, data)
            }
            finish()
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState != null) return
        val manager = getSystemService(MediaProjectionManager::class.java)
        capture.launch(
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                // Not the choice of one app: the whole phone is to be used.
                manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
            } else {
                manager.createScreenCaptureIntent()
            },
        )
    }

    companion object {
        fun intent(context: Context): Intent =
            Intent(context, SharedScreenActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}
