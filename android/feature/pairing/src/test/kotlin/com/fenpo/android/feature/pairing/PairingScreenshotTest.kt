package com.fenpo.android.feature.pairing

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
    fun pairingSteps() = captureScreenVariants("pairing_steps") { PairingStepsScreen(state = steps, onBack = {}) }

    @Test
    fun pairingStepsPaired() =
        captureScreenVariants("pairing_steps_paired") {
            PairingStepsScreen(state = steps.copy(device = StepStatus.DONE).bluetoothDone(), onBack = {})
        }

    @Test
    fun pairingStepsPairedWifiOnly() =
        captureScreenVariants("pairing_steps_wifi_only") {
            PairingStepsScreen(state = steps.withoutBluetooth(WifiOnly.NEARBY_DEVICES_OFF), onBack = {})
        }

    @Test
    fun pairingStepsWaitingForAnswer() =
        captureScreenVariants("pairing_steps_waiting") {
            PairingStepsScreen(
                state = PairingStepsState(pcName = "BUGRA-PC", secondsToAnswer = 47),
                onBack = {},
            )
        }

    @Test
    fun pairingStepsFailed() =
        captureScreenVariants("pairing_steps_failed") {
            PairingStepsScreen(
                state = PairingStepsState(pcName = "BUGRA-PC").failed(PairingProblem.UNREACHABLE),
                onBack = {},
            )
        }

    @Test
    fun pairingStepsOtherKey() =
        captureScreenVariants("pairing_steps_other_key") {
            PairingStepsScreen(
                state = PairingStepsState(pcName = "BUGRA-PC").failed(PairingProblem.OTHER_KEY),
                onBack = {},
            )
        }

    @Test
    fun pairingStepsAlreadyConnected() =
        captureScreenVariants("pairing_steps_connected") {
            PairingStepsScreen(state = PairingStepsState(pcName = "BUGRA-PC").connectedAlready(), onBack = {})
        }

    @Test
    fun pairingStepsBluetoothFailed() =
        captureScreenVariants("pairing_steps_bluetooth_failed") {
            PairingStepsScreen(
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
}
