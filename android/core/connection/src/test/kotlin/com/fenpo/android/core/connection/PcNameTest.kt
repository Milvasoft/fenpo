package com.fenpo.android.core.connection

import org.junit.Test
import java.util.regex.Pattern
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class PcNameTest {
    private fun matches(
        code: String,
        bluetooth: String,
    ) = Pattern.compile(PcName.pattern(code).pattern()).matcher(bluetooth).find() // The system gets the text alone.

    @Test
    fun equalNamesMatchWithoutRegardToCase() {
        assertTrue(matches("BUGRA-PC", "BUGRA-PC"))
        assertTrue(matches("BUGRA-PC", "Bugra-Pc"))
        assertTrue(matches("bugra-pc", "BUGRA-PC"))
        assertTrue(matches(" BUGRA-PC ", "BUGRA-PC"))
        assertTrue(matches("ÇALIŞMA-PC", "çalışma-pc"))
    }

    @Test
    fun aNameCutAfterFifteenCharactersMatchesTheFullOne() {
        assertTrue(matches("DESKTOP-MUHASEB", "Desktop-Muhasebe-Ofis"))
        assertTrue(matches("Desktop-Muhasebe-Ofis", "DESKTOP-MUHASEB"))
        assertTrue(matches("Desktop-Muhasebe-Ofis", "Desktop-Muhasebe"))
        assertTrue(matches("Desktop-Muhasebe-Ofis", "Desktop-Muhasebe-Ofis"))
    }

    @Test
    fun anotherPcWithTheSameBeginningDoesNotMatch() {
        assertFalse(matches("BUGRA", "BUGRA-PC"))
        assertFalse(matches("BUGRA-PC", "BUGRA"))
        assertFalse(matches("DESKTOP-MUHASE", "DESKTOP-MUHASEBE"))
        assertFalse(matches("Desktop-Muhasebe-1", "Desktop-Muhasebe-2"))
        assertFalse(matches("Desktop-Muhasebe-Ofis", "Desktop-Muhase"))
        assertFalse(matches("PC", "MY-PC"))
    }

    @Test
    fun theFourTurkishIsAreOneLetter() {
        assertTrue(matches("IŞIL-PC", "ışıl-pc"))
        assertTrue(matches("ISIL-PC", "isil-pc"))
        assertTrue(matches("İZMİR", "izmir"))
        assertTrue(matches("IZMIR", "İzmir"))
    }

    @Test
    fun charactersWithAMeaningInPatternsAreLetters() {
        assertTrue(matches("PC (1)", "pc (1)"))
        assertFalse(matches("P.C", "PXC"))
    }
}
