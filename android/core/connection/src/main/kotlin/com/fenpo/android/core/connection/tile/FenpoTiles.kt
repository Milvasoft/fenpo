package com.fenpo.android.core.connection.tile

import android.annotation.SuppressLint
import android.app.PendingIntent
import android.content.Intent
import android.os.Build
import android.service.quicksettings.Tile
import android.service.quicksettings.TileService
import android.util.Log
import android.widget.Toast
import androidx.core.net.toUri
import com.fenpo.android.core.connection.ConnectionStarter
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.R
import com.fenpo.android.core.connection.clipboard.ClipboardSendActivity
import com.fenpo.android.core.connection.openitem.PcPageAnswer
import com.fenpo.android.core.connection.openitem.PcPages
import com.fenpo.android.core.connection.transfer.SendFileActivity
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.LockPc
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import javax.inject.Inject

/** Shared tile behaviour: active while the PC is connected, also when that changes while the panel is open. */
abstract class FenpoTileService : TileService() {
    @Inject lateinit var messenger: PcMessenger

    protected val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    private var listening: Job? = null

    /** The line below the label; "Fenpo" in the design. */
    protected open fun subtitle(connected: Boolean): String = getString(R.string.tile_subtitle)

    override fun onStartListening() {
        super.onStartListening()
        listening =
            scope.launch {
                messenger.sessions.map { it.isNotEmpty() }.distinctUntilChanged().collect { connected ->
                    qsTile?.apply {
                        state = if (connected) Tile.STATE_ACTIVE else Tile.STATE_INACTIVE
                        subtitle = subtitle(connected)
                        updateTile()
                    }
                }
            }
    }

    override fun onStopListening() {
        listening?.cancel()
        super.onStopListening()
    }

    @SuppressLint("StartActivityAndCollapseDeprecated")
    protected fun open(intent: Intent) {
        if (Build.VERSION.SDK_INT >= ANDROID_14) {
            startActivityAndCollapse(PendingIntent.getActivity(this, 0, intent, PendingIntent.FLAG_IMMUTABLE))
        } else {
            @Suppress("DEPRECATION")
            startActivityAndCollapse(intent)
        }
    }

    override fun onDestroy() {
        scope.cancel()
        super.onDestroy()
    }

    private companion object {
        const val ANDROID_14 = 34
    }
}

/** "Send clipboard": opens [ClipboardSendActivity], the only way to read the clipboard. */
@AndroidEntryPoint
class ClipboardTileService : FenpoTileService() {
    override fun onClick() = open(ClipboardSendActivity.intent(this))
}

/** "Send file": Android's file picker, then the PC ([SendFileActivity]). */
@AndroidEntryPoint
class SendFileTileService : FenpoTileService() {
    override fun onClick() = open(SendFileActivity.intent(this))
}

/** "PC connection": connects now, or disconnects until the user connects again. */
@AndroidEntryPoint
class ConnectTileService : FenpoTileService() {
    @Inject lateinit var connectionStarter: ConnectionStarter

    override fun subtitle(connected: Boolean): String =
        getString(if (connected) R.string.tile_connected else R.string.tile_not_connected)

    override fun onClick() {
        if (messenger.connected) {
            connectionStarter.disconnect()
        } else {
            connectionStarter.connectNow()
            qsTile?.apply {
                subtitle = getString(R.string.connection_connecting)
                updateTile()
            }
        }
    }
}

/** "Page on the PC": opens the page that is open there, or says why not. */
@AndroidEntryPoint
class PcPageTileService : FenpoTileService() {
    @Inject lateinit var pcPages: PcPages

    override fun onClick() {
        // What is open on the PC is not shown over a locked screen.
        if (isLocked) unlockAndRun(::go) else go()
    }

    private fun go() {
        scope.launch {
            val message =
                when (val answer = pcPages.ask()) {
                    is PcPageAnswer.Found -> {
                        open(
                            Intent(Intent.ACTION_VIEW, answer.page.url.toUri()).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK),
                        )
                        return@launch
                    }

                    PcPageAnswer.Nothing -> {
                        R.string.pc_page_nothing
                    }

                    PcPageAnswer.Private -> {
                        R.string.pc_page_private
                    }

                    PcPageAnswer.NotAsked -> {
                        if (messenger.wifiOpen) R.string.pc_page_not_offered else R.string.pc_not_connected
                    }
                }
            Toast.makeText(applicationContext, message, Toast.LENGTH_SHORT).show()
        }
    }
}

/** "Lock PC": sends `LockPc` on the best open path. */
@AndroidEntryPoint
class LockPcTileService : FenpoTileService() {
    override fun onClick() {
        scope.launch {
            val sent = messenger.send(Envelope.Body.LockPc(LockPc()), Capability.CAPABILITY_LOCK_PC)
            Log.i("FenpoConnection", "Lock PC from the tile: ${if (sent) "sent" else "not sent"}")
            val message =
                when {
                    sent -> R.string.lock_pc_sent
                    messenger.connected -> R.string.pc_update_needed
                    else -> R.string.pc_not_connected
                }
            Toast.makeText(applicationContext, message, Toast.LENGTH_SHORT).show()
        }
    }
}
