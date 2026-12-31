package com.fenpo.android.feature.pairing

import com.fenpo.android.core.pairing.PairingError
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PairingStepsTest {
    private val looking = PairingStepsState(pcName = "BUGRA-PC")

    @Test
    fun wifiIsEnoughWhenBluetoothIsNotAllowed() {
        val done = looking.wifiDone("BUGRA-PC", bluetoothAllowed = false)

        assertTrue(done.paired)
        assertEquals(WifiOnly.NEARBY_DEVICES_OFF, done.wifiOnly)
        assertEquals(StepStatus.SKIPPED, done.device)
        assertEquals(StepStatus.SKIPPED, done.bluetooth)
        assertEquals(StepStatus.ACTIVE, done.permissions)
    }

    @Test
    fun bluetoothFollowsWifi() {
        val done = looking.copy(secondsToAnswer = 12).wifiDone("Masa", bluetoothAllowed = true)

        assertFalse(done.paired)
        assertEquals("Masa", done.pcName)
        assertEquals(StepStatus.ACTIVE, done.device)
        assertNull(done.secondsToAnswer)
    }

    @Test
    fun aFailedBondCanBeSkipped() {
        val failed =
            looking
                .wifiDone("BUGRA-PC", bluetoothAllowed = true)
                .copy(
                    device = StepStatus.DONE,
                    bluetooth = StepStatus.FAILED,
                    linkError = LinkError.BLUETOOTH_FAILED,
                )
        val skipped = failed.withoutBluetooth(WifiOnly.SKIPPED)

        assertTrue(skipped.paired)
        assertNull(skipped.linkError)
        assertEquals(StepStatus.DONE, skipped.device, "What was done stays done")
        assertEquals(StepStatus.SKIPPED, skipped.bluetooth)

        val again = failed.retryingLink()
        assertEquals(StepStatus.ACTIVE, again.device)
        assertEquals(StepStatus.QUEUED, again.bluetooth)
    }

    @Test
    fun onlyARunningStepIsWorthAQuestion() {
        val linking = looking.wifiDone("BUGRA-PC", bluetoothAllowed = true)

        assertTrue(looking.running)
        assertTrue(linking.running)
        assertFalse(looking.failed(PairingProblem.UNREACHABLE).running)
        assertFalse(linking.copy(linkError = LinkError.NOT_ASSOCIATED).running)
        assertFalse(linking.bluetoothDone().running)
        assertFalse(looking.connectedAlready().running)
    }

    @Test
    fun permissionsGivenBeforeLeaveNothingToDo() {
        val done = looking.wifiDone("BUGRA-PC", bluetoothAllowed = true).bluetoothDone()

        assertEquals(StepStatus.DONE, done.withPermissions(allGiven = true).permissions)
        assertEquals(StepStatus.ACTIVE, done.withPermissions(allGiven = false).permissions)
        assertEquals(StepStatus.QUEUED, looking.withPermissions(allGiven = true).permissions, "Not before pairing")
    }

    @Test
    fun aNewAttemptForgetsTheOldOne() {
        val again = looking.failed(PairingProblem.UNREACHABLE).looking()
        assertEquals(looking, again)
        assertEquals(looking, looking.connectedAlready().looking())
    }

    @Test
    fun onlyAnUnusedCodeIsTriedAgain() {
        // The PC uses a code up with its first request, whatever the answer is.
        val again = PairingError.entries.filter { PairingProblem.of(it).fix == PairingFix.TRY_AGAIN }
        assertEquals(listOf(PairingError.UNREACHABLE), again)
    }

    @Test
    fun unreachableNamesWhatThePhoneKnows() {
        val unreachable = PairingError.UNREACHABLE
        assertEquals(PairingProblem.NO_WIFI, PairingProblem.of(unreachable, onWifi = false))
        assertEquals(
            PairingProblem.LOCAL_NETWORK_OFF,
            PairingProblem.of(unreachable, onWifi = true, localNetworkAllowed = false),
        )
        assertEquals(PairingProblem.REJECTED, PairingProblem.of(PairingError.REJECTED_BY_USER, onWifi = false))
    }
}
