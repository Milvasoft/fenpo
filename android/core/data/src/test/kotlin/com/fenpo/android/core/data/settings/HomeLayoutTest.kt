package com.fenpo.android.core.data.settings

import com.fenpo.android.core.data.settings.QuickAction.CAMERA
import com.fenpo.android.core.data.settings.QuickAction.PASTE_FROM_PC
import com.fenpo.android.core.data.settings.QuickAction.SEND_CLIPBOARD
import com.fenpo.android.core.data.settings.QuickAction.SEND_PHOTOS
import org.junit.Test
import kotlin.test.assertEquals

class HomeLayoutTest {
    private val all = QuickAction.entries.map { Arranged(it) }

    private fun read(stored: String?) = arranged(QuickAction.entries, stored)

    @Test
    fun nothingStoredIsTheDefault() {
        assertEquals(all, read(null))
        assertEquals(all, read(""))
        assertEquals(HomeSection.entries, HomeLayout().shownSections)
    }

    @Test
    fun whatIsStoredIsReadAgain() {
        val list = all.move(CAMERA, up = true).show(SEND_CLIPBOARD, false)

        assertEquals("-SEND_CLIPBOARD,PASTE_FROM_PC,CAMERA,SEND_PHOTOS", list.stored())
        assertEquals(list, read(list.stored()))
    }

    @Test
    fun unknownAndRepeatedNamesAreLeftOut() {
        val list = read("CAMERA,FAX,-CAMERA,,SEND_PHOTOS,PASTE_FROM_PC,SEND_CLIPBOARD")

        assertEquals(listOf(CAMERA, SEND_PHOTOS, PASTE_FROM_PC, SEND_CLIPBOARD).map { Arranged(it) }, list)
    }

    @Test
    fun aNewItemComesAfterItsNeighbour() {
        assertEquals(
            listOf(Arranged(CAMERA), Arranged(SEND_CLIPBOARD, false), Arranged(PASTE_FROM_PC), Arranged(SEND_PHOTOS)),
            read("CAMERA,-SEND_CLIPBOARD,SEND_PHOTOS"),
        )
        assertEquals(SEND_CLIPBOARD, read("CAMERA").first().item)
    }

    @Test
    fun theEndsDoNotMove() {
        assertEquals(all, all.move(SEND_CLIPBOARD, up = true))
        assertEquals(all, all.move(CAMERA, up = false))
    }

    @Test
    fun withoutActionsTheirSectionIsGone() {
        val none = HomeLayout(actions = all.map { it.copy(shown = false) })

        assertEquals(HomeSection.entries - HomeSection.QUICK_ACTIONS, none.shownSections)
    }
}
