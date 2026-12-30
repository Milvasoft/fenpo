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

    private val ranked = NetworkChoice<String> { if (it.startsWith("vpn")) 1 else 0 }

    @Test
    fun aVpnIsOnlyUsedWithoutAWifi() {
        ranked.onAvailable("vpn", linked = false)
        assertEquals("vpn", ranked.current.value)
        ranked.onAvailable("wifi", linked = false)
        assertEquals("wifi", ranked.current.value)
        ranked.onAvailable("vpn2", linked = false)
        assertEquals("wifi", ranked.current.value)
        ranked.onLost("wifi")
        assertEquals("vpn2", ranked.current.value)
    }

    @Test
    fun aWifiWithoutThePcLeavesALinkOverTheVpnAlone() {
        ranked.onAvailable("vpn", linked = false)
        ranked.onAvailable("cafe", linked = true)
        assertEquals("vpn", ranked.current.value)
        assertEquals(listOf("cafe"), ranked.betterThan("vpn"))
        assertEquals(emptyList(), ranked.betterThan("cafe"))

        ranked.prefer("cafe")
        assertEquals("cafe", ranked.current.value)
        ranked.prefer("gone")
        assertEquals("cafe", ranked.current.value)
    }

    @Test
    fun everyWayHasItsTurnBeforeTheWait() {
        ranked.onAvailable("wifi", linked = false)
        ranked.onAvailable("vpn", linked = false)
        assertEquals(false, ranked.isLast("wifi"))
        ranked.tryNext("wifi")
        assertEquals("vpn", ranked.current.value)
        assertEquals(true, ranked.isLast("vpn"))
        ranked.tryNext("vpn")
        assertEquals("wifi", ranked.current.value)
    }

    @Test
    fun knowsWhichNetworksAreNewer() {
        val choice = NetworkChoice<String> { if (it == "vpn") 1 else 0 }
        listOf("old", "vpn", "new").forEach { choice.onAvailable(it, linked = true) }
        assertEquals(listOf("new"), choice.newerThan("old"))
        assertEquals(emptyList(), choice.newerThan("new"))
        assertEquals(emptyList(), choice.newerThan("gone"))
        choice.onLost("new")
        assertEquals(emptyList(), choice.newerThan("old"))
    }
}
