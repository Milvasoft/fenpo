package com.fenpo.android.core.connection

import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.PcStatus
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.update
import javax.inject.Inject
import javax.inject.Singleton

/** State of one connection path to the PC. */
enum class LinkState {
    OFF,
    CONNECTING,

    /** The PC answered with its `Hello`; an open channel alone is not enough. */
    CONNECTED,

    /**
     * The channel opened but the PC said nothing on it. No proof of a wrong PC: a second Fenpo copy
     * on the same PC stays silent too (device log, 18 October).
     */
    NO_ANSWER,

    /** The PC does not know this phone any more; only pairing again helps. */
    NOT_PAIRED,

    /** The Bluetooth pairing between the phone and the PC was removed. */
    BOND_LOST,
    ;

    /** What a new attempt shows: "not paired" stays until the PC answers after all. */
    internal fun trying(): LinkState = if (this == NOT_PAIRED) this else CONNECTING

    /** What a link that ended shows. */
    internal fun ended(): LinkState = if (this == NOT_PAIRED) this else OFF
}

/** What the user calls the way of the Wi-Fi channel: the same connection, over different networks. */
enum class LinkKind {
    /** Wi-Fi, or a network cable. */
    WIFI,

    /** The user's own VPN, from outside the house. */
    VPN,

    /** The phone shares its internet with the PC over a USB cable. */
    USB,

    /** The PC is on the phone's hotspot. */
    HOTSPOT,
}

/** What keeps the PC away, or one of its paths, when the user can do something about it. */
enum class ConnectionProblem { NOT_PAIRED, NEARBY_DEVICES_OFF, BOND_LOST, NO_ANSWER }

/**
 * What the UI shows about the connection: the two paths and the PC's last `Hello`.
 *
 * @property wifiKind What the Wi-Fi channel runs over; means something only while [wifi] is connected.
 * @property rssi Last signal strength of the BLE link in dBm, if measured.
 * @property pcStatus What the PC last reported about its own links to the phone.
 * @property nearbyDevicesOff The "Nearby devices" permission is missing: Fenpo connects over Wi-Fi
 *   only, and only while it is open.
 * @property quiet No path for a long time; Fenpo waits for the PC instead of trying all the time.
 */
data class ConnectionSnapshot(
    val bluetooth: LinkState = LinkState.OFF,
    val wifi: LinkState = LinkState.OFF,
    val wifiKind: LinkKind = LinkKind.WIFI,
    val remote: Hello? = null,
    val rssi: Int? = null,
    val pcStatus: PcStatus? = null,
    val nearbyDevicesOff: Boolean = false,
    val quiet: Boolean = false,
) {
    val connected: Boolean get() = bluetooth == LinkState.CONNECTED || wifi == LinkState.CONNECTED

    /** The problem to show, also next to a connection that works on one path only. */
    val problem: ConnectionProblem?
        get() =
            when {
                // Bluetooth that answers proves the pairing: its messages are sealed with the pairing's key.
                notPaired && !connected -> ConnectionProblem.NOT_PAIRED

                nearbyDevicesOff -> ConnectionProblem.NEARBY_DEVICES_OFF

                bluetooth == LinkState.BOND_LOST -> ConnectionProblem.BOND_LOST

                silent && !connected -> ConnectionProblem.NO_ANSWER

                else -> null
            }

    private val notPaired get() = bluetooth == LinkState.NOT_PAIRED || wifi == LinkState.NOT_PAIRED
    private val silent get() = bluetooth == LinkState.NO_ANSWER || wifi == LinkState.NO_ANSWER
}

/** Live connection state, written by the connection and read by screens. */
@Singleton
class ConnectionStatus
    @Inject
    constructor() {
        private val _snapshot = MutableStateFlow(ConnectionSnapshot())
        val snapshot: StateFlow<ConnectionSnapshot> = _snapshot.asStateFlow()

        internal fun update(change: (ConnectionSnapshot) -> ConnectionSnapshot) = _snapshot.update(change)
    }
