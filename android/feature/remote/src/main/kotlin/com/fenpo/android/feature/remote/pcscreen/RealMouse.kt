package com.fenpo.android.feature.remote.pcscreen

import android.view.InputDevice
import android.view.MotionEvent
import androidx.compose.ui.geometry.Offset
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

/**
 * A mouse or touchpad attached to this device, used as if it were the PC's: the PC's pointer is where it points,
 * every button goes down and up when it does here, and the wheel turns there. Spreading two fingers on the
 * touchpad enlarges the picture, as on the screen.
 *
 * It looks at each event before the gestures of fingers do and takes what is its own.
 */
internal class RealMouse {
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
                    if (held.isEmpty() && !isOurs(event, change)) continue
                    val place = view().nearestTo(change.position.x, change.position.y)
                    when (event.type) {
                        PointerEventType.Exit -> {
                            // The pointer stays where it left.
                        }

                        PointerEventType.PanStart, PointerEventType.PanMove, PointerEventType.PanEnd -> {
                            actions.pan(-change.panOffset)
                        }

                        PointerEventType.ScaleStart, PointerEventType.ScaleChange, PointerEventType.ScaleEnd -> {
                            onView(view().zoomed(change.scaleFactor, change.position.x, change.position.y))
                        }

                        PointerEventType.Scroll -> {
                            actions.wheel(change.scrollDelta.x, change.scrollDelta.y)
                        }

                        else -> {
                            if (held.isEmpty() && change.type == PointerType.Touch) {
                                if (change.previousPressed) actions.pan(change.positionChange())
                            } else {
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

    private fun PcScreenActions.pan(by: Offset) {
        if (by != Offset.Zero) scroll(by.x, by.y)
    }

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
        /** The PC's own pointer is in the picture; a second one over it would run ahead. */
        val NO_POINTER = PointerIcon(android.view.PointerIcon.TYPE_NULL)
    }
}
