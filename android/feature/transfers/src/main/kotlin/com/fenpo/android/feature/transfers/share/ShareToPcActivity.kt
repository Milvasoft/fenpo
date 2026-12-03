package com.fenpo.android.feature.transfers.share

import android.content.ContentResolver
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.util.Log
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextOverflow
import androidx.core.content.IntentCompat
import androidx.lifecycle.lifecycleScope
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.remote.WebLink
import com.fenpo.android.core.connection.transfer.SendResult
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.data.settings.ThemeMode
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import com.fenpo.android.feature.transfers.R
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.ClipboardItem
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.OpenUrl
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import java.time.Instant
import java.util.UUID
import javax.inject.Inject
import com.fenpo.android.core.connection.R as ConnectionR

/**
 * The two Fenpo targets in the share sheet (design: "Paylaşım menüsü"), as two aliases of this
 * activity: "Send to PC" sends shared files, or puts shared text on the PC's clipboard; "Open on
 * PC" opens a shared link in the PC's browser.
 *
 * Only content:// files from other apps are accepted. Text and links are not sent until the user
 * confirms what will go to the PC, because any app can start these targets. Nothing else is shown;
 * the result is a short message and the sheet closes.
 */
@AndroidEntryPoint
class ShareToPcActivity : ComponentActivity() {
    @Inject lateinit var messenger: PcMessenger

    @Inject lateinit var transferManager: TransferManager

    @Inject lateinit var settingsRepository: SettingsRepository

    private var answered = false

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val open = intent.component?.className?.endsWith(OPEN_ALIAS) == true
        val sharedUris = sharedFiles(intent)
        if (!open && sharedUris.isNotEmpty()) {
            val files = sharedUris.filter { isPcShareable(it.scheme, it.authority, packageName) }
            lifecycleScope.launch {
                val message = if (files.isEmpty()) R.string.share_nothing else sendFiles(files)
                finishWith(message, files.size)
            }
            return
        }

        val text = intent.takeIf { it.action == Intent.ACTION_SEND }?.getStringExtra(Intent.EXTRA_TEXT)
        val target: String? =
            if (open) text?.let(WebLink::firstIn) else text?.takeIf { it.isNotBlank() }
        if (target == null) {
            finishWith(if (open) R.string.share_no_link else R.string.share_nothing, 0)
            return
        }
        setContent {
            val mode by settingsRepository.settings.map { it.themeMode }.collectAsState(ThemeMode.SYSTEM)
            val dark =
                when (mode) {
                    ThemeMode.LIGHT -> false
                    ThemeMode.DARK -> true
                    ThemeMode.SYSTEM -> isSystemInDarkTheme()
                }
            FenpoTheme(darkTheme = dark) {
                ConfirmShareDialog(
                    open = open,
                    preview = target.take(PREVIEW_CHARS),
                    onConfirm = { confirm(open, target) },
                    onCancel = ::finish,
                )
            }
        }
    }

    private fun confirm(
        open: Boolean,
        target: String,
    ) {
        if (answered) return
        answered = true
        lifecycleScope.launch {
            val message = if (open) openOnPc(target) else sendToPc(target)
            finishWith(message, 0)
        }
    }

    private fun finishWith(
        message: Int,
        files: Int,
    ) {
        Log.i(TAG, "Share finished ($files file(s)): ${resources.getResourceEntryName(message)}")
        Toast.makeText(applicationContext, message, Toast.LENGTH_SHORT).show()
        finish()
    }

    private suspend fun openOnPc(url: String): Int =
        when {
            messenger.send(
                Envelope.Body.OpenUrl(OpenUrl(url = url)),
                Capability.CAPABILITY_OPEN_URL,
            ) -> R.string.share_opened

            messenger.connected -> ConnectionR.string.pc_update_needed

            else -> ConnectionR.string.pc_not_connected
        }

    private suspend fun sendFiles(files: List<Uri>): Int =
        when (transferManager.send(files)) {
            SendResult.STARTED -> R.string.share_sending
            SendResult.NOTHING_TO_SEND -> R.string.share_nothing
            SendResult.NEEDS_WIFI -> R.string.share_needs_wifi
            SendResult.UNSUPPORTED -> ConnectionR.string.pc_update_needed
            SendResult.NOT_CONNECTED -> ConnectionR.string.pc_not_connected
        }

    private fun sharedFiles(intent: Intent): List<Uri> =
        when (intent.action) {
            Intent.ACTION_SEND -> {
                listOfNotNull(IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java))
            }

            Intent.ACTION_SEND_MULTIPLE -> {
                IntentCompat.getParcelableArrayListExtra(intent, Intent.EXTRA_STREAM, Uri::class.java).orEmpty()
            }

            else -> {
                emptyList()
            }
        }

    private suspend fun sendToPc(text: String): Int {
        val item =
            ClipboardItem(
                item_id = UUID.randomUUID().toString(),
                created_at = Instant.now(),
                content = ClipboardItem.Content.Text(text),
            )
        return when {
            messenger.send(Envelope.Body.Clipboard(item), Capability.CAPABILITY_CLIPBOARD) -> R.string.share_sent_text
            messenger.connected -> ConnectionR.string.pc_update_needed
            else -> ConnectionR.string.pc_not_connected
        }
    }

    companion object {
        private const val OPEN_ALIAS = ".OpenOnPc"
        private const val TAG = "FenpoShare"
        private const val PREVIEW_CHARS = 500

        /**
         * Whether a shared file may be sent to the PC: only content:// URIs from other apps. file://
         * is refused (it would read Fenpo's own private files), and so is any authority of Fenpo's own
         * providers (the app's package name and "package.*").
         */
        internal fun isPcShareable(
            scheme: String?,
            authority: String?,
            ownPackage: String,
        ): Boolean {
            if (scheme != ContentResolver.SCHEME_CONTENT || authority.isNullOrEmpty()) return false
            return authority != ownPackage && !authority.startsWith("$ownPackage.")
        }
    }
}

/** The confirmation for text or a link: what will be sent and where, with one action to continue. */
@Composable
private fun ConfirmShareDialog(
    open: Boolean,
    preview: String,
    onConfirm: () -> Unit,
    onCancel: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onCancel,
        title = {
            Text(stringResource(if (open) R.string.share_confirm_open_title else R.string.share_confirm_send_title))
        },
        text = {
            Text(preview, maxLines = 6, overflow = TextOverflow.Ellipsis)
        },
        confirmButton = {
            TextButton(onClick = onConfirm) {
                Text(stringResource(if (open) R.string.share_confirm_open_action else R.string.share_confirm_send_action))
            }
        },
        dismissButton = {
            TextButton(onClick = onCancel) { Text(stringResource(R.string.share_confirm_cancel)) }
        },
    )
}
