package com.fenpo.android.feature.transfers.share

import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class ShareToPcActivityTest {
    private val own = "com.fenpo.android"

    @Test
    fun `content uris from other apps are shareable`() {
        assertTrue(ShareToPcActivity.isPcShareable("content", "com.google.android.apps.photos.contentprovider", own))
        assertTrue(ShareToPcActivity.isPcShareable("content", "com.example.files", own))
    }

    @Test
    fun `file uris are refused`() {
        assertFalse(ShareToPcActivity.isPcShareable("file", null, own))
        assertFalse(ShareToPcActivity.isPcShareable("file", "", own))
    }

    @Test
    fun `fenpo's own providers are refused`() {
        assertFalse(ShareToPcActivity.isPcShareable("content", own, own))
        assertFalse(ShareToPcActivity.isPcShareable("content", "$own.files", own))
        assertFalse(ShareToPcActivity.isPcShareable("content", "$own.pcfolders", own))
    }

    @Test
    fun `a package that only starts with fenpo's name is not treated as its own`() {
        assertTrue(ShareToPcActivity.isPcShareable("content", "com.fenpo.android2.files", own))
    }

    @Test
    fun `other schemes and missing authorities are refused`() {
        assertFalse(ShareToPcActivity.isPcShareable("http", "example.com", own))
        assertFalse(ShareToPcActivity.isPcShareable(null, "com.example", own))
        assertFalse(ShareToPcActivity.isPcShareable("content", null, own))
    }
}
