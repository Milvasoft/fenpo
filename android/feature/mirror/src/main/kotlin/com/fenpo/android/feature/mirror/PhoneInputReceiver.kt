package com.fenpo.android.feature.mirror

import android.content.Context
import android.os.PowerManager
import android.os.SystemClock
import android.util.Log
import com.fenpo.android.core.connection.PcConnection
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.data.device.PhoneControl
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PcButton
import com.fenpo.protocol.v1.PhoneEdge
import com.fenpo.protocol.v1.PhoneInput
import com.fenpo.protocol.v1.PhoneInputStart
import com.fenpo.protocol.v1.PhoneInputState
import com.fenpo.protocol.v1.ScreenGlobalAction
import dagger.Binds
import dagger.Lazy
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/**
 * The PC's mouse and keyboard on this phone (phone_input.proto): the pointer comes in at an edge, touches,
 * types, and goes back over the same edge. Works through [FenpoAccessibilityService] and is offered to the
 * PC only while that is on. Everything here runs on the main thread.
 */
@Singleton
class PhoneInputReceiver
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        // It is built with all features, this one among them.
        private val connection: Lazy<PcConnection>,
        private val control: PhoneControl,
    ) : PcFeature {
        private class Visit(
            val service: FenpoAccessibilityService,
            val pointer: PhonePointer,
            val touches: PointerTouches,
            val window: PointerWindow,
        )

        private var visit: Visit? = null
        private var lastInput = 0L

        override suspend fun run() =
            withContext(Dispatchers.Main) {
                try {
                    coroutineScope {
                        // The service going on or off changes what the PC may ask for.
                        launch {
                            control.available.drop(1).collect { on ->
                                if (!on) end("Accessibility service off")
                                connection.get().offerChanged()
                            }
                        }
                        launch { messenger.wifi.collect { if (!it) end(null) } }
                        launch { watch() }
                        messenger.incoming.collect { envelope ->
                            when (val body = envelope.body) {
                                is Envelope.Body.PhoneInputStart -> begin(body.value)
                                is Envelope.Body.PhoneInputStop -> end(null)
                                is Envelope.Body.PhoneInput -> onInput(body.value)
                                else -> Unit
                            }
                        }
                    }
                } finally {
                    withContext(NonCancellable) { end(null) }
                }
            }

        private suspend fun begin(start: PhoneInputStart) {
            leave()
            val service = FenpoAccessibilityService.running
            if (service == null) {
                refuse("Accessibility service off")
                return
            }
            if (!interactive()) {
                refuse("Screen off")
                return
            }
            val (width, height) = service.screenSize()
            val density = service.resources.displayMetrics.density
            val next =
                Visit(service, PhonePointer(width, height, density), PointerTouches(density), PointerWindow(service))
            next.pointer.enter(left = start.edge != PhoneEdge.PHONE_EDGE_RIGHT, at = start.y)
            if (!next.window.show(next.pointer.x, next.pointer.y)) {
                refuse("No window for the pointer")
                return
            }
            visit = next
            lastInput = SystemClock.elapsedRealtime()
            Log.i(TAG, "The PC's mouse is here")
            report(PhoneInputState(active = true))
        }

        private suspend fun onInput(input: PhoneInput) {
            val here = visit ?: return
            lastInput = SystemClock.elapsedRealtime()
            when (val action = input.action) {
                is PhoneInput.Action.Move -> {
                    val (width, height) = here.service.screenSize()
                    here.pointer.resize(width, height)
                    if (here.pointer.move(action.value.dx, action.value.dy, here.touches.holding)) {
                        val y = here.pointer.part
                        leave()
                        Log.i(TAG, "The PC's mouse went back")
                        report(PhoneInputState(active = false, left_over_edge = true, y = y))
                        return
                    }
                    here.window.show(here.pointer.x, here.pointer.y)
                    here.touches.drag(here.pointer.x, here.pointer.y)
                }

                is PhoneInput.Action.Button -> {
                    onButton(here, action.value.button, action.value.down)
                }

                is PhoneInput.Action.Scroll -> {
                    val (width, height) = here.service.screenSize()
                    here.touches.wheel(
                        action.value.dx,
                        action.value.dy,
                        here.pointer.x,
                        here.pointer.y,
                        width,
                        height,
                    )
                }

                is PhoneInput.Action.Text -> {
                    here.service.type(action.value.take(MAX_TEXT))
                }

                is PhoneInput.Action.Key -> {
                    here.service.key(action.value)
                }

                is PhoneInput.Action.Global -> {
                    here.service.global(action.value)
                }

                null -> {
                    Unit
                }
            }
            touch(here)
        }

        private fun onButton(
            here: Visit,
            button: PcButton,
            down: Boolean,
        ) {
            when (button) {
                PcButton.PC_BUTTON_RIGHT -> {
                    if (down) here.service.global(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_BACK)
                }

                PcButton.PC_BUTTON_MIDDLE -> {
                    if (down) here.service.global(ScreenGlobalAction.SCREEN_GLOBAL_ACTION_HOME)
                }

                PcButton.PC_BUTTON_LEFT -> {
                    if (down) here.touches.press(here.pointer.x, here.pointer.y) else here.touches.release()
                }

                else -> {
                    Unit
                }
            }
        }

        /** Hands Android the next part of a touch; its end asks for the one after it. */
        private fun touch(here: Visit) {
            val part = here.touches.next() ?: return
            here.service.touch(part) { ok ->
                here.touches.done(ok)
                // Also after the pointer left: a finger that is down must be lifted.
                touch(here)
            }
        }

        /** Nothing for a minute, or the screen went off: the pointer goes. */
        private suspend fun watch() {
            while (true) {
                delay(CHECK)
                if (visit == null) continue
                val quiet = SystemClock.elapsedRealtime() - lastInput > IDLE.inWholeMilliseconds
                if (quiet) {
                    end("Nothing came for a minute")
                } else if (!interactive()) {
                    end("Screen off")
                }
            }
        }

        private suspend fun end(reason: String?) {
            if (visit == null) return
            leave()
            Log.i(TAG, "The PC's mouse left${reason?.let { ": $it" }.orEmpty()}")
            report(PhoneInputState(active = false, reason = reason.orEmpty()))
        }

        private fun leave() {
            val here = visit ?: return
            visit = null
            here.touches.release()
            touch(here)
            here.window.hide()
        }

        private suspend fun refuse(reason: String) {
            Log.i(TAG, "The PC's mouse is not taken: $reason")
            report(PhoneInputState(active = false, reason = reason))
        }

        private suspend fun report(state: PhoneInputState) {
            messenger.send(Envelope.Body.PhoneInputState(state))
        }

        private fun interactive() = context.getSystemService(PowerManager::class.java).isInteractive

        private companion object {
            const val TAG = "FenpoPhoneInput"
            const val MAX_TEXT = 1000
            val IDLE = 1.minutes
            val CHECK = 2.seconds
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class PhoneInputModule {
    @Binds
    @IntoSet
    abstract fun feature(receiver: PhoneInputReceiver): PcFeature
}
