package com.fenpo.android.core.connection

/** Something that may start, hurry or stop the connection. */
internal enum class ConnectionEvent {
    /** A Fenpo screen came to the front, or the user asked for a connection. */
    APP_OPENED,

    /** The last Fenpo screen went away. */
    APP_CLOSED,
    BOOTED,
    UPDATED,

    /** A PC was paired, got its Bluetooth link or was forgotten. */
    PAIRING_CHANGED,
    PC_APPEARED,
    PC_DISAPPEARED,

    /** The paired PC's companion association was removed, e.g. in Android's settings. */
    ASSOCIATION_REMOVED,
}

/**
 * What [ConnectionPolicy] decides on.
 *
 * @property nearbyAllowed The "Nearby devices" permission, which the foreground service needs.
 * @property linksRunning [PcConnection] runs, in the service or only while the app is open.
 */
internal data class ConnectionFacts(
    val paired: Boolean,
    val nearbyAllowed: Boolean,
    val appVisible: Boolean,
    val serviceRunning: Boolean,
    val linksRunning: Boolean,
    val bluetoothConnected: Boolean,
)

internal enum class ConnectionDecision {
    START_SERVICE,

    /** Links without the service, until the app is closed. */
    RUN_WHILE_OPEN,

    /** Already running: try again now instead of after the wait. */
    HURRY,
    SLOW_BLUETOOTH,
    STOP,
    NOTHING,
}

/**
 * When the connection starts and stops (docs/ANDROID.md §2): it starts at every opportunity while a
 * PC is paired and stops only when the PC is forgotten or its association removed. "Disappeared" is
 * a hint about Bluetooth only; the PC is often still there on Wi-Fi.
 */
internal object ConnectionPolicy {
    fun decide(
        event: ConnectionEvent,
        facts: ConnectionFacts,
    ): ConnectionDecision =
        when {
            !facts.paired || event == ConnectionEvent.ASSOCIATION_REMOVED -> {
                if (facts.serviceRunning || facts.linksRunning) ConnectionDecision.STOP else ConnectionDecision.NOTHING
            }

            event == ConnectionEvent.APP_CLOSED -> {
                val onlyInApp = facts.linksRunning && !facts.serviceRunning
                if (onlyInApp && !facts.appVisible) ConnectionDecision.STOP else ConnectionDecision.NOTHING
            }

            event == ConnectionEvent.PC_DISAPPEARED -> {
                val searching = facts.linksRunning && !facts.bluetoothConnected
                if (searching) ConnectionDecision.SLOW_BLUETOOTH else ConnectionDecision.NOTHING
            }

            facts.nearbyAllowed && !(facts.serviceRunning && facts.linksRunning) -> {
                ConnectionDecision.START_SERVICE
            }

            facts.linksRunning -> {
                ConnectionDecision.HURRY
            }

            facts.appVisible -> {
                ConnectionDecision.RUN_WHILE_OPEN
            }

            else -> {
                ConnectionDecision.NOTHING
            }
        }
}
