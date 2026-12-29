package com.fenpo.android.core.media

import org.junit.Test
import kotlin.test.assertEquals

class SoundTurnTest {
    private val turn = SoundTurn()
    private val stopped = mutableListOf<String>()
    private val pc: () -> Unit = { stopped += "pc" }
    private val phone: () -> Unit = { stopped += "phone" }

    @Test
    fun theLaterOneEndsTheEarlier() {
        turn.take(pc)
        turn.take(pc)
        assertEquals(emptyList(), stopped)
        turn.take(phone)
        assertEquals(listOf("pc"), stopped)
        // The one that was ended gives back what it no longer has.
        turn.give(pc)
        turn.take(pc)
        assertEquals(listOf("pc", "phone"), stopped)
    }

    @Test
    fun aFinishedOneIsNotStopped() {
        turn.take(pc)
        turn.give(pc)
        turn.take(phone)
        assertEquals(emptyList(), stopped)
    }
}
