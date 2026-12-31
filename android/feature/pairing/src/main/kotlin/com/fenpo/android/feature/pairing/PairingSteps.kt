package com.fenpo.android.feature.pairing

import com.fenpo.android.core.pairing.PairingError

/** Progress of one pairing step. */
enum class StepStatus {
    DONE,
    ACTIVE,
    QUEUED,
    FAILED,

    /** Left out by the user or for a missing permission; the pairing works without it. */
    SKIPPED,
}

/** Why a Bluetooth step failed. */
enum class LinkError {
    /** Bluetooth is off on this phone. */
    BLUETOOTH_OFF,

    /** The companion dialog was closed, or it found no Fenpo PC nearby. */
    NOT_ASSOCIATED,

    /** The first BLE connection or the bond did not complete. */
    BLUETOOTH_FAILED,
}

/** What the main button offers when the Wi‑Fi step failed. */
enum class PairingFix {
    /** The PC was not reached, so the code is still unused. */
    TRY_AGAIN,

    /** The PC used the code up with its answer; only a new one helps. */
    NEW_CODE,
    WIFI_SETTINGS,
    APP_SETTINGS,
}

/** Why the Wi‑Fi step failed: what the PC or the network said, and what the phone knows itself. */
enum class PairingProblem(
    val fix: PairingFix,
) {
    /** The PC was not reached and the phone is on no Wi‑Fi. */
    NO_WIFI(PairingFix.WIFI_SETTINGS),

    /** The PC was not reached and Android keeps Fenpo off the local network (Android 17). */
    LOCAL_NETWORK_OFF(PairingFix.APP_SETTINGS),
    UNREACHABLE(PairingFix.TRY_AGAIN),
    CERTIFICATE_MISMATCH(PairingFix.NEW_CODE),
    HANDSHAKE_FAILED(PairingFix.NEW_CODE),
    TOKEN_EXPIRED(PairingFix.NEW_CODE),
    TOKEN_INVALID(PairingFix.NEW_CODE),
    REJECTED(PairingFix.NEW_CODE),
    NO_ANSWER(PairingFix.NEW_CODE),
    OTHER_KEY(PairingFix.NEW_CODE),
    PROTOCOL_MISMATCH(PairingFix.NEW_CODE),
    TIMED_OUT(PairingFix.NEW_CODE),
    UNEXPECTED(PairingFix.NEW_CODE),
    ;

    companion object {
        /**
         * @param onWifi Whether the phone is on a Wi‑Fi or Ethernet network.
         * @param localNetworkAllowed Whether Android lets Fenpo reach devices on it.
         */
        fun of(
            error: PairingError,
            onWifi: Boolean = true,
            localNetworkAllowed: Boolean = true,
        ): PairingProblem =
            when (error) {
                PairingError.UNREACHABLE -> {
                    when {
                        !localNetworkAllowed -> LOCAL_NETWORK_OFF
                        !onWifi -> NO_WIFI
                        else -> UNREACHABLE
                    }
                }

                PairingError.CERTIFICATE_MISMATCH -> {
                    CERTIFICATE_MISMATCH
                }

                PairingError.HANDSHAKE_FAILED -> {
                    HANDSHAKE_FAILED
                }

                PairingError.TOKEN_EXPIRED -> {
                    TOKEN_EXPIRED
                }

                PairingError.TOKEN_INVALID -> {
                    TOKEN_INVALID
                }

                PairingError.REJECTED_BY_USER -> {
                    REJECTED
                }

                PairingError.NO_ANSWER -> {
                    NO_ANSWER
                }

                PairingError.OTHER_KEY -> {
                    OTHER_KEY
                }

                PairingError.PROTOCOL_MISMATCH -> {
                    PROTOCOL_MISMATCH
                }

                PairingError.TIMED_OUT -> {
                    TIMED_OUT
                }

                PairingError.UNEXPECTED_RESPONSE -> {
                    UNEXPECTED
                }
            }
    }
}

/** Why a finished pairing works over Wi‑Fi only. */
enum class WifiOnly {
    /** The "Nearby devices" permission was denied, so Fenpo may not use Bluetooth. */
    NEARBY_DEVICES_OFF,
    SKIPPED,

    /** The other side is a phone (DECISIONS #100): there is nothing for Bluetooth to do. */
    PHONE,
}

/**
 * Where pairing stands after the QR code was read.
 *
 * @property pcName PC name from the code, shown in the Wi‑Fi step.
 * @property secondsToAnswer The PC was reached and asks its user, who has this long left; `null`
 *   while it is still being looked for.
 * @property problem Why the Wi‑Fi step failed, if it did.
 * @property linkError Why a Bluetooth step failed, if one did.
 * @property wifiOnly Why there is no Bluetooth path, if it was left out.
 * @property paired The pairing is finished; the flow continues with permissions.
 * @property alreadyConnected The code belongs to the PC this phone is connected to: nothing to do.
 */
data class PairingStepsState(
    val pcName: String,
    val wifi: StepStatus = StepStatus.ACTIVE,
    val device: StepStatus = StepStatus.QUEUED,
    val bluetooth: StepStatus = StepStatus.QUEUED,
    val permissions: StepStatus = StepStatus.QUEUED,
    val secondsToAnswer: Int? = null,
    val problem: PairingProblem? = null,
    val linkError: LinkError? = null,
    val wifiOnly: WifiOnly? = null,
    val paired: Boolean = false,
    val alreadyConnected: Boolean = false,
) {
    /** A step is running: leaving now would cut it short. */
    val running: Boolean
        get() = problem == null && linkError == null && !paired && !alreadyConnected

    /** The Wi‑Fi step begins, for the first time or again. */
    fun looking() = PairingStepsState(pcName = pcName)

    /** The scanned PC is the one this phone is connected to over a complete pairing. */
    fun connectedAlready() =
        copy(
            wifi = StepStatus.DONE,
            device = StepStatus.DONE,
            bluetooth = StepStatus.DONE,
            permissions = StepStatus.ACTIVE,
            alreadyConnected = true,
        )

    fun failed(problem: PairingProblem) = copy(wifi = StepStatus.FAILED, secondsToAnswer = null, problem = problem)

    /** Wi‑Fi works; goes on with Bluetooth, or finishes when the phone may not use it. */
    fun wifiDone(
        pcName: String,
        bluetoothAllowed: Boolean,
    ): PairingStepsState {
        val next = copy(pcName = pcName, wifi = StepStatus.DONE, secondsToAnswer = null, device = StepStatus.ACTIVE)
        return if (bluetoothAllowed) next else next.withoutBluetooth(WifiOnly.NEARBY_DEVICES_OFF)
    }

    /** Finishes with the Wi‑Fi path alone. */
    fun withoutBluetooth(reason: WifiOnly) =
        copy(
            device = if (device == StepStatus.DONE) device else StepStatus.SKIPPED,
            bluetooth = StepStatus.SKIPPED,
            permissions = StepStatus.ACTIVE,
            linkError = null,
            wifiOnly = reason,
            paired = true,
        )

    fun bluetoothDone() =
        copy(bluetooth = StepStatus.DONE, permissions = StepStatus.ACTIVE, linkError = null, paired = true)

    /** Nothing is left to do when the phone gave every permission before. */
    fun withPermissions(allGiven: Boolean) =
        if (allGiven && permissions == StepStatus.ACTIVE) copy(permissions = StepStatus.DONE) else this

    /**
     * The Bluetooth steps start over. A failed bond often means the PC's private address has rotated
     * since the association (the old bond, which resolved it, is gone): associate again to learn the
     * current one.
     */
    fun retryingLink() = copy(device = StepStatus.ACTIVE, bluetooth = StepStatus.QUEUED, linkError = null)

    companion object {
        /** How long the PC waits for its user's answer. */
        const val ANSWER_SECONDS = 60
    }
}
