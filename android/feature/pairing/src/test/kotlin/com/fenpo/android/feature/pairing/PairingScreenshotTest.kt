package com.fenpo.android.feature.pairing

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.platform.LocalInspectionMode
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.data.permissions.AppPermission
import com.fenpo.android.core.testing.captureScreenVariants
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.GraphicsMode

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class PairingScreenshotTest {
    @Test
    fun scanner() =
        captureScreenVariants("scanner", fixedDark = true) {
            ScannerScreen(onBack = {})
        }

    @Test
    fun scannerWithoutCamera() =
        captureScreenVariants("scanner_camera_needed", fixedDark = true) {
            ScannerScreen(onBack = {}, hint = ScannerHint.CAMERA_NEEDED)
        }

    private val steps =
        PairingStepsState(
            pcName = "BUGRA-PC",
            wifi = StepStatus.DONE,
            device = StepStatus.ACTIVE,
            bluetooth = StepStatus.QUEUED,
            permissions = StepStatus.QUEUED,
        )

    /** The state drawn in the design. */
    @Test
    fun pairingSteps() = captureScreenVariants("pairing_steps") { StillSteps(state = steps, onBack = {}) }

    @Test
    fun pairingStepsPaired() =
        captureScreenVariants("pairing_steps_paired") {
            StillSteps(state = steps.copy(device = StepStatus.DONE).bluetoothDone(), onBack = {})
        }

    /** Every permission was given before. */
    @Test
    fun pairingStepsAllDone() =
        captureScreenVariants("pairing_steps_all_done") {
            StillSteps(
                state = steps.copy(device = StepStatus.DONE).bluetoothDone().withPermissions(allGiven = true),
                onBack = {},
            )
        }

    @Test
    fun leavePairing() =
        captureScreenVariants("pairing_leave") {
            LeavePairingDialog(wifiDone = true, onStay = {}, onLeave = {})
        }

    @Test
    fun permissionsAllGiven() =
        captureScreenVariants("permissions_all_given") {
            PermissionsScreen(
                items = AppPermission.shown.map { PermissionItem(it, granted = true) },
                onBack = {},
                onFix = {},
            )
        }

    @Test
    fun pairingStepsPairedWifiOnly() =
        captureScreenVariants("pairing_steps_wifi_only") {
            StillSteps(state = steps.withoutBluetooth(WifiOnly.NEARBY_DEVICES_OFF), onBack = {})
        }

    @Test
    fun pairingStepsPhone() =
        captureScreenVariants("pairing_steps_phone") {
            val phone = steps.copy(pcName = "Galaxy S10+").withoutBluetooth(WifiOnly.PHONE)
            StillSteps(state = phone.withPermissions(allGiven = true), onBack = {})
        }

    @Test
    fun pairingStepsWaitingForAnswer() =
        captureScreenVariants("pairing_steps_waiting") {
            StillSteps(
                state = PairingStepsState(pcName = "BUGRA-PC", secondsToAnswer = 47),
                onBack = {},
            )
        }

    @Test
    fun pairingStepsFailed() =
        captureScreenVariants("pairing_steps_failed") {
            StillSteps(
                state = PairingStepsState(pcName = "BUGRA-PC").failed(PairingProblem.UNREACHABLE),
                onBack = {},
            )
        }

    @Test
    fun pairingStepsOtherKey() =
        captureScreenVariants("pairing_steps_other_key") {
            StillSteps(
                state = PairingStepsState(pcName = "BUGRA-PC").failed(PairingProblem.OTHER_KEY),
                onBack = {},
            )
        }

    @Test
    fun pairingStepsAlreadyConnected() =
        captureScreenVariants("pairing_steps_connected") {
            StillSteps(state = PairingStepsState(pcName = "BUGRA-PC").connectedAlready(), onBack = {})
        }

    @Test
    fun pairingStepsBluetoothFailed() =
        captureScreenVariants("pairing_steps_bluetooth_failed") {
            StillSteps(
                state =
                    steps.copy(
                        device = StepStatus.DONE,
                        bluetooth = StepStatus.FAILED,
                        linkError = LinkError.BLUETOOTH_FAILED,
                    ),
                onBack = {},
            )
        }

    /** Battery restriction missing; notification access given, but Android does not run the listener. */
    @Test
    fun permissionsWithAutoStart() =
        captureScreenVariants("permissions_auto_start") {
            PermissionsScreen(
                items =
                    AppPermission.shown.map {
                        PermissionItem(
                            it,
                            granted = it != AppPermission.BATTERY,
                            stopped = it == AppPermission.NOTIFICATION_ACCESS,
                        )
                    },
                onBack = {},
                onFix = {},
                autoStartBrand = "Xiaomi",
            )
        }

    /** Battery restriction missing; notification access waits for phase D. */
    @Test
    fun permissions() =
        captureScreenVariants("permissions") {
            PermissionsScreen(
                items =
                    AppPermission.shown.map {
                        PermissionItem(
                            it,
                            granted =
                                it != AppPermission.NOTIFICATION_ACCESS && it != AppPermission.BATTERY,
                        )
                    },
                onBack = {},
                onFix = {},
            )
        }

    @Composable
    private fun StillSteps(
        state: PairingStepsState,
        onBack: () -> Unit,
    ) {
        CompositionLocalProvider(
            LocalInspectionMode provides true,
        ) { PairingStepsScreen(state = state, onBack = onBack) }
    }
}
