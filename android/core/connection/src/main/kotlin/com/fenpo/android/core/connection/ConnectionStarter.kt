package com.fenpo.android.core.connection

import android.app.Activity
import android.app.Application
import android.content.BroadcastReceiver
import android.content.Context
import android.os.Bundle
import android.util.Log
import com.fenpo.android.core.connection.transfer.PcShareShortcut
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.settings.SettingsRepository
import dagger.Lazy
import dagger.hilt.EntryPoint
import dagger.hilt.InstallIn
import dagger.hilt.android.EntryPointAccessors
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import kotlinx.coroutines.CoroutineExceptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.NonCancellable
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.seconds

/** Carries out what [ConnectionPolicy] decides. Used on the main thread only. */
@Singleton
class ConnectionStarter
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val pairedPcRepository: PairedPcRepository,
        private val status: ConnectionStatus,
        private val settingsRepository: SettingsRepository,
        // Built with all features on the first event, not when the application object is.
        private val connection: Lazy<PcConnection>,
    ) {
        private val scope =
            CoroutineScope(
                SupervisorJob() + Dispatchers.Main.immediate +
                    CoroutineExceptionHandler { _, e -> Log.w(TAG, "Connection event failed: ${e.message}") },
            )

        /** Events are handled one after the other, in the order they came. */
        private val turn = Mutex()
        private var startedActivities = 0
        private var closing: Job? = null

        /** Connects whenever a Fenpo screen comes to the front. */
        fun watch(application: Application) = application.registerActivityLifecycleCallbacks(Screens())

        /** Call after a PC was paired, linked over Bluetooth or forgotten. */
        fun pairingChanged() {
            scope.launch {
                // Who pairs wants to be connected.
                settingsRepository.setConnectionPaused(false)
                onEvent(ConnectionEvent.PAIRING_CHANGED)
            }
        }

        /** The user asked for a connection: start it, or try both paths now instead of after the wait. */
        fun connectNow() {
            scope.launch {
                settingsRepository.setConnectionPaused(false)
                onEvent(ConnectionEvent.CONNECT_ASKED)
            }
        }

        /** The user disconnects; Fenpo stays away from the PC, also after a restart, until [connectNow]. */
        fun disconnect() {
            scope.launch {
                settingsRepository.setConnectionPaused(true)
                leave()
                // "Connect now" may have come in between.
                if (settingsRepository.settings.first().connectionPaused) onEvent(ConnectionEvent.PAUSED)
            }
        }

        /** Uses another paired PC; what runs with the one until now ends first. */
        fun usePc(id: String) {
            scope.launch {
                if (pairedPcRepository.pairedPc.first()?.id != id) changePc { pairedPcRepository.use(id) }
            }
        }

        /**
         * Lets go of the PC in use, then lets [change] store another one or none, and connects to what is in
         * use then. No event can start the connection to the old one in between.
         */
        suspend fun changePc(change: suspend () -> Unit) =
            withContext(NonCancellable + Dispatchers.Main.immediate) {
                turn.withLock {
                    connection.get().leavePc()
                    change()
                }
                pairedPcRepository.pairedPc.first()?.let { PcShareShortcut.publish(context, it.name) }
                    ?: PcShareShortcut.remove(context)
                pairingChanged()
            }

        /** See [PcConnection.leave]; takes a second at most. */
        internal suspend fun leave() = connection.get().leave()

        /** A PC came near or went away. Another paired one than the one in use changes nothing. */
        internal fun onPresence(
            event: ConnectionEvent,
            associationId: Int,
            address: String?,
        ) {
            scope.launch {
                val inUse = pairedPcRepository.pairedPc.first()?.id
                val others = pairedPcRepository.pcs.first().filter { it.id != inUse }
                if (!isUsed(others, associationId, address)) onEvent(event)
            }
        }

        /** An association is gone; only the paired PC's own one matters, not an outdated one Fenpo dropped. */
        internal fun associationRemoved(associationId: Int) {
            scope.launch {
                if (pairedPcRepository.pairedPc.first()?.associationId == associationId) {
                    onEvent(ConnectionEvent.ASSOCIATION_REMOVED)
                }
            }
        }

        internal fun onEvent(event: ConnectionEvent): Job =
            scope.launch {
                turn.withLock {
                    val paused = settingsRepository.settings.first().connectionPaused
                    val facts = facts(pairedPcRepository.pairedPc.first() != null, paused)
                    val decision = ConnectionPolicy.decide(event, facts)
                    Log.i(TAG, "$event: $decision")
                    carryOut(decision, facts)
                }
            }

        private fun facts(
            paired: Boolean,
            paused: Boolean,
        ) = ConnectionFacts(
            paired = paired,
            paused = paused,
            nearbyAllowed = ConnectionService.mayStart(context),
            appVisible = startedActivities > 0,
            serviceRunning = ConnectionService.inForeground,
            linksRunning = connection.get().running,
            bluetoothConnected = status.snapshot.value.bluetooth == LinkState.CONNECTED,
        )

        private fun carryOut(
            decision: ConnectionDecision,
            facts: ConnectionFacts,
        ) {
            when (decision) {
                ConnectionDecision.START_SERVICE -> {
                    val started = ConnectionService.start(context)
                    // Refused: at least connect while the user looks at Fenpo.
                    if (!started && facts.appVisible) connection.get().start(facts.nearbyAllowed)
                }

                ConnectionDecision.RUN_WHILE_OPEN, ConnectionDecision.HURRY -> {
                    connection.get().start(facts.nearbyAllowed)
                }

                ConnectionDecision.SLOW_BLUETOOTH -> {
                    connection.get().slowBluetooth()
                }

                ConnectionDecision.STOP -> {
                    if (facts.serviceRunning) ConnectionService.stop(context) else connection.get().stop()
                }

                ConnectionDecision.NOTHING -> {
                    Unit
                }
            }
        }

        private inner class Screens : Application.ActivityLifecycleCallbacks {
            override fun onActivityStarted(activity: Activity) {
                startedActivities++
                closing?.cancel()
            }

            override fun onActivityResumed(activity: Activity) {
                onEvent(ConnectionEvent.APP_OPENED)
            }

            override fun onActivityStopped(activity: Activity) {
                startedActivities--
                if (startedActivities > 0) return
                closing =
                    scope.launch {
                        // A rotated screen stops and starts again.
                        delay(CLOSED_AFTER)
                        onEvent(ConnectionEvent.APP_CLOSED)
                    }
            }

            override fun onActivityCreated(
                activity: Activity,
                savedInstanceState: Bundle?,
            ) = Unit

            override fun onActivityPaused(activity: Activity) = Unit

            override fun onActivitySaveInstanceState(
                activity: Activity,
                outState: Bundle,
            ) = Unit

            override fun onActivityDestroyed(activity: Activity) = Unit
        }

        private companion object {
            const val TAG = "FenpoConnection"
            val CLOSED_AFTER = 3.seconds
        }
    }

/** Gives the system's entry points into Fenpo (receivers, companion service) the [ConnectionStarter]. */
@EntryPoint
@InstallIn(SingletonComponent::class)
interface ConnectionStarterEntryPoint {
    fun connectionStarter(): ConnectionStarter
}

internal fun connectionStarter(context: Context): ConnectionStarter =
    EntryPointAccessors
        .fromApplication(context.applicationContext, ConnectionStarterEntryPoint::class.java)
        .connectionStarter()

/** Handles [event] and keeps the process alive until that is done. */
internal fun BroadcastReceiver.handle(
    context: Context,
    event: ConnectionEvent,
) {
    val result = goAsync()
    connectionStarter(context).onEvent(event).invokeOnCompletion { result.finish() }
}
