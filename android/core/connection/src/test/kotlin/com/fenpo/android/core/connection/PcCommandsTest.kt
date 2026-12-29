package com.fenpo.android.core.connection

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.commands.PcCommands
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.PcCommand
import com.fenpo.protocol.v1.PcCommandList
import com.fenpo.protocol.v1.PcCommandOutcome
import com.fenpo.protocol.v1.PcCommandResult
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.time.Duration.Companion.seconds

@RunWith(AndroidJUnit4::class)
class PcCommandsTest {
    private val messenger = PcMessenger()
    private val commands = PcCommands(messenger)

    /** A Bluetooth session to a PC that offers [capabilities]; [answer] says what comes back for a request. */
    private suspend fun connect(
        capabilities: List<Capability>,
        answer: (Envelope.Body) -> Envelope.Body? = { null },
    ) {
        val session =
            PcSession(
                LinkPath.BLUETOOTH,
                ConnectionStatus(),
                transport = { body, _ ->
                    answer(
                        body,
                    )?.let { messenger.deliver(Envelope(id = 9, reply_to = 5, body = it), LinkPath.BLUETOOTH) }
                    5L
                },
                onAddresses = {},
            )
        session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(Hello(capabilities = capabilities))))
        messenger.onSession(LinkPath.BLUETOOTH, session)
    }

    @Test
    fun runsACommandAndHearsHowItWent() =
        runBlocking {
            connect(listOf(Capability.CAPABILITY_PC_COMMANDS)) { body ->
                val id = (body as Envelope.Body.RunPcCommand).value.id
                val outcome = PcCommandOutcome.PC_COMMAND_OUTCOME_LOCKED
                Envelope.Body.PcCommandResult(PcCommandResult(id = id, outcome = outcome))
            }
            val feature = launch(Dispatchers.Default) { commands.run() }
            withTimeout(10.seconds) { messenger.incomingListeners.first { it > 0 } }
            assertEquals(PcCommandOutcome.PC_COMMAND_OUTCOME_LOCKED, commands.run("backup"))
            feature.cancel()
        }

    @Test
    fun aNewListReplacesTheOldOneAndGoesWithThePc() =
        runBlocking {
            val feature = launch(Dispatchers.Default) { commands.run() }
            withTimeout(10.seconds) { messenger.incomingListeners.first { it > 0 } }
            for (names in listOf(listOf("a", "b"), listOf("c"))) {
                val list = PcCommandList(commands = names.map { PcCommand(id = it, name = it) })
                messenger.deliver(Envelope(id = 1, body = Envelope.Body.PcCommandList(list)), LinkPath.BLUETOOTH)
                withTimeout(10.seconds) { commands.commands.first { now -> now.map { it.id } == names } }
            }
            feature.cancel()
            feature.join()
            assertEquals(emptyList(), commands.commands.value)
        }

    @Test
    fun aPcWithoutCommandsIsNotAsked() =
        runBlocking {
            connect(listOf(Capability.CAPABILITY_CLIPBOARD)) { error("Sent $it") }
            assertNull(commands.run("backup"))
        }
}
