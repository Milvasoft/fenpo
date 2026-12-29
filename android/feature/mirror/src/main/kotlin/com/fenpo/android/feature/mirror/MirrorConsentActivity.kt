package com.fenpo.android.feature.mirror

import android.Manifest
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.projection.MediaProjectionConfig
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.ContextCompat
import dagger.hilt.android.AndroidEntryPoint
import javax.inject.Inject

/**
 * Invisible step between the "Share screen" notification and Android's own consent dialog. When
 * the PC also wants the phone's sound, the microphone permission comes first: Android's playback
 * capture runs under it. The phone's sound without its screen goes the same way ([soundIntent]).
 */
@AndroidEntryPoint
class MirrorConsentActivity : ComponentActivity() {
    @Inject lateinit var coordinator: MirrorCoordinator

    @Inject lateinit var phoneSound: PhoneSound

    private val soundOnly get() = intent.getBooleanExtra(EXTRA_SOUND, false)

    private val audioPermission =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            // The screen goes without sound then; sound alone would be nothing.
            if (granted || !soundOnly) askForCapture() else declined("No microphone permission")
        }

    private val capture =
        registerForActivityResult(ActivityResultContracts.StartActivityForResult()) { result ->
            val data = result.data
            when {
                result.resultCode != RESULT_OK || data == null -> if (soundOnly) declined("Not allowed")
                soundOnly -> PhoneSoundService.start(this, result.resultCode, data)
                else -> MirrorService.start(this, result.resultCode, data)
            }
            finish()
        }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        if (savedInstanceState != null) return
        val wantsAudio = soundOnly || coordinator.request?.audio == true
        val hasAudio =
            ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) ==
                PackageManager.PERMISSION_GRANTED
        if (wantsAudio && !hasAudio) audioPermission.launch(Manifest.permission.RECORD_AUDIO) else askForCapture()
    }

    private fun askForCapture() {
        val manager = getSystemService(MediaProjectionManager::class.java)
        val ask =
            if (soundOnly && Build.VERSION.SDK_INT >= Build.VERSION_CODES.UPSIDE_DOWN_CAKE) {
                // Not the choice of one app: the sound of all of them is meant.
                manager.createScreenCaptureIntent(MediaProjectionConfig.createConfigForDefaultDisplay())
            } else {
                manager.createScreenCaptureIntent()
            }
        capture.launch(ask)
    }

    private fun declined(reason: String) {
        phoneSound.declined(reason)
        finish()
    }

    companion object {
        private const val EXTRA_SOUND = "sound"

        /** The same for the phone's sound only. */
        internal fun soundIntent(context: Context): Intent = intent(context).putExtra(EXTRA_SOUND, true)

        fun intent(context: Context): Intent =
            Intent(context, MirrorConsentActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}
