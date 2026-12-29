package com.fenpo.android.core.connection

import org.junit.Test
import kotlin.test.assertEquals

class ConnectionPolicyTest {
    private val idle =
        ConnectionFacts(
            paired = true,
            nearbyAllowed = true,
            appVisible = false,
            serviceRunning = false,
            linksRunning = false,
            bluetoothConnected = false,
        )
    private val service = idle.copy(serviceRunning = true, linksRunning = true)
    private val withoutPermission = idle.copy(nearbyAllowed = false)
    private val onlyInApp = withoutPermission.copy(linksRunning = true, appVisible = true)

    private val starts =
        listOf(
            ConnectionEvent.APP_OPENED,
            ConnectionEvent.CONNECT_ASKED,
            ConnectionEvent.BOOTED,
            ConnectionEvent.UPDATED,
            ConnectionEvent.PAIRING_CHANGED,
            ConnectionEvent.PC_APPEARED,
        )

    private fun check(
        expected: ConnectionDecision,
        event: ConnectionEvent,
        facts: ConnectionFacts,
    ) = assertEquals(expected, ConnectionPolicy.decide(event, facts), "$event with $facts")

    @Test
    fun everyOpportunityStartsTheService() =
        starts.forEach { event ->
            check(ConnectionDecision.START_SERVICE, event, idle)
            // The service lost its links: starting it again brings them back.
            check(ConnectionDecision.START_SERVICE, event, idle.copy(serviceRunning = true))
        }

    @Test
    fun aRunningServiceIsOnlyHurried() = starts.forEach { check(ConnectionDecision.HURRY, it, service) }

    @Test
    fun withoutThePermissionTheLinksRunWhileTheAppIsOpen() {
        starts.forEach {
            check(ConnectionDecision.RUN_WHILE_OPEN, it, withoutPermission.copy(appVisible = true))
            check(ConnectionDecision.NOTHING, it, withoutPermission)
        }
        check(ConnectionDecision.STOP, ConnectionEvent.APP_CLOSED, onlyInApp.copy(appVisible = false))
        // Opened again in the meantime.
        check(ConnectionDecision.NOTHING, ConnectionEvent.APP_CLOSED, onlyInApp)
    }

    @Test
    fun aGrantedPermissionMovesTheLinksIntoTheService() =
        check(ConnectionDecision.START_SERVICE, ConnectionEvent.APP_OPENED, onlyInApp.copy(nearbyAllowed = true))

    @Test
    fun closingTheAppLeavesTheServiceAlone() = check(ConnectionDecision.NOTHING, ConnectionEvent.APP_CLOSED, service)

    @Test
    fun disappearedNeverStops() {
        val event = ConnectionEvent.PC_DISAPPEARED
        check(ConnectionDecision.SLOW_BLUETOOTH, event, service)
        check(ConnectionDecision.NOTHING, event, service.copy(bluetoothConnected = true))
        check(ConnectionDecision.NOTHING, event, idle)
    }

    @Test
    fun aRemovedAssociationStops() {
        val event = ConnectionEvent.ASSOCIATION_REMOVED
        check(ConnectionDecision.STOP, event, service)
        check(ConnectionDecision.STOP, event, onlyInApp)
        check(ConnectionDecision.NOTHING, event, idle)
    }

    @Test
    fun afterDisconnectingNothingStartsByItself() {
        check(ConnectionDecision.STOP, ConnectionEvent.PAUSED, service.copy(paused = true))
        check(ConnectionDecision.STOP, ConnectionEvent.PAUSED, onlyInApp.copy(paused = true))
        starts.forEach { check(ConnectionDecision.NOTHING, it, idle.copy(paused = true, appVisible = true)) }
    }

    @Test
    fun withoutAPcNothingRuns() =
        ConnectionEvent.entries.forEach { event ->
            check(ConnectionDecision.NOTHING, event, idle.copy(paired = false, appVisible = true))
            check(ConnectionDecision.STOP, event, service.copy(paired = false))
            check(ConnectionDecision.STOP, event, onlyInApp.copy(paired = false))
        }
}
