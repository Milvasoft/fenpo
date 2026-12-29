package com.fenpo.android.core.connection.transfer

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.os.BundleCompat
import androidx.lifecycle.lifecycleScope
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.R
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.withTimeoutOrNull
import javax.inject.Inject
import kotlin.time.Duration.Companion.seconds

/**
 * "Send file" from the Quick Settings tile and the widget: Android's file picker right away, then
 * the chosen files go to the PC. The activity itself shows nothing.
 */
@AndroidEntryPoint
class SendFileActivity : ComponentActivity() {
    @Inject lateinit var transferManager: TransferManager

    @Inject lateinit var messenger: PcMessenger

    /** What the user picked, until it is on its way: Android may build the activity again while it waits. */
    private var picked: ArrayList<Uri>? = null

    private val picker =
        registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { uris ->
            if (uris.isEmpty()) finish() else send(ArrayList(uris))
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val before = savedInstanceState?.let { BundleCompat.getParcelableArrayList(it, PICKED, Uri::class.java) }
        when {
            before != null -> send(before)

            // Otherwise the picker is still open.
            savedInstanceState == null -> picker.launch(arrayOf("*/*"))
        }
    }

    override fun onSaveInstanceState(outState: Bundle) {
        super.onSaveInstanceState(outState)
        picked?.let { outState.putParcelableArrayList(PICKED, it) }
    }

    private fun send(uris: ArrayList<Uri>) {
        picked = uris
        lifecycleScope.launch {
            // Opened from the widget, Fenpo may have started a moment ago.
            withTimeoutOrNull(CONNECT_WAIT) { messenger.sessions.first { LinkPath.WIFI in it } }
            val message =
                when (transferManager.send(uris)) {
                    SendResult.STARTED -> R.string.send_file_started
                    SendResult.NOTHING_TO_SEND -> R.string.send_file_unreadable
                    SendResult.NEEDS_WIFI -> R.string.send_file_needs_wifi
                    SendResult.UNSUPPORTED -> R.string.pc_update_needed
                    SendResult.NOT_CONNECTED -> R.string.pc_not_connected
                }
            picked = null
            Toast.makeText(applicationContext, message, Toast.LENGTH_SHORT).show()
            finish()
        }
    }

    companion object {
        private const val PICKED = "picked"
        private val CONNECT_WAIT = 8.seconds

        fun intent(context: Context): Intent =
            Intent(context, SendFileActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}
