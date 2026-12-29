package com.fenpo.android.core.connection.transfer

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.core.net.toUri
import androidx.lifecycle.lifecycleScope
import com.fenpo.android.core.connection.R
import com.fenpo.android.core.data.transfer.TransferHistory
import com.fenpo.android.core.data.transfer.TransferOutcome
import com.fenpo.android.core.data.transfer.TransferRecord
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import javax.inject.Inject

/** "Get file" on the widget: opens the last file that came from the PC. The activity itself shows nothing. */
@AndroidEntryPoint
class LastFileActivity : ComponentActivity() {
    @Inject lateinit var history: TransferHistory

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        lifecycleScope.launch {
            val problem =
                when (val uri = lastFile(history.records.first())?.uri?.toUri()) {
                    null -> {
                        R.string.last_file_none
                    }

                    else -> {
                        try {
                            contentResolver.openFileDescriptor(uri, "r")?.close()
                            startActivity(
                                Intent(Intent.ACTION_VIEW)
                                    .setDataAndType(uri, contentResolver.getType(uri))
                                    .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION),
                            )
                            0
                        } catch (_: ActivityNotFoundException) {
                            R.string.last_file_no_app
                        } catch (_: Exception) {
                            // Deleted or moved since.
                            R.string.last_file_gone
                        }
                    }
                }
            if (problem != 0) Toast.makeText(applicationContext, problem, Toast.LENGTH_SHORT).show()
            finish()
        }
    }

    companion object {
        fun intent(context: Context): Intent =
            Intent(context, LastFileActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)

        internal fun lastFile(records: List<TransferRecord>): TransferRecord? =
            records
                .filter { it.incoming && it.outcome == TransferOutcome.COMPLETED && it.uri != null }
                .maxByOrNull { it.at }
    }
}
