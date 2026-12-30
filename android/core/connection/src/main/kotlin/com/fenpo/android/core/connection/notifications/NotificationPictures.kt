package com.fenpo.android.core.connection.notifications

import android.app.Notification
import android.content.ContentResolver
import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ImageDecoder
import android.graphics.drawable.Icon
import android.net.Uri
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.graphics.scale
import androidx.core.os.BundleCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.withTimeoutOrNull
import okio.ByteString
import okio.ByteString.Companion.toByteString
import java.io.ByteArrayOutputStream
import kotlin.math.max
import kotlin.math.roundToInt
import kotlin.time.Duration.Companion.seconds

/**
 * The picture a notification shows, as a JPEG for the PC: the big picture, else the newest message
 * of the conversation when it is one. Android lets a notification listener read what the notification points to, so
 * this needs no permission; what cannot be read is left out.
 */
internal class NotificationPictures(
    private val context: Context,
) {
    // Another app's provider answers here; one that hangs must not hold the notification back.
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

    suspend fun of(notification: Notification): ByteString {
        if (!hasPicture(notification)) return ByteString.EMPTY
        val reading =
            scope.async {
                runCatching { read(notification)?.let(::jpeg) }
                    .onFailure { Log.d(TAG, "Picture left out: ${it.message}") }
                    .getOrNull()
            }
        return withTimeoutOrNull(LIMIT) { reading.await() } ?: ByteString.EMPTY
    }

    private fun hasPicture(notification: Notification) =
        notification.extras.containsKey(Notification.EXTRA_PICTURE) ||
            notification.extras.containsKey(Notification.EXTRA_PICTURE_ICON) ||
            messagePicture(notification) != null

    private fun read(notification: Notification): Bitmap? {
        val extras = notification.extras
        BundleCompat.getParcelable(extras, Notification.EXTRA_PICTURE, Bitmap::class.java)?.let { return it }
        BundleCompat.getParcelable(extras, Notification.EXTRA_PICTURE_ICON, Icon::class.java)?.let { return read(it) }
        return messagePicture(notification)?.let(::read)
    }

    private fun read(icon: Icon): Bitmap? =
        if (icon.type == Icon.TYPE_URI || icon.type == Icon.TYPE_URI_ADAPTIVE_BITMAP) {
            read(icon.uri)
        } else {
            icon.loadDrawable(context)?.let { drawable ->
                val (width, height) = fit(drawable.intrinsicWidth, drawable.intrinsicHeight) ?: return null
                Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888).also {
                    drawable.setBounds(0, 0, width, height)
                    drawable.draw(Canvas(it))
                }
            }
        }

    /** Decodes right at the size that goes to the PC: a camera photo would take 50 MB whole. */
    private fun read(uri: Uri): Bitmap? {
        if (!isForeign(uri)) return null
        return ImageDecoder.decodeBitmap(ImageDecoder.createSource(context.contentResolver, uri)) { decoder, info, _ ->
            decoder.allocator = ImageDecoder.ALLOCATOR_SOFTWARE
            fit(info.size.width, info.size.height)?.let { (width, height) -> decoder.setTargetSize(width, height) }
        }
    }

    /**
     * Only what another app provides: a notification could name one of Fenpo's own files, or a path,
     * and Fenpo would read it with its own rights.
     */
    private fun isForeign(uri: Uri): Boolean =
        uri.scheme == ContentResolver.SCHEME_CONTENT &&
            uri.authority
                ?.substringAfterLast('@')
                ?.startsWith(context.packageName) == false

    companion object {
        private const val TAG = "FenpoMirror"
        const val MAX_SIDE = 720
        const val MAX_BYTES = 200 * 1024
        private val LIMIT = 3.seconds
        private val QUALITIES = listOf(80, 60, 40)

        /** The newest message in the conversation, if it is a picture: an older one would show again with every text after it. */
        fun messagePicture(notification: Notification): Uri? =
            NotificationCompat.MessagingStyle
                .extractMessagingStyleFromNotification(notification)
                ?.messages
                ?.lastOrNull()
                ?.takeIf { it.dataMimeType?.startsWith("image/") == true }
                ?.dataUri

        /** @return the size with the longest side at most [MAX_SIDE], never larger than it is. */
        fun fit(
            width: Int,
            height: Int,
        ): Pair<Int, Int>? {
            if (width <= 0 || height <= 0) return null
            val scale = (MAX_SIDE.toFloat() / max(width, height)).coerceAtMost(1f)
            return (width * scale).roundToInt().coerceAtLeast(1) to (height * scale).roundToInt().coerceAtLeast(1)
        }

        /** [picture] at the size and weight the PC gets, or `null` when it stays too heavy. */
        fun jpeg(picture: Bitmap): ByteString? {
            val (width, height) = fit(picture.width, picture.height) ?: return null
            // A bitmap from the notification can live in graphics memory, where it cannot be drawn.
            val readable = picture.copy(Bitmap.Config.ARGB_8888, false) ?: return null
            val flat = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
            Canvas(flat).apply {
                // JPEG has no transparency; it would come out black.
                drawColor(Color.WHITE)
                drawBitmap(readable.scale(width, height), 0f, 0f, null)
            }
            for (quality in QUALITIES) {
                val out = ByteArrayOutputStream()
                flat.compress(Bitmap.CompressFormat.JPEG, quality, out)
                if (out.size() <= MAX_BYTES) return out.toByteArray().toByteString()
            }
            return null
        }
    }
}
