package com.fenpo.android.core.connection.commands

import android.util.Log
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PcCommand
import com.fenpo.protocol.v1.PcCommandOutcome
import com.fenpo.protocol.v1.PcCommandResult
import com.fenpo.protocol.v1.RunPcCommand
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.withTimeoutOrNull
import java.util.concurrent.ConcurrentHashMap
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.seconds

/**
 * Commands the PC's user defined in Fenpo, run from the phone (pc_command.proto). The phone knows
 * their names only; what a command does is defined and kept on the PC.
 */
@Singleton
class PcCommands
    @Inject
    constructor(
        private val messenger: PcMessenger,
    ) : PcFeature {
        private val _commands = MutableStateFlow<List<PcCommand>>(emptyList())

        /** The PC's list as last received; it can only be used while the PC is connected. */
        val commands: StateFlow<List<PcCommand>> = _commands.asStateFlow()

        private val waiting = ConcurrentHashMap<String, CompletableDeferred<PcCommandResult>>()

        override suspend fun run() {
            try {
                messenger.incoming.collect { envelope ->
                    when (val body = envelope.body) {
                        is Envelope.Body.PcCommandList -> _commands.value = shown(body.value.commands)
                        is Envelope.Body.PcCommandResult -> waiting.remove(body.value.id)?.complete(body.value)
                        else -> Unit
                    }
                }
            } finally {
                // The next PC has its own.
                _commands.value = emptyList()
            }
        }

        /** Within what fits a screen; the PC allows 20 commands with 40 letters. */
        private fun shown(commands: List<PcCommand>) =
            commands
                .filter { it.id.isNotEmpty() && it.name.isNotBlank() }
                .distinctBy { it.id }
                .take(MOST)
                .map { it.copy(name = it.name.trim().take(LONGEST_NAME)) }

        /**
         * Runs the command with [id] on the PC.
         *
         * @return `null` when the PC is not connected or did not answer.
         */
        suspend fun run(id: String): PcCommandOutcome? {
            val answer = CompletableDeferred<PcCommandResult>()
            waiting[id] = answer
            try {
                val request = Envelope.Body.RunPcCommand(RunPcCommand(id = id))
                if (!messenger.send(request, Capability.CAPABILITY_PC_COMMANDS)) return null
                val outcome = withTimeoutOrNull(ANSWER_TIMEOUT) { answer.await() }?.outcome
                Log.i(TAG, "Command on the PC: ${outcome ?: "no answer"}")
                return outcome
            } finally {
                waiting.remove(id, answer)
            }
        }

        private companion object {
            const val TAG = "FenpoCommands"
            const val MOST = 100
            const val LONGEST_NAME = 80
            val ANSWER_TIMEOUT = 15.seconds
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class PcCommandsModule {
    @Binds
    @IntoSet
    abstract fun feature(commands: PcCommands): PcFeature
}
