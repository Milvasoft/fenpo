package com.fenpo.android.core.connection.pcload

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.PcSession
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.PcDrive
import com.fenpo.protocol.v1.PcLoad
import kotlinx.coroutines.CoroutineStart
import kotlinx.coroutines.flow.toList
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class PcLoadsTest {
    private val messenger = PcMessenger()

    @Test
    fun nonsenseFromThePcStaysInRange() {
        val state =
            PcLoadState.of(
                PcLoad(
                    processor_percent = 4000,
                    memory_used = 50,
                    memory_total = 20,
                    drives =
                        List(40) { PcDrive("D$it:", free = -1, total = 10) } +
                            PcDrive("Z:", free = 5, total = 0),
                    battery_percent = 130,
                    uptime_seconds = -5,
                ),
            )
        assertEquals(100, state.processorPercent)
        assertEquals(20, state.memoryUsed)
        assertEquals(100, state.memoryPercent)
        assertEquals(12, state.drives.size)
        assertEquals(100, state.drives.first().usedPercent)
        assertEquals(100, state.batteryPercent)
        assertEquals(0, state.uptimeMinutes)
        assertEquals(0, PcLoadState.of(PcLoad()).memoryPercent)
        assertNull(PcLoadState.of(PcLoad()).batteryPercent)
    }

    @Test
    fun asksWhileSomebodyLooksAndSaysWhenItStops() =
        runTest {
            val asked = mutableListOf<Boolean>()
            val session =
                PcSession(LinkPath.WIFI, ConnectionStatus(), { body, _ ->
                    if (body is Envelope.Body.PcLoadRequest) asked += body.value.stop
                    1L
                }, {})
            val hello = Hello(capabilities = listOf(Capability.CAPABILITY_PC_LOAD))
            session.onEnvelope(Envelope(body = Envelope.Body.Hello(hello)))
            messenger.onSession(LinkPath.WIFI, session)
            val shown = mutableListOf<PcLoadState?>()
            val looking = launch(start = CoroutineStart.UNDISPATCHED) { PcLoads(messenger).watch().toList(shown) }
            runCurrent()
            assertEquals(listOf(false), asked)
            messenger.deliver(Envelope(body = Envelope.Body.PcLoad(PcLoad(processor_percent = 30))), LinkPath.WIFI)
            runCurrent()
            assertEquals(30, shown.last()?.processorPercent)

            advanceTimeBy(9_000)
            assertNull(shown.last(), "Nothing new for too long")
            advanceTimeBy(25_000)
            assertEquals(3, asked.size)
            assertTrue(asked.none { it })

            looking.cancel()
            runCurrent()
            assertTrue(asked.last())
        }
}
