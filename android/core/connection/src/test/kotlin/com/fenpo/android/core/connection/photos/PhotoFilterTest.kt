package com.fenpo.android.core.connection.photos

import com.fenpo.protocol.v1.PhotoAlbum
import com.fenpo.protocol.v1.PhotoKind
import com.fenpo.protocol.v1.PhotoListRequest
import org.junit.Test
import java.time.Instant
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue

class PhotoFilterTest {
    @Test
    fun anEmptyRequestMeansTheWholeLibrary() {
        val filter = PhotoFilter.of(PhotoListRequest())
        assertEquals("media_type IN (1, 3) AND is_pending = 0", filter.selection)
        assertEquals(0, filter.args.size)
        assertTrue(filter.nameMatches(null))
    }

    @Test
    fun everyFilterHasToMatch() {
        val request =
            PhotoListRequest(
                before = Instant.ofEpochMilli(5000),
                album_id = "-42",
                kind = PhotoKind.PHOTO_KIND_VIDEOS,
                query = " tatil ",
            )
        val filter = PhotoFilter.of(request)
        assertEquals(
            "media_type IN (3) AND is_pending = 0 AND datetaken < ? AND bucket_id = ?",
            filter.selection,
        )
        assertEquals(listOf("5000", "-42"), filter.args.toList())
        assertTrue(filter.nameMatches("Tatil 2026.mp4"))
        assertFalse(filter.nameMatches("IMG_1.mp4"))
        assertFalse(filter.nameMatches(null))
    }

    @Test
    fun namesIgnoreCaseInOtherAlphabetsToo() {
        val filter = PhotoFilter.of(PhotoListRequest(query = "ölçü"))
        assertTrue(filter.nameMatches("ÖLÇÜLER.jpg"))
    }

    @Test
    fun albumsAreCountedInTheOrderOfTheirNewestItem() {
        val counter = AlbumCounter()
        counter.add("1", "Camera", "30")
        counter.add("2", "Screenshots", "29")
        counter.add("1", "Camera", "28")
        counter.add(null, null, "27")
        assertEquals(
            listOf(
                PhotoAlbum(id = "1", name = "Camera", count = 2, cover_id = "30"),
                PhotoAlbum(id = "2", name = "Screenshots", count = 1, cover_id = "29"),
            ),
            counter.albums(),
        )
    }
}
