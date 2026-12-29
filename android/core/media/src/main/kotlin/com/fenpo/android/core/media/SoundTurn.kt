package com.fenpo.android.core.media

import javax.inject.Inject
import javax.inject.Singleton

/** Sound goes one way at a time (protocol/README "Sound"): the later one ends the earlier. */
@Singleton
class SoundTurn
    @Inject
    constructor() {
        private var stop: (() -> Unit)? = null

        /** [stop] is called when someone else takes the turn; also what to pass to [give]. */
        fun take(stop: () -> Unit) {
            val before =
                synchronized(this) {
                    val before = this.stop
                    this.stop = stop
                    before
                }
            if (before !== stop) before?.invoke()
        }

        /** Gives the turn back, if it is still the one of [stop]. */
        @Synchronized
        fun give(stop: () -> Unit) {
            if (this.stop === stop) this.stop = null
        }
    }
