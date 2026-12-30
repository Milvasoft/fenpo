package com.fenpo.android.core.connection.photos

import android.content.ContentUris
import android.content.Context
import android.graphics.Bitmap
import android.net.Uri
import android.provider.MediaStore
import android.util.Size
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.transfer.SendResult
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.permissions.PhotoLibraryAccess
import com.fenpo.android.core.data.permissions.PhotoPermissions
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.PhotoThrow
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okio.ByteString
import okio.ByteString.Companion.toByteString
import java.io.ByteArrayOutputStream
import java.time.Instant
import javax.inject.Inject

/** A photo of the phone's library as "Send photos" shows it. */
data class LatestPhoto(
    val uri: Uri,
    val takenAt: Instant,
)

/** The newest photos of the phone's library, and sending one the user flicked off the screen (transfer.proto). */
class LatestPhotos
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val transferManager: TransferManager,
    ) {
        /** Newest first; none without the photo permission. */
        suspend fun list(): List<LatestPhoto> =
            withContext(Dispatchers.IO) {
                if (PhotoPermissions.access(context) == PhotoLibraryAccess.DENIED) return@withContext emptyList()
                val photos = mutableListOf<LatestPhoto>()
                context.contentResolver.query(PHOTOS, COLUMNS, null, null, NEWEST_FIRST)?.use { cursor ->
                    while (photos.size < MAX_PHOTOS && cursor.moveToNext()) {
                        // Screenshots and some downloads have no date taken; the date added stands in.
                        val taken = cursor.getLong(1).takeIf { it > 0 } ?: (cursor.getLong(2) * MILLIS)
                        photos +=
                            LatestPhoto(
                                ContentUris.withAppendedId(PHOTOS, cursor.getLong(0)),
                                Instant.ofEpochMilli(taken),
                            )
                    }
                }
                photos
            }

        /** The photo upright, at most [px] on its longer side; `null` when it cannot be read. */
        suspend fun picture(
            uri: Uri,
            px: Int,
        ): Bitmap? =
            withContext(Dispatchers.IO) {
                runCatching { context.contentResolver.loadThumbnail(uri, Size(px, px), null) }.getOrNull()
            }

        /** Sends [uri]; a PC that can shows it arriving the way it left the phone, as [thrown] says. */
        suspend fun send(
            uri: Uri,
            thrown: PhotoThrow,
        ): SendResult {
            if (Capability.CAPABILITY_THROW !in messenger.capabilities.value) return transferManager.send(listOf(uri))
            return transferManager.send(listOf(uri), thrown = thrown.copy(preview_jpeg = preview(uri)))
        }

        private suspend fun preview(uri: Uri): ByteString {
            val picture = picture(uri, PREVIEW_PX) ?: return ByteString.EMPTY
            return withContext(Dispatchers.Default) {
                SmallJpeg
                    .fit(PREVIEW_BYTES) { quality ->
                        ByteArrayOutputStream().use { out ->
                            picture.compress(Bitmap.CompressFormat.JPEG, quality, out)
                            out.toByteArray()
                        }
                    }.toByteString()
            }
        }

        private companion object {
            const val MAX_PHOTOS = 60
            const val MILLIS = 1000L
            const val PREVIEW_PX = 640

            /** The protocol's 60 KB. */
            const val PREVIEW_BYTES = 60_000

            val PHOTOS: Uri = MediaStore.Images.Media.EXTERNAL_CONTENT_URI
            const val NEWEST_FIRST = "${MediaStore.MediaColumns.DATE_TAKEN} DESC"
            val COLUMNS =
                arrayOf(
                    MediaStore.MediaColumns._ID,
                    MediaStore.MediaColumns.DATE_TAKEN,
                    MediaStore.MediaColumns.DATE_ADDED,
                )
        }
    }

/** Finds the best JPEG quality that stays within a size. */
internal object SmallJpeg {
    private val QUALITIES = listOf(85, 70, 55, 40, 25, 10)

    /** What [encode] makes of the first quality that fits into [limit] bytes; nothing when none does. */
    fun fit(
        limit: Int,
        encode: (quality: Int) -> ByteArray,
    ): ByteArray =
        QUALITIES.firstNotNullOfOrNull { quality -> encode(quality).takeIf { it.size <= limit } } ?: ByteArray(0)
}
