package com.fenpo.android.feature.mirror.host

import android.os.Handler
import android.os.Looper
import com.fenpo.android.feature.mirror.FenpoAccessibilityService
import com.fenpo.android.feature.mirror.PointerTouches
import com.fenpo.android.feature.mirror.PointerWindow
import com.fenpo.protocol.v1.PcButton
import com.fenpo.protocol.v1.PcClick
import com.fenpo.protocol.v1.PcClickKind
import com.fenpo.protocol.v1.PcInput
import com.fenpo.protocol.v1.PcKey
import com.fenpo.protocol.v1.PcKeyCode
import com.fenpo.protocol.v1.PcKeyPhase
import com.fenpo.protocol.v1.PhoneKey
import com.fenpo.protocol.v1.ScreenGlobalAction

/** What a key of another phone does on this one. */
internal sealed interface GuestKey {
    data class InField(
        val key: PhoneKey,
    ) : GuestKey

    data class Typed(
        val text: String,
    ) : GuestKey

    data class System(
        val action: ScreenGlobalAction,
    ) : GuestKey

    companion object {
        private const val A = 0x41
        private const val C = 0x43
        private const val V = 0x56
        private const val X = 0x58

        /** pc_input.proto names a PC's keys; this phone has no others (protocol/README, "A phone as the other side"). */
        fun of(key: PcKey): GuestKey? =
            when (key.code) {
                PcKeyCode.PC_KEY_CODE_ENTER -> {
                    InField(PhoneKey.PHONE_KEY_ENTER)
                }

                PcKeyCode.PC_KEY_CODE_BACKSPACE -> {
                    InField(PhoneKey.PHONE_KEY_BACKSPACE)
                }

                PcKeyCode.PC_KEY_CODE_DELETE -> {
                    InField(PhoneKey.PHONE_KEY_DELETE)
                }

                PcKeyCode.PC_KEY_CODE_LEFT -> {
                    InField(PhoneKey.PHONE_KEY_LEFT)
                }

                PcKeyCode.PC_KEY_CODE_RIGHT -> {
                    InField(PhoneKey.PHONE_KEY_RIGHT)
                }

                PcKeyCode.PC_KEY_CODE_HOME -> {
                    InField(PhoneKey.PHONE_KEY_HOME)
                }

                PcKeyCode.PC_KEY_CODE_END -> {
                    InField(PhoneKey.PHONE_KEY_END)
                }

                PcKeyCode.PC_KEY_CODE_SPACE -> {
                    Typed(" ")
                }

                PcKeyCode.PC_KEY_CODE_ESCAPE -> {
                    System(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_BACK)
                }

                PcKeyCode.PC_KEY_CODE_WINDOWS -> {
                    System(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_HOME)
                }

                PcKeyCode.PC_KEY_CODE_TAB -> {
                    if (key.alt || key.win) System(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_RECENTS) else null
                }

                PcKeyCode.PC_KEY_CODE_UNSPECIFIED -> {
                    if (key.ctrl) editing(key.virtual_key) else null
                }

                else -> {
                    null
                }
            }

        private fun editing(virtualKey: Int): GuestKey? =
            when (virtualKey) {
                A -> InField(PhoneKey.PHONE_KEY_SELECT_ALL)
                C -> InField(PhoneKey.PHONE_KEY_COPY)
                V -> InField(PhoneKey.PHONE_KEY_PASTE)
                X -> InField(PhoneKey.PHONE_KEY_CUT)
                else -> null
            }
    }
}

/**
 * Another phone's touches and typing on this one (pc_input.proto). A pointer shows where it touches and goes
 * a moment later. Everything here runs on the main thread.
 */
internal class GuestInput(
    private val service: FenpoAccessibilityService,
) {
    private val main = Handler(Looper.getMainLooper())
    private val density = service.resources.displayMetrics.density
    private val touches = PointerTouches(density)
    private val window = PointerWindow(service)
    private var x = 0f
    private var y = 0f
    private val hide = Runnable(window::hide)
    private val lift = Runnable { release() }

    fun perform(input: PcInput) {
        when (val action = input.action) {
            is PcInput.Action.Point -> {
                val (width, height) = service.screenSize()
                moveTo(action.value.x.part() * width, action.value.y.part() * height)
            }

            is PcInput.Action.Move -> {
                moveTo(x + action.value.dx.length() * density, y + action.value.dy.length() * density)
            }

            is PcInput.Action.Click -> {
                click(action.value)
            }

            is PcInput.Action.Scroll -> {
                val (width, height) = service.screenSize()
                touches.wheel(action.value.dx, action.value.dy, x, y, width, height)
            }

            is PcInput.Action.Text -> {
                service.type(action.value.take(MAX_TEXT))
            }

            is PcInput.Action.Key -> {
                key(action.value)
            }

            else -> {
                Unit
            }
        }
        touch()
    }

    /** The other phone is gone: no finger stays down and no pointer on the screen. */
    fun end() {
        main.removeCallbacks(lift)
        release()
        main.removeCallbacks(hide)
        window.hide()
    }

    private fun Float.part() = if (isFinite()) coerceIn(0f, 1f) else 0f

    private fun Float.length() = if (isFinite()) coerceIn(-MAX_MOVE, MAX_MOVE) else 0f

    private fun moveTo(
        x: Float,
        y: Float,
    ) {
        val (width, height) = service.screenSize()
        this.x = x.coerceIn(0f, width - 1)
        this.y = y.coerceIn(0f, height - 1)
        touches.drag(this.x, this.y)
        window.show(this.x, this.y)
        main.removeCallbacks(hide)
        main.postDelayed(hide, POINTER_STAYS)
    }

    private fun click(click: PcClick) {
        when (click.button) {
            PcButton.PC_BUTTON_MIDDLE -> {
                if (click.kind != PcClickKind.PC_CLICK_KIND_RELEASE) {
                    service.global(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_HOME)
                }
            }

            // Android's answer to a right click is what a held finger opens.
            PcButton.PC_BUTTON_RIGHT -> {
                if (click.kind == PcClickKind.PC_CLICK_KIND_CLICK && !touches.holding) {
                    touches.press(x, y)
                    main.postDelayed(lift, HOLD)
                }
            }

            else -> {
                left(click.kind)
            }
        }
    }

    private fun left(kind: PcClickKind) {
        when (kind) {
            PcClickKind.PC_CLICK_KIND_PRESS -> {
                touches.press(x, y)
            }

            PcClickKind.PC_CLICK_KIND_RELEASE -> {
                touches.release()
            }

            PcClickKind.PC_CLICK_KIND_DOUBLE -> {
                repeat(2) { tap() }
            }

            else -> {
                tap()
            }
        }
    }

    private fun tap() {
        touches.press(x, y)
        touches.release()
    }

    private fun release() {
        touches.release()
        touch()
    }

    private fun key(key: PcKey) {
        if (key.phase == PcKeyPhase.PC_KEY_PHASE_UP) return
        when (val what = GuestKey.of(key)) {
            is GuestKey.InField -> service.key(what.key)
            is GuestKey.Typed -> service.type(what.text)
            is GuestKey.System -> service.global(what.action)
            null -> Unit
        }
    }

    /** Hands Android the next part of a touch; its end asks for the one after it. */
    private fun touch() {
        val part = touches.next() ?: return
        service.touch(part) { ok ->
            touches.done(ok)
            touch()
        }
    }

    private companion object {
        const val MAX_TEXT = 4000
        const val MAX_MOVE = 5000f
        const val HOLD = 700L
        const val POINTER_STAYS = 3_000L
    }
}
