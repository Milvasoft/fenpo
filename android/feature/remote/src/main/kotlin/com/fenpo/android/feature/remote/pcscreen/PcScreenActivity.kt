package com.fenpo.android.feature.remote.pcscreen

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.content.pm.ActivityInfo
import android.graphics.SurfaceTexture
import android.os.Build
import android.os.Bundle
import android.os.PowerManager
import android.view.Display
import android.view.KeyEvent
import android.view.Surface
import android.view.TextureView
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import com.fenpo.protocol.v1.PcButton
import com.fenpo.protocol.v1.PcClickKind
import dagger.hilt.android.AndroidEntryPoint

/**
 * The PC's screen over the whole phone, sideways; the PC sends it only while this is in front. As a second
 * screen of the PC it lies as the phone is held.
 */
@AndroidEntryPoint
class PcScreenActivity : ComponentActivity() {
    private val viewModel: PcScreenViewModel by viewModels()
    private val keyboard by lazy { RealKeyboard(viewModel::text, viewModel::key) }

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(SystemBarStyle.dark(TRANSPARENT), SystemBarStyle.dark(TRANSPARENT))
        super.onCreate(savedInstanceState)
        // Before the first picture is asked for; later the choice on the screen counts.
        if (savedInstanceState == null) {
            viewModel.choose(
                extra = intent.getBooleanExtra(EXTRA_SECOND, false),
                phone = intent.getBooleanExtra(EXTRA_PHONE, false),
            )
        }
        turnFor(viewModel.state.value)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.getInsetsController(window, window.decorView).apply {
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(WindowInsetsCompat.Type.systemBars())
        }
        setContent {
            val state by viewModel.state.collectAsStateWithLifecycle()
            val haptics = LocalHapticFeedback.current
            LaunchedEffect(state.extra) { turnFor(state) }
            LaunchedEffect(state.takesKeys) {
                if (!state.takesKeys) keyboard.letGo()
                captureKeyboard(state.takesKeys)
            }
            FenpoTheme(darkTheme = true) {
                PcScreenView(
                    state = state,
                    actions =
                        PcScreenActions(
                            point = viewModel::point,
                            click = { viewModel.click() },
                            rightClick = { viewModel.click(PcButton.PC_BUTTON_RIGHT) },
                            middleClick = { viewModel.click(PcButton.PC_BUTTON_MIDDLE) },
                            press = { viewModel.click(kind = PcClickKind.PC_CLICK_KIND_PRESS) },
                            release = { viewModel.click(kind = PcClickKind.PC_CLICK_KIND_RELEASE) },
                            held = { haptics.performHapticFeedback(HapticFeedbackType.LongPress) },
                            scroll = viewModel::scroll,
                            wheel = viewModel::wheel,
                            button = viewModel::button,
                            mouse = viewModel::mouse,
                            text = viewModel::text,
                            key = viewModel::key,
                        ),
                    onClose = ::finish,
                    onMonitor = { viewModel.show(it, extra = false) },
                    onRetry = { viewModel.show() },
                    onExtra = { viewModel.show(extra = it) },
                    onArea = viewModel::onArea,
                ) { modifier ->
                    AndroidView(
                        factory = { context -> TextureView(context).apply { surfaceTextureListener = textures } },
                        modifier = modifier,
                    )
                }
            }
        }
    }

    /** Before anything on this page: an attached keyboard is the PC's while its screen is shown. */
    @SuppressLint("RestrictedApi") // Activity's own method; only AndroidX's step in between is marked.
    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        val state = viewModel.state.value
        val stroke = KeyStroke.of(event)
        val ours = stroke != null && (state.takesKeys || !stroke.down) && keyboard.take(stroke, state.phone)
        return ours || super.dispatchKeyEvent(event)
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        // The keys' way up would go to somebody else.
        if (!hasFocus) keyboard.letGo()
    }

    /** Also Alt+Tab and the Windows key, which Android keeps for itself otherwise. */
    private fun captureKeyboard(on: Boolean) {
        if (Build.VERSION.SDK_INT < Build.VERSION_CODES.BAKLAVA) return
        if (Build.VERSION.SDK_INT_FULL < Build.VERSION_CODES_FULL.BAKLAVA_1) return
        window.attributes = window.attributes.apply { setKeyboardCaptureEnabled(on) }
    }

    private fun turnFor(state: PcScreenUiState) {
        requestedOrientation =
            if (state.extra || state.phone) {
                ActivityInfo.SCREEN_ORIENTATION_FULL_USER
            } else {
                ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
            }
    }

    /** The display rests at a low rate to save power; what it does just now must not decide for the whole stream. */
    private fun smoothest(display: Display): Display.Mode {
        val now = display.mode
        if (getSystemService(PowerManager::class.java).isPowerSaveMode) return now
        val sameSize =
            display.supportedModes.filter {
                it.physicalWidth == now.physicalWidth && it.physicalHeight == now.physicalHeight
            }
        val rate = PcScreenViewModel.smoothestOf(sameSize.map { it.refreshRate })
        return sameSize.firstOrNull { it.refreshRate == rate } ?: now
    }

    override fun onStart() {
        super.onStart()
        val mode = smoothest(ContextCompat.getDisplayOrDefault(this))
        window.attributes = window.attributes.apply { preferredDisplayModeId = mode.modeId }
        viewModel.onDisplay(mode.refreshRate, maxOf(mode.physicalWidth, mode.physicalHeight))
        viewModel.show()
    }

    override fun onPause() {
        keyboard.letGo()
        super.onPause()
    }

    override fun onStop() {
        viewModel.hide()
        super.onStop()
    }

    private val textures =
        object : TextureView.SurfaceTextureListener {
            private var surface: Surface? = null

            override fun onSurfaceTextureAvailable(
                texture: SurfaceTexture,
                width: Int,
                height: Int,
            ) {
                surface = Surface(texture).also(viewModel::drawOn)
            }

            override fun onSurfaceTextureDestroyed(texture: SurfaceTexture): Boolean {
                viewModel.drawOn(null)
                surface?.release()
                surface = null
                return true
            }

            override fun onSurfaceTextureSizeChanged(
                texture: SurfaceTexture,
                width: Int,
                height: Int,
            ) = Unit

            override fun onSurfaceTextureUpdated(texture: SurfaceTexture) = Unit
        }

    companion object {
        private const val TRANSPARENT = 0

        private const val EXTRA_SECOND = "second"
        private const val EXTRA_PHONE = "phone"

        /**
         * @param second As a screen of its own beside the PC's.
         * @param phone The other side is a phone.
         */
        fun intent(
            context: Context,
            second: Boolean = false,
            phone: Boolean = false,
        ): Intent =
            Intent(context, PcScreenActivity::class.java)
                .putExtra(EXTRA_SECOND, second)
                .putExtra(EXTRA_PHONE, phone)
    }
}
