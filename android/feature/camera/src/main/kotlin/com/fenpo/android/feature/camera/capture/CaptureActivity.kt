package com.fenpo.android.feature.camera.capture

import android.Manifest
import android.content.ActivityNotFoundException
import android.content.ClipData
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.net.Uri
import android.os.Bundle
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.BackHandler
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.activity.viewModels
import androidx.annotation.StringRes
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import com.fenpo.android.core.connection.capture.PendingCapture
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import com.fenpo.android.feature.camera.R
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.flow.filterNotNull
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import java.io.IOException

/**
 * Takes a photo or a document for the PC. The picture comes from the phone's own camera app, which
 * has the best quality and what its user knows; a document's pages are then cut to the sheet here.
 */
@AndroidEntryPoint
class CaptureActivity : ComponentActivity() {
    private val model: CaptureViewModel by viewModels()

    private val permission =
        registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
            model.askingPermission = false
            if (granted) openCamera() else cannot(R.string.capture_permission_needed)
        }

    private val camera = registerForActivityResult(TakePicture()) { model.onPicture(it) }

    /** Lets the camera app write the picture; Android stops doing that by itself. */
    private class TakePicture : ActivityResultContracts.TakePicture() {
        override fun createIntent(
            context: Context,
            input: Uri,
        ): Intent =
            super.createIntent(context, input).apply {
                clipData = ClipData.newRawUri(null, input)
                addFlags(Intent.FLAG_GRANT_WRITE_URI_PERMISSION or Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(SystemBarStyle.dark(Color.TRANSPARENT), SystemBarStyle.dark(Color.TRANSPARENT))
        super.onCreate(savedInstanceState)
        setContent {
            val state by model.ui.collectAsStateWithLifecycle()
            var asking by remember { mutableStateOf(false) }
            BackHandler { if (state.pages.isEmpty()) model.refuse() else asking = true }
            FenpoTheme(darkTheme = true) {
                DocumentScreen(
                    state = state,
                    actions =
                        DocumentActions(
                            onSelect = model::select,
                            onCorner = model::moveCorner,
                            onWhiten = model::setWhiten,
                            onRetake = { askForCamera(replacing = true) },
                            onAdd = { askForCamera() },
                            onSend = model::sendDocument,
                            onClose = { asking = true },
                        ),
                )
                if (asking) DiscardDialog(onDiscard = model::refuse, onKeep = { asking = false })
            }
        }
        // Not only while this screen shows: the camera app over it has to go too.
        lifecycleScope.launch { finishWith(model.end.filterNotNull().first()) }
        lifecycleScope.launch {
            model.messages.collect { Toast.makeText(this@CaptureActivity, it, Toast.LENGTH_LONG).show() }
        }
        lifecycleScope.launch {
            // A restored screen gets the picture the camera app took meanwhile.
            val isBusy = model.isBusy
            if (model.begin() && !isBusy) askForCamera()
        }
    }

    private fun askForCamera(replacing: Boolean = false) {
        if (model.isTaking) return
        model.replacing = replacing
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) {
            openCamera()
        } else {
            // Fenpo has the permission for other things; without it Android refuses the camera app too.
            model.askingPermission = true
            permission.launch(Manifest.permission.CAMERA)
        }
    }

    private fun openCamera() {
        try {
            camera.launch(model.nextPicture())
        } catch (_: ActivityNotFoundException) {
            cannot(R.string.capture_no_camera)
        } catch (_: SecurityException) {
            cannot(R.string.capture_permission_needed)
        } catch (_: IOException) {
            cannot(R.string.capture_not_made)
        }
    }

    /** Pages taken before stay. */
    private fun cannot(
        @StringRes reason: Int,
    ) {
        Toast.makeText(this, reason, Toast.LENGTH_LONG).show()
        model.onNoCamera()
    }

    private fun finishWith(end: CaptureEnd) {
        val message =
            when (end) {
                CaptureEnd.SENT -> R.string.capture_sending
                CaptureEnd.NOT_WANTED -> R.string.capture_not_wanted
                CaptureEnd.REFUSED, CaptureEnd.FAILED -> null
            }
        message?.let { Toast.makeText(this, it, Toast.LENGTH_SHORT).show() }
        finishAndRemoveTask()
    }

    companion object {
        fun intent(
            context: Context,
            capture: PendingCapture,
        ): Intent =
            Intent(context, CaptureActivity::class.java)
                // Tells the requests apart for Android, which does not look at extras.
                .setData(Uri.fromParts("fenpo-capture", capture.id, null))
                .putExtra(CaptureViewModel.EXTRA_ID, capture.id)
                .putExtra(CaptureViewModel.EXTRA_KIND, capture.kind.value)
                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
    }
}
