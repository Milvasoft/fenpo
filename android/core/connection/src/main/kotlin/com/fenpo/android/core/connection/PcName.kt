package com.fenpo.android.core.connection

import java.util.regex.Pattern

/**
 * Compares the PC's name from the pairing code with a Bluetooth name. Older Fenpo versions on Windows
 * put the short (NetBIOS) name in the code, in capitals and cut after 15 characters, while Bluetooth
 * shows the full one. So names match when they are equal without regard to case, or when one starts
 * with the other and the shorter one has at least 15 characters.
 */
internal object PcName {
    private const val CUT_LENGTH = 15
    private const val MAX_LENGTH = 64

    /** Windows and Android disagree about the capital of the Turkish "i", so all four count as one letter. */
    private const val ANY_I = "iIİı"

    /** The whole rule as one pattern, because the system searches, not Fenpo; use it with `find()`. */
    fun pattern(name: String): Pattern {
        val letters =
            name
                .trim()
                .codePoints()
                .toArray()
                .map { letter(it) }
        val expression =
            if (letters.size < CUT_LENGTH) {
                letters.joinToString("")
            } else {
                // Every letter after the cut is optional together with all that follow; after the last one
                // anything goes.
                val rest = letters.drop(CUT_LENGTH).foldRight(".*") { letter, after -> "(?:$letter$after)?" }
                letters.take(CUT_LENGTH).joinToString("") + rest
            }
        return Pattern.compile("^$expression$", Pattern.CASE_INSENSITIVE or Pattern.UNICODE_CASE)
    }

    /** Whether the name the PC gives now can replace the stored one: short, and without control characters. */
    fun isUsable(name: String): Boolean =
        name.isNotBlank() && name.length <= MAX_LENGTH && name.none { it.isISOControl() }

    private fun letter(codePoint: Int): String {
        val text = String(Character.toChars(codePoint))
        return if (text in ANY_I) "[$ANY_I]" else Pattern.quote(text)
    }
}
