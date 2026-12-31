package com.fenpo.android.core.host

import okio.ByteString
import okio.ByteString.Companion.toByteString
import java.security.MessageDigest
import java.security.SecureRandom
import kotlin.time.Duration
import kotlin.time.Duration.Companion.minutes
import kotlin.time.TimeMark
import kotlin.time.TimeSource

/** What a token somebody pairs with is worth. */
public enum class TokenCheck {
    /** Good, and used up by this check. */
    GOOD,
    EXPIRED,
    UNKNOWN,
}

/**
 * The one-time tokens of the pairing codes this phone shows. Only the newest one counts, for as long as
 * it is shown and at most [life].
 */
public class PairingCodes(
    private val life: Duration = 5.minutes,
    private val time: TimeSource = TimeSource.Monotonic,
) {
    private var token: ByteString? = null
    private var madeAt: TimeMark = time.markNow()

    /** A new token; the one before is worth nothing from here on. */
    @Synchronized
    public fun next(): ByteString {
        val made = ByteArray(TOKEN_BYTES).also(SecureRandom()::nextBytes).toByteString()
        token = made
        madeAt = time.markNow()
        return made
    }

    /** The code is not shown any more. */
    @Synchronized
    public fun drop() {
        token = null
    }

    @Synchronized
    public fun take(offered: ByteString): TokenCheck {
        val mine = token ?: return TokenCheck.UNKNOWN
        if (!MessageDigest.isEqual(mine.toByteArray(), offered.toByteArray())) return TokenCheck.UNKNOWN
        token = null
        return if (madeAt.elapsedNow() > life) TokenCheck.EXPIRED else TokenCheck.GOOD
    }

    private companion object {
        const val TOKEN_BYTES = 16
    }
}
