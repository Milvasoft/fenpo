package com.fenpo.android.core.connection.photos

import android.content.ContentResolver
import android.content.ContentUris
import android.content.Context
import android.database.ContentObserver
import android.net.Uri
import android.os.Bundle
import android.provider.MediaStore
import com.fenpo.android.core.connection.transfer.OutgoingFile
import com.fenpo.android.core.data.photobackup.PhotoBackupProgress
import com.fenpo.android.core.data.photobackup.PhotoBackupSettings
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import java.time.Instant
import javax.inject.Inject

/** A photo or video the backup has not handled yet. */
internal data class NewPhoto(
    val id: Long,
    val generation: Long,
    val video: Boolean,
    val takenAt: Instant,
)

/** The phone's photos as the backup sees them; tests bring their own. */
internal interface NewPhotos {
    /** Emits whenever something in the library changed. */
    val changes: Flow<Unit>

    /** MediaStore's version now, see [PhotoBackupProgress.version]. */
    fun version(): String

    /** What came after [progress], oldest first, at most [LIMIT]. */
    fun after(
        settings: PhotoBackupSettings,
        progress: PhotoBackupProgress,
    ): List<NewPhoto>

    /** `null` when it is gone or cannot be read. */
    fun open(photo: NewPhoto): OutgoingFile?

    companion object {
        const val LIMIT = 200
    }
}

/**
 * [NewPhotos] from MediaStore: the camera's folders (DCIM) and Pictures, so neither the files Fenpo
 * received nor what chat apps keep for themselves goes to the PC.
 */
internal class MediaStoreNewPhotos
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
    ) : NewPhotos {
        private val resolver: ContentResolver = context.contentResolver

        override val changes: Flow<Unit> =
            callbackFlow {
                val observer =
                    object : ContentObserver(null) {
                        override fun onChange(selfChange: Boolean) {
                            trySend(Unit)
                        }
                    }
                resolver.registerContentObserver(ALL_MEDIA, true, observer)
                resolver.registerContentObserver(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, true, observer)
                resolver.registerContentObserver(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, true, observer)
                awaitClose { resolver.unregisterContentObserver(observer) }
            }

        override fun version(): String = MediaStore.getVersion(context)

        override fun after(
            settings: PhotoBackupSettings,
            progress: PhotoBackupProgress,
        ): List<NewPhoto> {
            val (selection, args) = selection(settings, progress)
            val query =
                Bundle().apply {
                    putString(ContentResolver.QUERY_ARG_SQL_SELECTION, selection)
                    putStringArray(ContentResolver.QUERY_ARG_SQL_SELECTION_ARGS, args)
                    putString(ContentResolver.QUERY_ARG_SQL_SORT_ORDER, MediaStore.MediaColumns.GENERATION_MODIFIED)
                    putInt(ContentResolver.QUERY_ARG_LIMIT, NewPhotos.LIMIT)
                }
            return resolver
                .query(ALL_MEDIA, COLUMNS, query, null)
                ?.use { cursor ->
                    buildList {
                        while (cursor.moveToNext()) {
                            val taken = cursor.getLong(TAKEN).takeIf { it > 0 } ?: (cursor.getLong(ADDED) * MILLIS)
                            add(
                                NewPhoto(
                                    id = cursor.getLong(ID),
                                    generation = cursor.getLong(GENERATION),
                                    video = cursor.getInt(TYPE) == MediaStore.Files.FileColumns.MEDIA_TYPE_VIDEO,
                                    takenAt = Instant.ofEpochMilli(taken),
                                ),
                            )
                        }
                    }
                }.orEmpty()
        }

        override fun open(photo: NewPhoto): OutgoingFile? {
            val base: Uri =
                if (photo.video) {
                    MediaStore.Video.Media.EXTERNAL_CONTENT_URI
                } else {
                    MediaStore.Images.Media.EXTERNAL_CONTENT_URI
                }
            return OutgoingFile.open(context, ContentUris.withAppendedId(base, photo.id)) {
                it.copy(taken_at = photo.takenAt)
            }
        }

        companion object {
            private const val MILLIS = 1000L
            private val ALL_MEDIA: Uri = MediaStore.Files.getContentUri(MediaStore.VOLUME_EXTERNAL)
            private val COLUMNS =
                arrayOf(
                    MediaStore.MediaColumns._ID,
                    MediaStore.MediaColumns.GENERATION_MODIFIED,
                    MediaStore.Files.FileColumns.MEDIA_TYPE,
                    MediaStore.MediaColumns.DATE_TAKEN,
                    MediaStore.MediaColumns.DATE_ADDED,
                )
            private const val ID = 0
            private const val GENERATION = 1
            private const val TYPE = 2
            private const val TAKEN = 3
            private const val ADDED = 4

            /** A photo counts once it is whole: publishing it gives it a new generation. */
            fun selection(
                settings: PhotoBackupSettings,
                progress: PhotoBackupProgress,
            ): Pair<String, Array<String>> {
                val image = MediaStore.Files.FileColumns.MEDIA_TYPE_IMAGE
                val video = MediaStore.Files.FileColumns.MEDIA_TYPE_VIDEO
                val types = if (settings.videos) "$image, $video" else "$image"
                val path = MediaStore.MediaColumns.RELATIVE_PATH
                val selection =
                    "${MediaStore.Files.FileColumns.MEDIA_TYPE} IN ($types)" +
                        " AND ${MediaStore.MediaColumns.IS_PENDING} = 0" +
                        " AND ${MediaStore.MediaColumns.GENERATION_MODIFIED} > ?" +
                        " AND ${MediaStore.MediaColumns.DATE_ADDED} >= ?" +
                        " AND ($path LIKE 'DCIM/%' OR $path LIKE 'Pictures/%')"
                return selection to
                    arrayOf(progress.generation.toString(), settings.since.epochSecond.toString())
            }
        }
    }
