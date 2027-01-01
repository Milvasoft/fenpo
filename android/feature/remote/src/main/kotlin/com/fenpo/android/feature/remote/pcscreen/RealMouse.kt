package com.fenpo.android.feature.remote.pcscreen

import android.view.InputDevice
import android.view.MotionEvent
import androidx.compose.ui.input.pointer.PointerButtons
import androidx.compose.ui.input.pointer.PointerEvent
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.PointerEventType
import androidx.compose.ui.input.pointer.PointerIcon
import androidx.compose.ui.input.pointer.PointerInputChange
import androidx.compose.ui.input.pointer.PointerInputScope
import androidx.compose.ui.input.pointer.PointerType
import androidx.compose.ui.input.pointer.isPrimaryPressed
import androidx.compose.ui.input.pointer.isSecondaryPressed
import androidx.compose.ui.input.pointer.isTertiaryPressed
import androidx.compose.ui.input.pointer.positionChange
import com.fenpo.protocol.v1.PcButton
import com.fenpo.protocol.v1.PcPointerKind
import android.view.PointerIcon as Icon

/**
 * A mouse or touchpad attached to this device, used as if it were the PC's: the PC's pointer is where it points,
 * every button goes down and up when it does here, and the wheel turns there. Spreading two fingers on the
 * touchpad enlarges the picture, as on the screen.
 *
 * It looks at each event before the gestures of fingers do and takes what is its own.
 */
internal class RealMouse(
    private val glide: Glide,
) {
    private var byMouse = false

    /** Before Android 14 a touchpad's scrolling comes as a finger; only the event itself tells them apart. */
    fun see(event: MotionEvent) {
        byMouse = event.isFromSource(InputDevice.SOURCE_MOUSE)
    }

    /** @param onPlace Where the PC's pointer is now. */
    suspend fun PointerInputScope.follow(
        view: () -> PictureView,
        onView: (PictureView) -> Unit,
        onPlace: (Pair<Float, Float>) -> Unit,
        actions: PcScreenActions,
    ) {
        var held = emptySet<PcButton>()

        fun hold(buttons: Set<PcButton>) {
            (buttons - held).forEach { actions.button(it, true) }
            (held - buttons).forEach { actions.button(it, false) }
            held = buttons
        }
        try {
            awaitPointerEventScope {
                while (true) {
                    val event = awaitPointerEvent(PointerEventPass.Initial)
                    val change = event.changes.first()
                    if (held.isEmpty() && !isOurs(event, change)) {
                        // A finger takes over; the PC draws the pointer where it taps.
                        if (change.pressed) actions.mouse(false)
                        continue
                    }
                    actions.mouse(true)
                    val place = view().nearestTo(change.position.x, change.position.y)
                    when (event.type) {
                        PointerEventType.Exit -> {
                            // The pointer stays where it left.
                        }

                        PointerEventType.PanStart, PointerEventType.PanMove, PointerEventType.PanEnd -> {
                            glide.move(pansOf(change))
                            if (event.type ==
                                PointerEventType.PanEnd
                            ) {
                                glide.letGo(change.uptimeMillis, Glide.TOUCHPAD_RESTS)
                            }
                        }

                        PointerEventType.ScaleStart, PointerEventType.ScaleChange, PointerEventType.ScaleEnd -> {
                            onView(view().zoomed(scaleOf(change), change.position.x, change.position.y))
                        }

                        PointerEventType.Scroll -> {
                            glide.stop()
                            actions.wheel(change.scrollDelta.x, change.scrollDelta.y)
                        }

                        else -> {
                            if (held.isEmpty() && change.type == PointerType.Touch) {
                                if (change.previousPressed) glide.move(change.uptimeMillis, change.positionChange())
                                if (change.previousPressed &&
                                    !change.pressed
                                ) {
                                    glide.letGo(change.uptimeMillis, Glide.TOUCHPAD_RESTS)
                                }
                            } else {
                                if (change.pressed) glide.stop()
                                onPlace(place)
                                actions.point(place)
                                hold(buttonsOf(event.buttons, change.pressed))
                            }
                        }
                    }
                    event.changes.forEach { it.consume() }
                }
            }
        } finally {
            // Also when the page goes: the PC must not keep a button down.
            hold(emptySet())
        }
    }

    private fun isOurs(
        event: PointerEvent,
        change: PointerInputChange,
    ) = change.type == PointerType.Mouse || (byMouse && event.changes.size == 1)

    /** A touchpad moves more often than Android hands over: the moves between two events come in its history. */
    private fun pansOf(change: PointerInputChange) =
        (change.historical.map { it.uptimeMillis to it.panOffset } + (change.uptimeMillis to change.panOffset))
            .map { (uptimeMs, by) -> uptimeMs to by * -TOUCHPAD_REACH }

    private fun scaleOf(change: PointerInputChange) =
        change.historical.fold(change.scaleFactor) { all, step -> all * step.scaleFactor }

    private fun buttonsOf(
        buttons: PointerButtons,
        pressed: Boolean,
    ): Set<PcButton> {
        val down =
            buildSet {
                if (buttons.isPrimaryPressed) add(PcButton.PC_BUTTON_LEFT)
                if (buttons.isSecondaryPressed) add(PcButton.PC_BUTTON_RIGHT)
                if (buttons.isTertiaryPressed) add(PcButton.PC_BUTTON_MIDDLE)
            }
        // Some touchpads press without naming a button.
        return if (pressed && down.isEmpty()) setOf(PcButton.PC_BUTTON_LEFT) else down
    }

    companion object {
        /** A touchpad is much smaller than the screen: the content goes further than the fingers on it. */
        private const val TOUCHPAD_REACH = 1.5f

        /**
         * What Android shows where the mouse is: the PC's pointer, at once instead of a way there and back later.
         * None while the PC's own is in the picture, as a second one over it would run ahead.
         */
        fun iconOf(kind: PcPointerKind): PointerIcon =
            PointerIcon(
                when (kind) {
                    PcPointerKind.PC_POINTER_KIND_IN_PICTURE -> Icon.TYPE_NULL
                    PcPointerKind.PC_POINTER_KIND_TEXT -> Icon.TYPE_TEXT
                    PcPointerKind.PC_POINTER_KIND_HAND -> Icon.TYPE_HAND
                    PcPointerKind.PC_POINTER_KIND_WAIT -> Icon.TYPE_WAIT
                    PcPointerKind.PC_POINTER_KIND_CROSS -> Icon.TYPE_CROSSHAIR
                    PcPointerKind.PC_POINTER_KIND_HELP -> Icon.TYPE_HELP
                    PcPointerKind.PC_POINTER_KIND_NO -> Icon.TYPE_NO_DROP
                    PcPointerKind.PC_POINTER_KIND_SIZE_ALL -> Icon.TYPE_ALL_SCROLL
                    PcPointerKind.PC_POINTER_KIND_SIZE_HORIZONTAL -> Icon.TYPE_HORIZONTAL_DOUBLE_ARROW
                    PcPointerKind.PC_POINTER_KIND_SIZE_VERTICAL -> Icon.TYPE_VERTICAL_DOUBLE_ARROW
                    PcPointerKind.PC_POINTER_KIND_SIZE_FALLING -> Icon.TYPE_TOP_LEFT_DIAGONAL_DOUBLE_ARROW
                    PcPointerKind.PC_POINTER_KIND_SIZE_RISING -> Icon.TYPE_TOP_RIGHT_DIAGONAL_DOUBLE_ARROW
                    else -> Icon.TYPE_ARROW
                },
            )
    }
}
