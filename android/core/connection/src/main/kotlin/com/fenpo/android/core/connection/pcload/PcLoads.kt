package com.fenpo.android.core.connection.pcload

import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PcLoad
import com.fenpo.protocol.v1.PcLoadRequest
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.mapNotNull
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.math.roundToInt
import kotlin.time.Duration.Companion.seconds

/**
 * How busy the PC is, checked and ready to draw.
 *
 * @property batteryPercent `null` on a PC without a battery.
 */
data class PcLoadState(
    val processorPercent: Int,
    val memoryUsed: Long,
    val memoryTotal: Long,
    val drives: List<Drive> = emptyList(),
    val batteryPercent: Int? = null,
    val charging: Boolean = false,
    val uptimeMinutes: Long = 0,
) {
    data class Drive(
        val name: String,
        val free: Long,
        val total: Long,
    ) {
        val usedPercent: Int get() = percentOf(total - free, total)
    }

    val memoryPercent: Int get() = percentOf(memoryUsed, memoryTotal)

    companion object {
        /** What the PC says, within what can be. */
        fun of(load: PcLoad): PcLoadState {
            val memory = load.memory_total.coerceAtLeast(0)
            return PcLoadState(
                processorPercent = load.processor_percent.coerceIn(0, 100),
                memoryUsed = load.memory_used.coerceIn(0, memory),
                memoryTotal = memory,
                drives =
                    load.drives
                        .filter { it.total > 0 && it.name.isNotBlank() }
                        .take(MOST_DRIVES)
                        .map { Drive(it.name.trim().take(LONGEST_NAME), it.free.coerceIn(0, it.total), it.total) },
                batteryPercent = load.battery_percent?.coerceIn(0, 100),
                charging = load.charging,
                uptimeMinutes = load.uptime_seconds.coerceAtLeast(0) / 60,
            )
        }

        private fun percentOf(
            part: Long,
            whole: Long,
        ): Int = if (whole <= 0) 0 else (part * 100.0 / whole).roundToInt()

        private const val MOST_DRIVES = 12
        private const val LONGEST_NAME = 24
    }
}

/** Asks the PC how busy it is while somebody looks (`CAPABILITY_PC_LOAD`); it measures nothing otherwise. */
@Singleton
class PcLoads
    @Inject
    constructor(
        private val messenger: PcMessenger,
    ) {
        /** Collect while it is on the screen: that is what keeps the PC measuring. `null` while it says nothing. */
        fun watch(): Flow<PcLoadState?> =
            channelFlow {
                messenger.capabilities
                    .map { Capability.CAPABILITY_PC_LOAD in it }
                    .distinctUntilChanged()
                    .collectLatest { offered ->
                        send(null)
                        if (offered) follow { send(it) }
                    }
            }

        private suspend fun follow(show: suspend (PcLoadState?) -> Unit) =
            try {
                coroutineScope {
                    val loads = Channel<PcLoadState>(Channel.CONFLATED)
                    launch {
                        messenger.incoming
                            .mapNotNull { (it.body as? Envelope.Body.PcLoad)?.value }
                            .conflate()
                            .collect { loads.send(PcLoadState.of(it)) }
                    }
                    launch { messenger.newSessions(Capability.CAPABILITY_PC_LOAD).collectLatest { keepAsking() } }
                    while (true) show(withTimeoutOrNull(OUTDATED) { loads.receive() })
                }
            } finally {
                withContext(NonCancellable) { ask(stop = true) }
            }

        private suspend fun keepAsking() {
            while (true) {
                ask()
                delay(AGAIN)
            }
        }

        private suspend fun ask(stop: Boolean = false) =
            messenger.send(Envelope.Body.PcLoadRequest(PcLoadRequest(stop = stop)), Capability.CAPABILITY_PC_LOAD)

        private companion object {
            /** The PC stops 40 seconds after the last request. */
            val AGAIN = 15.seconds

            /** It comes every two seconds; older numbers are no longer true. */
            val OUTDATED = 8.seconds
        }
    }
