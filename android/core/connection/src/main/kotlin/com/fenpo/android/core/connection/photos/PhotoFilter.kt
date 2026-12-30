package com.fenpo.android.core.connection.photos

import android.provider.MediaStore
import com.fenpo.protocol.v1.PhotoAlbum
import com.fenpo.protocol.v1.PhotoKind
import com.fenpo.protocol.v1.PhotoListRequest

/**
 * Which photos and videos a `PhotoListRequest` means, as a MediaStore selection. The name is checked
 * outside of it: SQLite's LIKE takes upper and lower case alike only for the English letters.
 */
internal class PhotoFilter private constructor(
    val selection: String,
    val args: Array<String>,
    private val query: String,
) {
    fun nameMatches(name: String?): Boolean = query.isEmpty() || name.orEmpty().contains(query, ignoreCase = true)

    companion object {
        private const val TYPE = MediaStore.Files.FileColumns.MEDIA_TYPE
        private const val IMAGE = MediaStore.Files.FileColumns.MEDIA_TYPE_IMAGE
        private const val VIDEO = MediaStore.Files.FileColumns.MEDIA_TYPE_VIDEO

        fun of(request: PhotoListRequest): PhotoFilter {
            val types =
                when (request.kind) {
                    PhotoKind.PHOTO_KIND_PHOTOS -> "$IMAGE"
                    PhotoKind.PHOTO_KIND_VIDEOS -> "$VIDEO"
                    PhotoKind.PHOTO_KIND_UNSPECIFIED -> "$IMAGE, $VIDEO"
                }
            val conditions = mutableListOf("$TYPE IN ($types)", "${MediaStore.MediaColumns.IS_PENDING} = 0")
            val args = mutableListOf<String>()
            request.before?.let {
                conditions += "${MediaStore.MediaColumns.DATE_TAKEN} < ?"
                args += it.toEpochMilli().toString()
            }
            if (request.album_id.isNotEmpty()) {
                conditions += "${MediaStore.MediaColumns.BUCKET_ID} = ?"
                args += request.album_id
            }
            return PhotoFilter(conditions.joinToString(" AND "), args.toTypedArray(), request.query.trim())
        }
    }
}

/** Counts the albums of items that come newest first, so the album used last comes first. */
internal class AlbumCounter {
    private class Album(
        val name: String,
        val cover: String,
        var count: Int = 0,
    )

    private val albums = LinkedHashMap<String, Album>()

    fun add(
        albumId: String?,
        name: String?,
        itemId: String,
    ) {
        // Items outside of any folder belong to no album; they are in the whole library.
        if (albumId.isNullOrEmpty() || name.isNullOrBlank()) return
        albums.getOrPut(albumId) { Album(name, itemId) }.count++
    }

    fun albums(): List<PhotoAlbum> =
        albums.map { (id, album) ->
            PhotoAlbum(id = id, name = album.name, count = album.count, cover_id = album.cover)
        }
}
