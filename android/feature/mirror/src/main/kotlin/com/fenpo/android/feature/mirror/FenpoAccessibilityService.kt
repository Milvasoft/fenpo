package com.fenpo.android.feature.mirror

import android.accessibilityservice.AccessibilityService
import android.accessibilityservice.GestureDescription
import android.accessibilityservice.InputMethod
import android.graphics.Path
import android.os.Build
import android.os.Bundle
import android.util.Log
import android.view.KeyEvent
import android.view.WindowManager
import android.view.accessibility.AccessibilityEvent
import android.view.accessibility.AccessibilityNodeInfo
import android.view.accessibility.AccessibilityWindowInfo
import androidx.annotation.RequiresApi
import com.fenpo.android.core.data.device.PhoneControl
import com.fenpo.protocol.v1.PhoneKey
import com.fenpo.protocol.v1.ScreenGlobalAction
import com.fenpo.protocol.v1.ScreenInput
import com.fenpo.protocol.v1.ScreenPoint
import dagger.hilt.android.AndroidEntryPoint
import javax.inject.Inject

/**
 * Control of the phone from the PC (docs/ANDROID.md §11): gestures with `dispatchGesture`,
 * Back/Home/Recents with `performGlobalAction`, text into the focused field. Fenpo is not an
 * accessibility tool (`isAccessibilityTool=false`); the user turns this on only to control the phone
 * from the PC, and it does nothing unless the PC sends input, to the mirrored screen or over the
 * edge of its own ([PhoneInputReceiver]), or asks for the browser's page while the user allows that
 * ([OpenPage]).
 */
@AndroidEntryPoint
class FenpoAccessibilityService : AccessibilityService() {
    @Inject lateinit var control: PhoneControl

    /** The touch that goes on with the next [TouchPart]. */
    private var touching: GestureDescription.StrokeDescription? = null

    override fun onServiceConnected() {
        super.onServiceConnected()
        running = this
        control.available.value = true
        Log.i(TAG, "Remote control available")
    }

    override fun onUnbind(intent: android.content.Intent?): Boolean {
        if (running === this) {
            running = null
            control.available.value = false
        }
        return super.onUnbind(intent)
    }

    override fun onAccessibilityEvent(event: AccessibilityEvent?) = Unit

    override fun onInterrupt() = Unit

    /** Carries out one input; `false` when Android refused it. */
    fun perform(input: ScreenInput): Boolean {
        val (width, height) = screenSize()

        fun at(point: ScreenPoint) = point.x.coerceIn(0f, 1f) * width to point.y.coerceIn(0f, 1f) * height
        return when (val action = input.action) {
            is ScreenInput.Action.Tap -> {
                stroke(listOf(at(action.value)), TAP_MS)
            }

            is ScreenInput.Action.LongPress -> {
                stroke(listOf(at(action.value)), LONG_PRESS_MS)
            }

            is ScreenInput.Action.Swipe -> {
                val from = action.value.from ?: return false
                val to = action.value.to ?: return false
                stroke(
                    listOf(at(from), at(to)),
                    action.value.duration_ms
                        .toLong()
                        .coerceIn(MIN_SWIPE_MS, MAX_SWIPE_MS),
                )
            }

            is ScreenInput.Action.Global -> {
                global(action.value)
            }

            is ScreenInput.Action.Text -> {
                type(action.value)
            }

            null -> {
                false
            }
        }
    }

    private fun stroke(
        points: List<Pair<Float, Float>>,
        durationMs: Long,
    ): Boolean {
        val path =
            Path().apply {
                moveTo(points.first().first, points.first().second)
                points.drop(1).forEach { lineTo(it.first, it.second) }
            }
        val gesture =
            GestureDescription
                .Builder()
                .addStroke(
                    GestureDescription.StrokeDescription(path, 0, durationMs),
                ).build()
        return dispatchGesture(gesture, null, null)
    }

    /** Carries out a part of a touch and says on the main thread how it went. */
    internal fun touch(
        part: TouchPart,
        onDone: (Boolean) -> Unit,
    ) {
        val path =
            Path().apply {
                moveTo(part.fromX, part.fromY)
                if (part.fromX != part.toX || part.fromY != part.toY) lineTo(part.toX, part.toY)
            }
        val before = touching
        val stroke =
            if (part.first || before == null) {
                GestureDescription.StrokeDescription(path, 0, part.durationMs, !part.last)
            } else {
                before.continueStroke(path, 0, part.durationMs, !part.last)
            }
        touching = stroke.takeUnless { part.last }
        val result =
            object : GestureResultCallback() {
                override fun onCompleted(gesture: GestureDescription?) = onDone(true)

                override fun onCancelled(gesture: GestureDescription?) {
                    touching = null
                    onDone(false)
                }
            }
        if (!dispatchGesture(GestureDescription.Builder().addStroke(stroke).build(), result, null)) {
            touching = null
            onDone(false)
        }
    }

    internal fun global(action: ScreenGlobalAction): Boolean =
        performGlobalAction(
            when (action) {
                ScreenGlobalAction.SCREEN_GLOBAL_ACTION_BACK -> GLOBAL_ACTION_BACK
                ScreenGlobalAction.SCREEN_GLOBAL_ACTION_HOME -> GLOBAL_ACTION_HOME
                ScreenGlobalAction.SCREEN_GLOBAL_ACTION_RECENTS -> GLOBAL_ACTION_RECENTS
                ScreenGlobalAction.SCREEN_GLOBAL_ACTION_NOTIFICATIONS -> GLOBAL_ACTION_NOTIFICATIONS
                ScreenGlobalAction.SCREEN_GLOBAL_ACTION_QUICK_SETTINGS -> GLOBAL_ACTION_QUICK_SETTINGS
                else -> return false
            },
        )

    /** Types [text] at the cursor of the focused field. */
    internal fun type(text: String): Boolean {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            connection()?.let {
                it.commitText(text, 1, null)
                return true
            }
        }
        return edit { it.insert(text) }
    }

    /** Presses [key] in the focused field. */
    internal fun key(key: PhoneKey): Boolean {
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            connection()?.let { return keyByKeyboard(it, key) }
        }
        return keyInText(key)
    }

    /** Where a keyboard writes to (Android 13 and later); works in fields that do not tell their text, too. */
    @RequiresApi(Build.VERSION_CODES.TIRAMISU)
    private fun connection(): InputMethod.AccessibilityInputConnection? =
        inputMethod?.takeIf { it.currentInputStarted }?.currentInputConnection

    @RequiresApi(Build.VERSION_CODES.TIRAMISU)
    private fun keyByKeyboard(
        connection: InputMethod.AccessibilityInputConnection,
        key: PhoneKey,
    ): Boolean {
        fun press(code: Int): Boolean {
            connection.sendKeyEvent(KeyEvent(KeyEvent.ACTION_DOWN, code))
            connection.sendKeyEvent(KeyEvent(KeyEvent.ACTION_UP, code))
            return true
        }

        fun menu(id: Int): Boolean {
            connection.performContextMenuAction(id)
            return true
        }
        return when (key) {
            PhoneKey.PHONE_KEY_ENTER -> press(KeyEvent.KEYCODE_ENTER)
            PhoneKey.PHONE_KEY_BACKSPACE -> press(KeyEvent.KEYCODE_DEL)
            PhoneKey.PHONE_KEY_DELETE -> press(KeyEvent.KEYCODE_FORWARD_DEL)
            PhoneKey.PHONE_KEY_LEFT -> press(KeyEvent.KEYCODE_DPAD_LEFT)
            PhoneKey.PHONE_KEY_RIGHT -> press(KeyEvent.KEYCODE_DPAD_RIGHT)
            PhoneKey.PHONE_KEY_HOME -> press(KeyEvent.KEYCODE_MOVE_HOME)
            PhoneKey.PHONE_KEY_END -> press(KeyEvent.KEYCODE_MOVE_END)
            PhoneKey.PHONE_KEY_SELECT_ALL -> menu(android.R.id.selectAll)
            PhoneKey.PHONE_KEY_COPY -> menu(android.R.id.copy)
            PhoneKey.PHONE_KEY_CUT -> menu(android.R.id.cut)
            PhoneKey.PHONE_KEY_PASTE -> menu(android.R.id.paste)
            PhoneKey.PHONE_KEY_UNSPECIFIED -> false
        }
    }

    private fun keyInText(key: PhoneKey): Boolean =
        when (key) {
            PhoneKey.PHONE_KEY_ENTER -> {
                val field = focused()
                if (field?.isMultiLine == true) {
                    edit { it.insert("\n") }
                } else {
                    field?.performAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_IME_ENTER.id) == true
                }
            }

            PhoneKey.PHONE_KEY_BACKSPACE -> {
                edit(FieldText::backspace)
            }

            PhoneKey.PHONE_KEY_DELETE -> {
                edit(FieldText::delete)
            }

            PhoneKey.PHONE_KEY_LEFT -> {
                edit(FieldText::left)
            }

            PhoneKey.PHONE_KEY_RIGHT -> {
                edit(FieldText::right)
            }

            PhoneKey.PHONE_KEY_HOME -> {
                edit(FieldText::home)
            }

            PhoneKey.PHONE_KEY_END -> {
                edit(FieldText::end)
            }

            PhoneKey.PHONE_KEY_SELECT_ALL -> {
                edit(FieldText::all)
            }

            PhoneKey.PHONE_KEY_COPY -> {
                focused()?.performAction(AccessibilityNodeInfo.ACTION_COPY) == true
            }

            PhoneKey.PHONE_KEY_CUT -> {
                focused()?.performAction(AccessibilityNodeInfo.ACTION_CUT) == true
            }

            PhoneKey.PHONE_KEY_PASTE -> {
                focused()?.performAction(AccessibilityNodeInfo.ACTION_PASTE) == true
            }

            PhoneKey.PHONE_KEY_UNSPECIFIED -> {
                false
            }
        }

    /**
     * The browser the user has in front, or `null` when there is none on the screen. In a split screen that
     * is the half used last. Only read when the PC asks; nothing of it is kept.
     */
    internal fun browserScreen(): BrowserScreen? {
        val shown = windows.filter { it.type == AccessibilityWindowInfo.TYPE_APPLICATION }
        val window = shown.sortedByDescending { it.isActive || it.isFocused }.firstNotNullOfOrNull { it.browser() }
        return window?.let { (root, browser) -> root.read(browser) }
    }

    private fun AccessibilityWindowInfo.browser(): Pair<AccessibilityNodeInfo, Browser>? {
        val root = root ?: return null
        val app = root.packageName?.toString() ?: return null
        return Browser.of(app)?.let { root to it }
    }

    private fun AccessibilityNodeInfo.read(browser: Browser): BrowserScreen {
        val bar =
            browser.addressBars.firstNotNullOfOrNull { id ->
                findAccessibilityNodeInfosByViewId("${browser.app}:id/$id").firstOrNull()
            }
        var title: String? = null
        val labels = mutableListOf<String>()
        // The page itself hangs below its own node, whose text is the title; its content is not looked at.
        val open = ArrayDeque(listOf(this))
        var seen = 0
        while (open.isNotEmpty() && seen++ < MOST_NODES) {
            val node = open.removeFirst()
            if (node.className == WEB_PAGE) {
                if (title == null) title = (node.text ?: node.contentDescription)?.toString()
                continue
            }
            if (node != bar) listOfNotNull(node.contentDescription, node.text).mapTo(labels) { it.toString() }
            for (i in 0 until node.childCount) node.getChild(i)?.let(open::addLast)
        }
        return BrowserScreen(
            app = browser.app,
            address = bar?.takeUnless { it.isShowingHintText }?.text?.toString(),
            editing = bar?.isFocused == true,
            title = title,
            labels = labels,
        )
    }

    private fun focused(): AccessibilityNodeInfo? = rootInActiveWindow?.findFocus(AccessibilityNodeInfo.FOCUS_INPUT)

    /** Changes the focused field as a whole. A password shows only dots, which must not become the password. */
    private fun edit(change: (FieldText) -> FieldText): Boolean {
        val field = focused()?.takeUnless { it.isPassword } ?: return false
        val text =
            field.text
                ?.takeUnless { field.isShowingHintText }
                ?.toString()
                .orEmpty()
        val before = FieldText.of(text, field.textSelectionStart, field.textSelectionEnd)
        val after = change(before)
        if (after.text != before.text) {
            val set =
                Bundle().apply {
                    putCharSequence(AccessibilityNodeInfo.ACTION_ARGUMENT_SET_TEXT_CHARSEQUENCE, after.text)
                }
            if (!field.performAction(AccessibilityNodeInfo.ACTION_SET_TEXT, set)) return false
        }
        val selection =
            Bundle().apply {
                putInt(AccessibilityNodeInfo.ACTION_ARGUMENT_SELECTION_START_INT, after.start)
                putInt(AccessibilityNodeInfo.ACTION_ARGUMENT_SELECTION_END_INT, after.end)
            }
        field.performAction(AccessibilityNodeInfo.ACTION_SET_SELECTION, selection)
        return true
    }

    /** The whole display in its current rotation, the frame the PC's fractions refer to. */
    internal fun screenSize(): Pair<Float, Float> {
        val bounds = getSystemService(WindowManager::class.java).maximumWindowMetrics.bounds
        return bounds.width().toFloat() to bounds.height().toFloat()
    }

    companion object {
        private const val TAG = "FenpoMirror"
        private const val WEB_PAGE = "android.webkit.WebView"

        /** A browser's own controls are far fewer. */
        private const val MOST_NODES = 300
        private const val TAP_MS = 50L
        private const val LONG_PRESS_MS = 700L
        private const val MIN_SWIPE_MS = 50L
        private const val MAX_SWIPE_MS = 3_000L

        /** The connected service, or `null` while the user has not turned it on. */
        @Volatile var running: FenpoAccessibilityService? = null
            private set
    }
}
