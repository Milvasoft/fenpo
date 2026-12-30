package com.fenpo.android.core.connection.openitem

import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PageAddressTest {
    @Test
    fun addsTheSchemeBrowsersLeaveOut() {
        assertEquals("https://example.com/a/b?c=d#e", PageAddress.of("example.com/a/b?c=d#e"))
        assertEquals("https://example.com", PageAddress.of(" \u200eexample.com "))
        assertEquals("http://example.com/x", PageAddress.of("http://example.com/x"))
        assertEquals("HTTPS".lowercase() + "://example.com", PageAddress.of("HTTPS://example.com"))
        assertEquals("https://example.com:8443/", PageAddress.of("example.com:8443/"))
        assertEquals("https://müze.gov.tr/çalışma", PageAddress.of("müze.gov.tr/çalışma"))
    }

    @Test
    fun aDeviceAtHomeHasNoHttps() {
        assertEquals("http://192.168.1.1/", PageAddress.of("192.168.1.1/"))
        assertEquals("http://nas.local:5000", PageAddress.of("nas.local:5000"))
        assertEquals("https://192.168.1.1/", PageAddress.of("https://192.168.1.1/"))
    }

    @Test
    fun whatIsNoAddressIsNothing() {
        listOf(
            "",
            "hava durumu",
            "istanbul",
            "Search or type URL",
            "chrome://settings",
            "about:blank",
            "file:///sdcard/a.html",
            "content://media/1",
            "javascript:alert(1)",
            "intent://x#Intent;end",
            "https:example.com",
            "example.com/a…",
            "user:secret@example.com",
            "https://user@example.com/",
            "localhost:3000",
            "127.0.0.1:8080",
            "example.com:99999",
            "example..com",
            "-a.com",
        ).forEach { assertNull(PageAddress.of(it), it) }
    }

    @Test
    fun putsTheTimeWhereTheSiteReadsIt() {
        assertEquals(
            "https://www.youtube.com/watch?v=abc&t=83s",
            PageAddress.at("https://www.youtube.com/watch?v=abc", 83_900),
        )
        assertEquals(
            "https://m.youtube.com/watch?v=abc&list=x&t=83s#c",
            PageAddress.at("https://m.youtube.com/watch?v=abc&t=4&list=x#c", 83_000),
        )
        assertEquals("https://youtu.be/abc?t=3600s", PageAddress.at("https://youtu.be/abc", 3_600_000))
        assertEquals("https://vimeo.com/123#t=60s", PageAddress.at("https://vimeo.com/123#t=5s", 60_000))
    }

    @Test
    fun leavesOtherAddressesAlone() {
        listOf(
            "https://example.com/watch?v=abc",
            "https://www.youtube.com/feed",
            "https://www.youtube.com/watch?list=x",
            "https://vimeo.com/about",
            "https://youtu.be/",
        ).forEach { assertEquals(it, PageAddress.at(it, 60_000)) }
        // The first seconds are the start.
        assertEquals("https://youtu.be/abc", PageAddress.at("https://youtu.be/abc", 4_000))
    }

    @Test
    fun knowsThePageByWhatPlays() {
        assertTrue(PageAddress.plays("Bir Derdim Var - YouTube", "bir derdim var"))
        assertFalse(PageAddress.plays("Bir Derdim Var - YouTube", "Cambaz"))
        assertFalse(PageAddress.plays("Bir Derdim Var - YouTube", ""))
    }
}
