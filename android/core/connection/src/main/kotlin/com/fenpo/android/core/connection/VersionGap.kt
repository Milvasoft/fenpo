package com.fenpo.android.core.connection

import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Hello

/** Which side has to be updated before both can do the same. */
enum class VersionGap {
    NONE,

    /** The PC does not have what came to Fenpo last; [PC_FEATURES]. */
    PC_OLDER,

    /** The PC offers something this version does not know. */
    PHONE_OLDER,
}

/**
 * What a PC that answers the requests of the end of 2026 offers, for those that have no capability of
 * their own on the PC's side: its sound on the phone is the phone's capability.
 */
val PC_KNOWS_THE_NEW = Capability.CAPABILITY_NOTES

/**
 * What a PC from before the end of 2026 lacks. Only features no PC can turn off, so a missing one
 * means an older version.
 */
private val PC_FEATURES =
    setOf(Capability.CAPABILITY_PC_COMMANDS, Capability.CAPABILITY_PHOTO_BACKUP, PC_KNOWS_THE_NEW)

/** Compares the PC's [Hello] with this version. */
fun Hello.versionGap(): VersionGap =
    when {
        // Wire keeps fields and capabilities it does not know apart.
        unknownFields.size > 0 -> VersionGap.PHONE_OLDER

        !capabilities.containsAll(PC_FEATURES) -> VersionGap.PC_OLDER

        else -> VersionGap.NONE
    }
