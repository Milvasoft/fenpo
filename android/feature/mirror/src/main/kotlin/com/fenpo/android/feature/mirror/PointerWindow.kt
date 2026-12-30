package com.fenpo.android.feature.mirror

import android.accessibilityservice.AccessibilityService
import android.annotation.SuppressLint
import android.graphics.PixelFormat
import android.view.Gravity
import android.view.WindowManager
import android.widget.ImageView
import kotlin.math.roundToInt

/**
 * The PC's pointer above everything on the phone. An accessibility service may show such a window without
 * another permission; touches go through it.
 */
@SuppressLint("RtlHardcoded") // The PC's left is left in every language.
internal class PointerWindow(
    private val service: AccessibilityService,
) {
    private val windows = service.getSystemService(WindowManager::class.java)
    private val size = (SIZE_DP * service.resources.displayMetrics.density).roundToInt()
    private val view = ImageView(service).apply { setImageResource(R.drawable.ic_pointer) }
    private var shown = false
    private val place =
        WindowManager
            .LayoutParams(
                size,
                size,
                WindowManager.LayoutParams.TYPE_ACCESSIBILITY_OVERLAY,
                WindowManager.LayoutParams.FLAG_NOT_FOCUSABLE or
                    WindowManager.LayoutParams.FLAG_NOT_TOUCHABLE or
                    WindowManager.LayoutParams.FLAG_LAYOUT_IN_SCREEN or
                    WindowManager.LayoutParams.FLAG_LAYOUT_NO_LIMITS,
                PixelFormat.TRANSLUCENT,
            ).apply {
                gravity = Gravity.TOP or Gravity.LEFT
                fitInsetsTypes = 0
                layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS
                title = "Fenpo pointer"
            }

    /** @return `false` when Android did not allow the window. */
    fun show(
        x: Float,
        y: Float,
    ): Boolean {
        place.x = x.roundToInt()
        place.y = y.roundToInt()
        return try {
            if (shown) windows.updateViewLayout(view, place) else windows.addView(view, place)
            shown = true
            true
        } catch (_: WindowManager.BadTokenException) {
            false
        }
    }

    fun hide() {
        if (shown) windows.removeViewImmediate(view)
        shown = false
    }

    private companion object {
        const val SIZE_DP = 28f
    }
}
