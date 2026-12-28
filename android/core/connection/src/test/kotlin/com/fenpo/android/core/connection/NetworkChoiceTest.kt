package com.fenpo.android.core.connection

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class NetworkChoiceTest {
    private val networks = NetworkChoice<String>()

    @Test
    fun aNewNetworkDoesNotTakeOverAWorkingLink() {
        networks.onAvailable("wifi", linked = false)
        networks.onAvailable("ethernet", linked = true)
        assertEquals("wifi", networks.current.value)

        networks.onLost("wifi")
        assertEquals("ethernet", networks.current.value)
    }

    @Test
    fun withoutALinkTheNewNetworkIsTried() {
        networks.onAvailable("wifi", linked = false)
        networks.onAvailable("ethernet", linked = false)
        assertEquals("ethernet", networks.current.value)
    }

    @Test
    fun losingAnotherNetworkChangesNothing() {
        networks.onAvailable("wifi", linked = false)
        networks.onAvailable("ethernet", linked = true)
        networks.onLost("ethernet")
        assertEquals("wifi", networks.current.value)
        networks.onLost("wifi")
        assertNull(networks.current.value)
    }

    @Test
    fun anUnreachablePcIsTriedOnTheOtherNetworks() {
        networks.onAvailable("wifi", linked = false)
        networks.tryNext("wifi")
        assertEquals("wifi", networks.current.value)

        networks.onAvailable("ethernet", linked = false)
        networks.tryNext("ethernet")
        assertEquals("wifi", networks.current.value)
        // A late report about a network that is no longer in use.
        networks.tryNext("ethernet")
        assertEquals("wifi", networks.current.value)
    }
}
