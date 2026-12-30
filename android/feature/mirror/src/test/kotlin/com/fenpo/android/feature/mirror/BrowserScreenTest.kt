package com.fenpo.android.feature.mirror

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull

class BrowserScreenTest {
    private val screen =
        BrowserScreen(
            app = "com.android.chrome",
            address = "example.com/a",
            title = " A page ",
            labels = listOf("Home", "Connection is secure", "3 open tabs, tap to switch tabs", "More options"),
        )

    @Test
    fun tellsAddressAndTitle() {
        assertEquals(PhonePage.Found("https://example.com/a", "A page"), screen.page())
        assertEquals(PhonePage.Found("https://example.com/a", ""), screen.copy(title = null).page())
    }

    @Test
    fun whatIsBeingTypedIsNoPage() {
        assertEquals(PhonePage.Nothing, screen.copy(editing = true).page())
        assertEquals(PhonePage.Nothing, screen.copy(address = null).page())
        assertEquals(PhonePage.Nothing, screen.copy(address = "hava durumu").page())
    }

    @Test
    fun privateWindowsAreNotTold() {
        listOf(
            "Incognito",
            "2 open Incognito tabs, tap to switch tabs",
            "InPrivate",
            "Private browsing",
            "Gizli sekme",
            "Gizli mod",
            "Inkognitomodus",
            "Privater Tab",
            "Modo incógnito",
            "Navigation privée",
            "Navigazione in incognito",
            "Guia anônima",
            "Режим инкогнито",
            "Приватная вкладка",
        ).forEach { sign -> assertEquals(PhonePage.Private, screen.copy(labels = screen.labels + sign).page(), sign) }
        assertEquals(PhonePage.Private, screen.page(privateTabs = true))
        // Nothing to tell and private: still private.
        assertEquals(PhonePage.Private, screen.copy(address = null, labels = listOf("Incognito")).page())
    }

    @Test
    fun privacyButtonsAreNoSign() {
        val labels = listOf("Privacy report", "Gizlilik raporu", "Privatsphäre", "Confidentialité")
        assertNotNull(screen.copy(labels = labels).page() as? PhonePage.Found)
    }

    @Test
    fun knowsBrowsersOnly() {
        assertEquals(listOf("url_bar"), Browser.of("com.android.chrome")?.addressBars)
        assertNotNull(Browser.of("org.mozilla.firefox"))
        assertNotNull(Browser.of("com.sec.android.app.sbrowser"))
        assertNull(Browser.of("com.whatsapp"))
        assertNull(Browser.of("com.google.android.youtube"))
    }
}
