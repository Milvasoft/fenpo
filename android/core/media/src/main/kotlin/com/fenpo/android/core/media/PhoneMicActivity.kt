package com.fenpo.android.core.media

import android.Manifest
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Bundle
import android.os.SystemClock
import android.provider.Settings
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.ui.res.stringResource
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.android.core.data.settings.ThemeMode
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.flow.map
import javax.inject.Inject

/**
 * The step between "use the phone's microphone" and the microphone: it says what it is for before
 * Android asks, and being on the screen is what lets [PhoneMicService] begin at all.
 */
@AndroidEntryPoint
class PhoneMicActivity : ComponentActivity() {
    @Inject lateinit var mic: PhoneMic

    @Inject lateinit var settings: SettingsRepository

    private var askedAt = 0L

    private val permission =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            if (granted) begin() else denied()
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (mic.mayListen) {
            begin()
            return
        }
        val themeMode = settings.settings.map { it.themeMode }
        setContent {
            val mode by themeMode.collectAsState(ThemeMode.SYSTEM)
            val dark = if (mode == ThemeMode.SYSTEM) isSystemInDarkTheme() else mode == ThemeMode.DARK
            FenpoTheme(darkTheme = dark) {
                MicPermissionDialog(
                    onAccept = {
                        askedAt = SystemClock.elapsedRealtime()
                        permission.launch(Manifest.permission.RECORD_AUDIO)
                    },
                    onDecline = {
                        mic.refused(PhoneMicPhase.OFF, "Declined")
                        finish()
                    },
                )
            }
        }
    }

    /** Left without an answer; Android's own question keeps this visible. */
    override fun onStop() {
        super.onStop()
        if (isFinishing || isChangingConfigurations) return
        mic.refused(PhoneMicPhase.OFF, "Left")
        finish()
    }

    private fun begin() {
        mic.start()
        finish()
    }

    private fun denied() {
        mic.refused(PhoneMicPhase.NOT_ALLOWED, "No permission")
        // Android says no by itself after two refusals; only its settings help then.
        val asked = SystemClock.elapsedRealtime() - askedAt > BY_ITSELF_MILLIS
        if (!asked && !shouldShowRequestPermissionRationale(Manifest.permission.RECORD_AUDIO)) {
            Toast.makeText(this, R.string.phone_mic_allow_in_settings, Toast.LENGTH_LONG).show()
            startActivity(
                Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, Uri.fromParts("package", packageName, null)),
            )
        }
        finish()
    }

    internal companion object {
        /** Nobody reads and answers a question in this time. */
        private const val BY_ITSELF_MILLIS = 400L

        fun intent(context: Context): Intent =
            Intent(context, PhoneMicActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}

/** What Fenpo wants the microphone for, before Android's own question. */
@Composable
fun MicPermissionDialog(
    onAccept: () -> Unit,
    onDecline: () -> Unit,
) {
    AlertDialog(
        onDismissRequest = onDecline,
        title = { Text(stringResource(R.string.phone_mic_why)) },
        text = { Text(stringResource(R.string.phone_mic_why_text), style = MaterialTheme.typography.bodyMedium) },
        confirmButton = { TextButton(onClick = onAccept) { Text(stringResource(R.string.phone_mic_why_yes)) } },
        dismissButton = { TextButton(onClick = onDecline) { Text(stringResource(R.string.phone_mic_why_no)) } },
    )
}

/** The user swiped the question away: the PC need not wait. */
@AndroidEntryPoint
class PhoneMicDismissReceiver : BroadcastReceiver() {
    @Inject lateinit var mic: PhoneMic

    override fun onReceive(
        context: Context,
        intent: Intent,
    ) = mic.refused(PhoneMicPhase.OFF, "Declined")

    internal companion object {
        fun intent(context: Context): Intent = Intent(context, PhoneMicDismissReceiver::class.java)
    }
}
