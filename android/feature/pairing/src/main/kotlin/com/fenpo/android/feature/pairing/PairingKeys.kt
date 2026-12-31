package com.fenpo.android.feature.pairing

import androidx.navigation3.runtime.NavKey
import kotlinx.serialization.Serializable

/** QR scanner, the first pairing step. */
@Serializable
data object ScannerKey : NavKey

/**
 * "Almost done" steps after a valid code was read.
 *
 * @property code The scanned `fenpo://pair?...` text; empty to finish the Bluetooth steps of the PC in use.
 */
@Serializable
data class PairingStepsKey(
    val code: String = "",
) : NavKey

/** Permissions screen, reached from pairing and from Settings. */
@Serializable
data object PermissionsKey : NavKey
