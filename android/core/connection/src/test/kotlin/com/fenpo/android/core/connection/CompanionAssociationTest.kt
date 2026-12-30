package com.fenpo.android.core.connection

import com.fenpo.android.core.data.pc.PairedPc
import org.junit.Test
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class CompanionAssociationTest {
    private val desktop = PairedPc(id = "a", name = "A", bleAddress = "AA:01", associationId = 4)
    private val old = PairedPc(id = "b", name = "B", bleAddress = "AA:02")

    @Test
    fun everyPairedPcKeepsItsAssociation() {
        val pcs = listOf(desktop, old, PairedPc(id = "c", name = "C"))
        assertTrue(isUsed(pcs, 4, "aa:01"))
        assertTrue(isUsed(pcs, 9, "aa:02"), "From Android 12, where there were no ids")
        assertTrue(isUsed(pcs, 0, "AA:01"), "On Android 12")
        assertFalse(isUsed(pcs, 3, "AA:01"), "An earlier attempt")
        assertFalse(isUsed(pcs, 5, "AA:09"))
        assertFalse(isUsed(pcs, 5, null))
        assertFalse(isUsed(emptyList(), 4, "AA:01"))
    }
}
