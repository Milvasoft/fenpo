package com.fenpo.android.core.connection.host

import android.app.Activity
import android.app.Application
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.os.Bundle
import android.os.IBinder
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.R
import com.fenpo.android.core.data.host.HostRepository
import dagger.hilt.android.AndroidEntryPoint
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CoroutineExceptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import javax.inject.Inject
import javax.inject.Singleton
import com.fenpo.android.core.designsystem.R as DesignR

/**
 * Keeps [PhoneHost] listening while the user lets other phones use this one: a `connectedDevice` foreground
 * service whose notification says who is connected and turns it off.
 */
@AndroidEntryPoint
class PhoneHostService : Service() {
    @Inject lateinit var host: PhoneHost

    @Inject internal lateinit var files: GuestFiles

    @Inject lateinit var repository: HostRepository

    private val scope =
        CoroutineScope(
            SupervisorJob() + Dispatchers.Main.immediate +
                CoroutineExceptionHandler { _, e ->
                    Log.e(TAG, "Hosting failed", e)
                    stopSelf()
                },
        )
    private var running: Job? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(
        intent: Intent?,
        flags: Int,
        startId: Int,
    ): Int {
        when (intent?.action) {
            ACTION_CANCEL_TRANSFER -> intent.getStringExtra(EXTRA_TRANSFER_ID)?.let(files::cancel)
            ACTION_OFF -> scope.launch { repository.setOn(false) }
        }
        if (running != null) return START_STICKY
        if (intent?.action != null) {
            // A button of a notification that outlived this service.
            stopSelf(startId)
            return START_NOT_STICKY
        }
        try {
            startForeground(NOTIFICATION_ID, notification(null), ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE)
        } catch (e: IllegalStateException) {
            // ForegroundServiceStartNotAllowedException; Fenpo coming to the front starts it again.
            Log.w(TAG, "Android refused the foreground service: ${e.message}")
            stopSelf()
            return START_NOT_STICKY
        }
        running =
            scope.launch {
                launch { follow() }
                val listening = launch(Dispatchers.Default) { host.run() }
                repository.settings.map { it.on }.first { !it }
                listening.cancel()
                stopForeground(STOP_FOREGROUND_REMOVE)
                stopSelf()
            }
        return START_STICKY
    }

    private suspend fun follow() {
        combine(host.state, repository.settings) { state, settings ->
            settings.guests.filter { it.certificateSha256 in state.connected }.joinToString { it.name }
        }.distinctUntilChanged().collect { names ->
            getSystemService(NotificationManager::class.java)
                .notify(NOTIFICATION_ID, notification(names.ifEmpty { null }))
        }
    }

    private fun notification(connected: String?): Notification {
        val manager = getSystemService(NotificationManager::class.java)
        manager.createNotificationChannel(
            NotificationChannel(CHANNEL_ID, getString(R.string.host_channel_name), NotificationManager.IMPORTANCE_LOW),
        )
        val off =
            PendingIntent.getService(
                this,
                0,
                Intent(this, PhoneHostService::class.java).setAction(ACTION_OFF),
                PendingIntent.FLAG_IMMUTABLE,
            )
        val open =
            packageManager.getLaunchIntentForPackage(packageName)?.let {
                PendingIntent.getActivity(this, NOTIFICATION_ID, it, PendingIntent.FLAG_IMMUTABLE)
            }
        return NotificationCompat
            .Builder(this, CHANNEL_ID)
            .setSmallIcon(DesignR.drawable.ic_notification)
            .setContentTitle(getString(R.string.host_title))
            .setContentText(
                connected?.let { getString(R.string.host_connected, it) } ?: getString(R.string.host_waiting),
            ).setContentIntent(open)
            .setOngoing(true)
            .setSilent(true)
            .setCategory(NotificationCompat.CATEGORY_SERVICE)
            .addAction(0, getString(R.string.host_turn_off), off)
            .build()
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }

    internal companion object {
        private const val TAG = "FenpoHost"
        private const val CHANNEL_ID = "host"
        private const val NOTIFICATION_ID = 18
        private const val ACTION_OFF = "com.fenpo.android.action.HOST_OFF"
        private const val ACTION_CANCEL_TRANSFER = "com.fenpo.android.action.CANCEL_GUEST_TRANSFER"
        private const val EXTRA_TRANSFER_ID = "transfer_id"

        fun cancelTransfer(
            context: Context,
            id: String,
        ): PendingIntent =
            PendingIntent.getService(
                context,
                id.hashCode(),
                Intent(context, PhoneHostService::class.java)
                    .setAction(ACTION_CANCEL_TRANSFER)
                    .putExtra(EXTRA_TRANSFER_ID, id),
                PendingIntent.FLAG_IMMUTABLE,
            )
    }
}

/** Starts [PhoneHostService] whenever it should run and Android allows it. */
@Singleton
class PhoneHostStarter
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val repository: HostRepository,
    ) {
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

        /** Looks after it whenever a Fenpo screen comes to the front, and when the user turns it on. */
        fun watch(application: Application) {
            application.registerActivityLifecycleCallbacks(Screens())
        }

        fun start() {
            scope.launch {
                if (!repository.settings.first().on) return@launch
                try {
                    ContextCompat.startForegroundService(context, Intent(context, PhoneHostService::class.java))
                } catch (e: IllegalStateException) {
                    Log.w("FenpoHost", "Not started now: ${e.message}")
                }
            }
        }

        private inner class Screens : Application.ActivityLifecycleCallbacks {
            override fun onActivityStarted(activity: Activity) = start()

            override fun onActivityCreated(
                activity: Activity,
                savedInstanceState: Bundle?,
            ) = Unit

            override fun onActivityResumed(activity: Activity) = Unit

            override fun onActivityPaused(activity: Activity) = Unit

            override fun onActivityStopped(activity: Activity) = Unit

            override fun onActivitySaveInstanceState(
                activity: Activity,
                outState: Bundle,
            ) = Unit

            override fun onActivityDestroyed(activity: Activity) = Unit
        }
    }

/** Listens again after the phone restarted or Fenpo was updated. */
@AndroidEntryPoint
class PhoneHostReceiver : BroadcastReceiver() {
    @Inject lateinit var starter: PhoneHostStarter

    override fun onReceive(
        context: Context,
        intent: Intent,
    ) {
        if (intent.action == Intent.ACTION_BOOT_COMPLETED || intent.action == Intent.ACTION_MY_PACKAGE_REPLACED) {
            starter.start()
        }
    }
}
