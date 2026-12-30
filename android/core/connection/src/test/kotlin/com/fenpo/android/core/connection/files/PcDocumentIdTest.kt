package com.fenpo.android.core.connection.files

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNull

class PcDocumentIdTest {
    @Test
    fun theFirstPcsIdsAreAsTheyWere() {
        assertEquals("pc:Belgeler/a.txt", PcDocumentId(0, "Belgeler/a.txt").toString())
        assertEquals(PcDocumentId(0, "Belgeler/a.txt"), PcDocumentId.of("pc:Belgeler/a.txt"))
        assertEquals(PcDocumentId(0, ""), PcDocumentId.of("pc:"))
    }

    @Test
    fun theSamePathOnAnotherPcIsAnotherDocument() {
        val other = PcDocumentId(3, "Belgeler/a: b.txt")
        assertEquals("pc3:Belgeler/a: b.txt", other.toString())
        assertEquals(other, PcDocumentId.of(other.toString()))
    }

    @Test
    fun anythingElseIsNotADocument() {
        for (text in listOf("", "pc", "pcx:a", "pc-1:a", "pc0:a", "image:7")) assertNull(PcDocumentId.of(text), text)
    }
}
