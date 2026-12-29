package com.fenpo.android.core.connection

import android.Manifest
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.content.pm.ServiceInfo
import android.os.IBinder
import android.util.Log
import android.widget.Toast
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.remote.RingPlayer
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.LockPc
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineExceptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import javax.inject.Inject

/**
 * Keeps [PcConnection] alive while a PC is paired (docs/ANDROID.md §2): a `connectedDevice`
 * foreground service with the persistent notification. [ConnectionStarter] decides when it starts;
 * it stops only when the PC is forgotten or its association is removed, not when the PC is away.
 */
@AndroidEntryPoint
class ConnectionService : Service() {
    @Inject lateinit var connection: PcConnection

    @Inject lateinit var pairedPcRepository: PairedPcRepository

    @Inject lateinit var status: ConnectionStatus

    @Inject lateinit var messenger: PcMessenger

    @Inject lateinit var ringPlayer: RingPlayer

    @Inject lateinit var transferManager: TransferManager

    private val scope =
        CoroutineScope(
            SupervisorJob() + Dispatchers.Main.immediate +
                CoroutineExceptionHandler { _, e -> Log.w(TAG, "Service task failed: ${e.message}") },
        )
    private var notificationJob: Job? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(
        intent: Intent?,
        flags: Int,
        startId: Int,
    ): Int {
        when (intent?.action) {
            ACTION_STOP_RING -> {
                ringPlayer.stop()
                return afterAction(startId)
            }

            ACTION_CANCEL_TRANSFER -> {
                intent.getStringExtra(EXTRA_TRANSFER_ID)?.let(transferManager::cancel)
                return afterAction(startId)
            }

            ACTION_PAUSE_TRANSFER, ACTION_CONTINUE_TRANSFER -> {
                val paused = intent.action == ACTION_PAUSE_TRANSFER
                intent.getStringExtra(EXTRA_TRANSFER_ID)?.let { transferManager.pause(it, paused) }
                return afterAction(startId)
            }

            ACTION_LOCK_PC -> {
                scope.launch { lockPc() }
                if (inForeground) return START_STICKY
            }
        }
        if (!inForeground && !goToForeground()) {
            stopSelf()
            return START_NOT_STICKY
        }
        connection.start(nearbyAllowed = true)
        if (notificationJob?.isActive != true) notificationJob = scope.launch { followConnection() }
        return START_STICKY
    }

    /** Without the "Nearby devices" permission the links run without this service, but its buttons still work. */
    private fun afterAction(startId: Int): Int {
        if (inForeground) return START_STICKY
        stopSelf(startId)
        return START_NOT_STICKY
    }

    /**
     * @return `false` when Android refuses, e.g. after it restarted the killed service in the
     *   background. The next event (the app opens, the PC appears) starts it again.
     */
    private fun goToForeground(): Boolean {
        if (!mayStart(this)) {
            Log.w(TAG, "BLUETOOTH_CONNECT missing, not starting")
            return false
        }
        return try {
            startForeground(
                ConnectionNotifications.PERSISTENT_ID,
                ConnectionNotifications.persistent(this, "", R.string.connection_connecting, connected = false),
                ServiceInfo.FOREGROUND_SERVICE_TYPE_CONNECTED_DEVICE,
            )
            inForeground = true
            true
        } catch (e: IllegalStateException) {
            // ForegroundServiceStartNotAllowedException.
            Log.w(TAG, "Android refused the foreground service: ${e.message}")
            false
        } catch (e: SecurityException) {
            Log.w(TAG, "Android refused the connectedDevice type: ${e.message}")
            false
        }
    }

    /** The persistent notification follows the open paths; the service ends with the pairing. */
    private suspend fun followConnection() {
        val names = pairedPcRepository.pairedPc.map { it?.name }.distinctUntilChanged()
        val states = status.snapshot.map { ConnectionNotifications.text(it) to it.connected }.distinctUntilChanged()
        combine(names, states, ::Pair).collect { (name, state) ->
            if (name == null) {
                Log.i(TAG, "No paired PC, stopping")
                stopSelf()
            } else {
                val (text, connected) = state
                getSystemService(NotificationManager::class.java).notify(
                    ConnectionNotifications.PERSISTENT_ID,
                    ConnectionNotifications.persistent(this, name, text, connected),
                )
            }
        }
    }

    override fun onDestroy() {
        scope.cancel()
        if (inForeground) {
            inForeground = false
            connection.stop()
            stopForeground(STOP_FOREGROUND_REMOVE)
        }
        super.onDestroy()
    }

    private suspend fun lockPc() {
        val sent = messenger.send(Envelope.Body.LockPc(LockPc()), Capability.CAPABILITY_LOCK_PC)
        Log.i(TAG, "Lock PC: ${if (sent) "sent" else "not sent"}")
        val message =
            when {
                sent -> R.string.lock_pc_sent
                messenger.connected -> R.string.pc_update_needed
                else -> R.string.pc_not_connected
            }
        Toast.makeText(this, message, Toast.LENGTH_SHORT).show()
    }

    companion object {
        private const val TAG = "FenpoConnection"
        private const val ACTION_STOP_RING = "com.fenpo.android.action.STOP_RING"
        private const val ACTION_LOCK_PC = "com.fenpo.android.action.LOCK_PC"
        private const val ACTION_CANCEL_TRANSFER = "com.fenpo.android.action.CANCEL_TRANSFER"
        private const val ACTION_PAUSE_TRANSFER = "com.fenpo.android.action.PAUSE_TRANSFER"
        private const val ACTION_CONTINUE_TRANSFER = "com.fenpo.android.action.CONTINUE_TRANSFER"
        private const val EXTRA_TRANSFER_ID = "transfer_id"

        /** Whether the service runs in the foreground in this process. */
        internal var inForeground = false
            private set

        /** The connectedDevice type needs BLUETOOTH_CONNECT at the moment of startForeground. */
        internal fun mayStart(context: Context): Boolean =
            ContextCompat.checkSelfPermission(context, Manifest.permission.BLUETOOTH_CONNECT) ==
                PackageManager.PERMISSION_GRANTED

        /**
         * Starts or keeps the connection service.
         *
         * @return `false` when Android does not allow it now. Asked before the start: a service started
         *   for the foreground that does not get there brings the app down.
         */
        fun start(context: Context): Boolean {
            if (!mayStart(context)) return false
            return try {
                ContextCompat.startForegroundService(context, Intent(context, ConnectionService::class.java))
                true
            } catch (e: IllegalStateException) {
                // ForegroundServiceStartNotAllowedException: in the background without an exemption.
                Log.w(TAG, "The connection service may not start now: ${e.message}")
                false
            } catch (e: SecurityException) {
                Log.w(TAG, "The connection service may not start: ${e.message}")
                false
            }
        }

        fun stop(context: Context) {
            context.stopService(Intent(context, ConnectionService::class.java))
        }

        internal fun stopRingIntent(context: Context): PendingIntent = actionIntent(context, ACTION_STOP_RING)

        internal fun lockPcIntent(context: Context): PendingIntent = actionIntent(context, ACTION_LOCK_PC)

        internal fun cancelTransferIntent(
            context: Context,
            transferId: String,
        ): PendingIntent = transferIntent(context, transferId, ACTION_CANCEL_TRANSFER)

        internal fun pauseTransferIntent(
            context: Context,
            transferId: String,
            paused: Boolean,
        ): PendingIntent =
            transferIntent(context, transferId, if (paused) ACTION_PAUSE_TRANSFER else ACTION_CONTINUE_TRANSFER)

        private fun transferIntent(
            context: Context,
            transferId: String,
            action: String,
        ): PendingIntent =
            PendingIntent.getService(
                context,
                transferId.hashCode(),
                Intent(context, ConnectionService::class.java)
                    .setAction(action)
                    .putExtra(EXTRA_TRANSFER_ID, transferId),
                PendingIntent.FLAG_IMMUTABLE,
            )

        private fun actionIntent(
            context: Context,
            action: String,
        ): PendingIntent =
            PendingIntent.getService(
                context,
                action.hashCode(),
                Intent(context, ConnectionService::class.java).setAction(action),
                PendingIntent.FLAG_IMMUTABLE,
            )
    }
}
