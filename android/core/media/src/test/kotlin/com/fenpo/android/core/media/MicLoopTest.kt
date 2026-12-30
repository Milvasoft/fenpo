package com.fenpo.android.core.media

import org.junit.Test
import kotlin.math.PI
import kotlin.math.sin
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class MicLoopTest {
    private val packets = mutableListOf<ByteArray>()
    private val levels = mutableListOf<Float>()
    private val opened = mutableListOf<Boolean>()
    private var closed = 0
    private var clock = 1_000L
    private var there = true

    private inner class Source : MicSource {
        override fun read(
            buffer: ByteArray,
            offset: Int,
            length: Int,
        ): Int {
            if (!there) return -1
            // Phones give what they have, not what is asked for.
            val part = minOf(length, 700)
            buffer.fill(1, offset, offset + part)
            return part
        }

        override fun close() {
            closed++
        }
    }

    private val loop =
        MicLoop(
            open = { raw ->
                opened += raw
                if (there) Source() else null
            },
            onPacket = packets::add,
            onLevel = levels::add,
            pause = { clock += it },
            now = { clock },
        )

    @Test
    fun aPacketIsTwentyMillisecondsWhateverThePhoneGives() {
        repeat(3) { assertTrue(loop.step()) }
        assertEquals(listOf(1920, 1920, 1920), packets.map { it.size })
        assertTrue(packets.all { packet -> packet.all { it == 1.toByte() } })
        assertEquals(listOf(false), opened, "Opened once")
    }

    @Test
    fun mutedTheMicrophoneIsOffAndSilenceKeepsThePace() {
        loop.step()
        loop.quiet = true
        val start = clock
        repeat(50) { assertTrue(loop.step()) }
        assertEquals(1, closed)
        assertEquals(1_000, clock - start)
        assertEquals(51, packets.size)
        assertTrue(packets.last().all { it == 0.toByte() })
        assertEquals(0f, levels.last())

        loop.quiet = false
        loop.step()
        assertEquals(1.toByte(), packets.last().first())
        assertEquals(2, opened.size)
    }

    @Test
    fun afterALongBreakNothingIsCaughtUp() {
        loop.quiet = true
        loop.step()
        clock += 60_000
        val before = clock
        loop.step()
        assertEquals(20, clock - before)
    }

    @Test
    fun rawSoundOpensTheMicrophoneAnew() {
        loop.step()
        loop.raw = true
        loop.step()
        loop.step()
        assertEquals(listOf(false, true), opened)
        assertEquals(1, closed)
    }

    @Test
    fun aMicrophoneThatIsGoneForAMomentComesBack() {
        loop.step()
        there = false
        repeat(10) { assertTrue(loop.step()) }
        there = true
        assertTrue(loop.step())
        assertEquals(1.toByte(), packets.last().first())
        assertEquals(12, packets.size)

        there = false
        repeat(MicLoop.MOST_FAILURES - 1) { assertTrue(loop.step()) }
        assertFalse(loop.step(), "A second without it is the end")
    }

    @Test
    fun theLevelFollowsTheEar() {
        fun tone(loud: Double): ByteArray {
            val pcm = ByteArray(1920)
            for (index in 0 until 960) {
                val sample = (sin(2 * PI * index / 48) * loud * 32_767).toInt()
                pcm[index * 2] = sample.toByte()
                pcm[index * 2 + 1] = (sample shr 8).toByte()
            }
            return pcm
        }
        assertEquals(0f, MicLevel.of(ByteArray(1920)))
        assertEquals(0f, MicLevel.of(ByteArray(0)))
        assertEquals(0f, MicLevel.of(tone(0.001)))
        assertEquals(1f, MicLevel.of(tone(1.0)))
        val quiet = MicLevel.of(tone(0.02))
        val speech = MicLevel.of(tone(0.15))
        assertTrue(quiet in 0.2f..0.5f, "$quiet")
        assertTrue(speech in 0.6f..0.9f, "$speech")
    }

    @Test
    fun theMeterRisesAtOnceAndFallsSlowly() {
        assertEquals(0.9f, MicLevel.shown(0.1f, 0.9f))
        assertEquals(0.78f, MicLevel.shown(0.9f, 0f), 0.001f)
        assertEquals(0f, MicLevel.shown(0.05f, 0f))
    }
}
