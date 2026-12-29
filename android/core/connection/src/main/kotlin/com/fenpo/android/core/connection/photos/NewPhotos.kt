package com.fenpo.android.core.connection.photos

import android.content.ContentResolver
import android.content.ContentUris
import android.content.Context
import android.database.ContentObserver
import android.database.Cursor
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

/**
 * What the backup has to do.
 *
 * @property new Not looked at yet, oldest first, at most [NewPhotos.LIMIT].
 * @property failed Those of [PhotoBackupProgress.failed] that are still on the phone, in that order.
 */
internal data class FoundPhotos(
    val new: List<NewPhoto>,
    val failed: List<NewPhoto> = emptyList(),
)

/** The phone's photos as the backup sees them; tests bring their own. */
internal interface NewPhotos {
    /** Emits whenever something in the library changed. */
    val changes: Flow<Unit>

    /** MediaStore's version now, see [PhotoBackupProgress.version]. */
    fun version(): String

    fun find(
        settings: PhotoBackupSettings,
        progress: PhotoBackupProgress,
    ): FoundPhotos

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

        override fun find(
            settings: PhotoBackupSettings,
            progress: PhotoBackupProgress,
        ): FoundPhotos {
            val handled = progress.done.toHashSet() + progress.failed.keys
            val new = query(newOnes(settings, progress)) { it.photos(except = handled, limit = NewPhotos.LIMIT) }
            if (progress.failed.isEmpty()) return FoundPhotos(new)
            val still = query(failedOnes(settings, progress)) { it.photos() }.associateBy { it.id }
            return FoundPhotos(new, progress.failed.keys.mapNotNull { still[it] })
        }

        private fun query(
            selection: Pair<String, Array<String>>,
            read: (Cursor) -> List<NewPhoto>,
        ): List<NewPhoto> {
            val query =
                Bundle().apply {
                    putString(ContentResolver.QUERY_ARG_SQL_SELECTION, selection.first)
                    putStringArray(ContentResolver.QUERY_ARG_SQL_SELECTION_ARGS, selection.second)
                    putString(ContentResolver.QUERY_ARG_SQL_SORT_ORDER, ORDER)
                }
            return resolver.query(ALL_MEDIA, COLUMNS, query, null)?.use(read).orEmpty()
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
            internal val COLUMNS =
                arrayOf(
                    MediaStore.MediaColumns._ID,
                    MediaStore.MediaColumns.GENERATION_MODIFIED,
                    MediaStore.Files.FileColumns.MEDIA_TYPE,
                    MediaStore.MediaColumns.DATE_TAKEN,
                    MediaStore.MediaColumns.DATE_ADDED,
                )
            private const val ORDER = "${MediaStore.MediaColumns.GENERATION_MODIFIED}, ${MediaStore.MediaColumns._ID}"
            private const val ID = 0
            private const val GENERATION = 1
            private const val TYPE = 2
            private const val TAKEN = 3
            private const val ADDED = 4

            /** The rows as photos. Those in [except] do not count towards [limit], which SQL could not do. */
            internal fun Cursor.photos(
                except: Set<Long> = emptySet(),
                limit: Int = Int.MAX_VALUE,
            ): List<NewPhoto> =
                buildList {
                    while (size < limit && moveToNext()) {
                        val id = getLong(ID)
                        if (id in except) continue
                        val taken = getLong(TAKEN).takeIf { it > 0 } ?: (getLong(ADDED) * MILLIS)
                        add(
                            NewPhoto(
                                id = id,
                                generation = getLong(GENERATION),
                                video = getInt(TYPE) == MediaStore.Files.FileColumns.MEDIA_TYPE_VIDEO,
                                takenAt = Instant.ofEpochMilli(taken),
                            ),
                        )
                    }
                }

            /** Several photos can have the generation of the last one, so it is looked at again. */
            fun newOnes(
                settings: PhotoBackupSettings,
                progress: PhotoBackupProgress,
            ) = selection(
                settings,
                "${MediaStore.MediaColumns.GENERATION_MODIFIED} >= ?",
                progress.generation.toString(),
            )

            fun failedOnes(
                settings: PhotoBackupSettings,
                progress: PhotoBackupProgress,
            ) = selection(settings, "${MediaStore.MediaColumns._ID} IN (${progress.failed.keys.joinToString()})")

            /** A photo counts once it is whole: publishing it gives it a new generation. */
            private fun selection(
                settings: PhotoBackupSettings,
                which: String,
                vararg args: String,
            ): Pair<String, Array<String>> {
                val image = MediaStore.Files.FileColumns.MEDIA_TYPE_IMAGE
                val video = MediaStore.Files.FileColumns.MEDIA_TYPE_VIDEO
                val types = if (settings.videos) "$image, $video" else "$image"
                val path = MediaStore.MediaColumns.RELATIVE_PATH
                val selection =
                    "$which AND ${MediaStore.Files.FileColumns.MEDIA_TYPE} IN ($types)" +
                        " AND ${MediaStore.MediaColumns.IS_PENDING} = 0" +
                        " AND ${MediaStore.MediaColumns.DATE_ADDED} >= ?" +
                        " AND ($path LIKE 'DCIM/%' OR $path LIKE 'Pictures/%')"
                return selection to arrayOf(*args, settings.since.epochSecond.toString())
            }
        }
    }
