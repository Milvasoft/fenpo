package com.fenpo.android.feature.remote.pad

import android.annotation.SuppressLint
import android.content.Context
import android.content.Intent
import android.hardware.input.InputManager
import android.os.Bundle
import android.view.HapticFeedbackConstants
import android.view.InputDevice
import android.view.KeyEvent
import android.view.MotionEvent
import android.view.WindowManager
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.runtime.getValue
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import androidx.lifecycle.compose.collectAsStateWithLifecycle
import androidx.lifecycle.lifecycleScope
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import dagger.hilt.android.AndroidEntryPoint
import kotlinx.coroutines.launch

/** The controller over the whole phone, sideways; the PC keeps it only while this is in front. */
@AndroidEntryPoint
class PadActivity : ComponentActivity() {
    private val viewModel: PadViewModel by viewModels()
    private val inputs by lazy { getSystemService(InputManager::class.java) }
    private val shaker by lazy { PadShaker(this) }

    /** Controllers connected to the phone. */
    private var pads = emptySet<Int>()

    override fun onCreate(savedInstanceState: Bundle?) {
        enableEdgeToEdge(SystemBarStyle.dark(TRANSPARENT), SystemBarStyle.dark(TRANSPARENT))
        super.onCreate(savedInstanceState)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        WindowCompat.getInsetsController(window, window.decorView).apply {
            systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
            hide(WindowInsetsCompat.Type.systemBars())
        }
        lifecycleScope.launch { viewModel.rumble.collect(shaker::rumble) }
        setContent {
            val state by viewModel.state.collectAsStateWithLifecycle()
            val feedback by viewModel.feedback.collectAsStateWithLifecycle()
            val real by viewModel.hasRealPad.collectAsStateWithLifecycle()
            FenpoTheme(darkTheme = true) {
                PadScreen(
                    state = state,
                    onReading = viewModel::touch,
                    onPress = { if (feedback) tap() },
                    onClose = ::finish,
                    onRetry = viewModel::again,
                    feedback = feedback,
                    onFeedback = viewModel::setFeedback,
                    realPad = real,
                )
            }
        }
    }

    /** A short tap in the finger, but not into the shaking of the game: it would end that. */
    private fun tap() {
        if (!shaker.shaking) window.decorView.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY)
    }

    override fun onStart() {
        super.onStart()
        inputs.registerInputDeviceListener(devices, null)
        lookForPads()
        viewModel.open()
    }

    override fun onStop() {
        inputs.unregisterInputDeviceListener(devices)
        viewModel.close()
        shaker.stop()
        super.onStop()
    }

    private fun lookForPads() {
        val found = InputDevice.getDeviceIds().map(InputDevice::getDevice).filter(RealPad::isPad)
        pads = found.mapNotNull { it?.id }.toSet()
        shaker.use(found.firstOrNull())
        viewModel.realPadThere(found.isNotEmpty())
    }

    private val devices =
        object : InputManager.InputDeviceListener {
            override fun onInputDeviceAdded(deviceId: Int) = lookForPads()

            override fun onInputDeviceRemoved(deviceId: Int) = lookForPads()

            override fun onInputDeviceChanged(deviceId: Int) = lookForPads()
        }

    /** Before the views: B would go back, and the cross would move the focus. */
    @SuppressLint("RestrictedApi") // Activity's own method; only AndroidX's step in between is marked.
    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        val known =
            event.action != KeyEvent.ACTION_MULTIPLE && event.deviceId in pads &&
                viewModel.realPad.key(event.keyCode, down = event.action == KeyEvent.ACTION_DOWN)
        if (!known) return super.dispatchKeyEvent(event)
        viewModel.realPadMoved()
        return true
    }

    override fun dispatchGenericMotionEvent(event: MotionEvent): Boolean {
        val stick = event.isFromSource(InputDevice.SOURCE_JOYSTICK) && event.actionMasked == MotionEvent.ACTION_MOVE
        if (!stick || event.deviceId !in pads) return super.dispatchGenericMotionEvent(event)
        val flat = event.device?.getMotionRange(MotionEvent.AXIS_X, event.source)?.flat ?: 0f
        viewModel.realPad.axes(flat, event::getAxisValue)
        viewModel.realPadMoved()
        return true
    }

    override fun onWindowFocusChanged(hasFocus: Boolean) {
        super.onWindowFocusChanged(hasFocus)
        // The buttons of a real controller go elsewhere now, also their being let go.
        if (!hasFocus) {
            viewModel.realPad.clear()
            viewModel.realPadMoved()
        }
    }

    companion object {
        private const val TRANSPARENT = 0

        fun intent(context: Context): Intent = Intent(context, PadActivity::class.java)
    }
}
