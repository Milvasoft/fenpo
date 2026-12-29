package com.fenpo.android.core.connection.transfer

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Environment
import android.provider.MediaStore
import com.fenpo.android.core.transport.TransferStream
import com.fenpo.protocol.v1.FileInfo
import com.fenpo.protocol.v1.TransferOffer
import okio.Buffer
import okio.BufferedSource
import okio.ByteString.Companion.toByteString
import okio.ForwardingSink
import okio.IOException
import okio.Sink
import okio.buffer
import okio.sink
import java.security.MessageDigest

/** A transfer that cannot go on, whatever the connection does: no room, a wrong checksum. */
internal class TransferFailure(
    message: String,
    cause: Throwable? = null,
) : IOException(message, cause)

/**
 * The files of one offer on their way into `Download/Fenpo`. It outlives a broken connection: what
 * arrived stays, and [receive] goes on after it. A file shows up for other apps once it is whole.
 */
internal class Download(
    private val context: Context,
    val offer: TransferOffer,
) {
    private val written = mutableListOf<Uri>()
    private var next = 0
    private var inFile = 0L
    private var digest = newDigest()

    /** Bytes kept, over all files in offer order. */
    var bytes = 0L
        private set

    /** Every file is here, whole and visible for other apps. */
    val complete: Boolean get() = next == offer.files.size

    /** The first file, once everything arrived. */
    val firstUri: Uri? get() = written.firstOrNull()

    /** Whether a repeated offer means the same files. */
    fun isFor(again: TransferOffer): Boolean = again.files.map(::content) == offer.files.map(::content)

    private fun content(file: FileInfo) = Triple(file.name, file.size, file.sha256)

    /**
     * Where the sender goes on, for the answer to its offer. Starts over when the file that was being
     * written is gone or not as long as it was, e.g. because the user deleted it.
     */
    fun resumeFrom(): Long {
        val partial = written.getOrNull(next)
        if (partial != null && length(partial) != inFile) discard()
        return bytes
    }

    private fun length(uri: Uri): Long? =
        runCatching { context.contentResolver.openFileDescriptor(uri, "r")?.use { it.statSize } }.getOrNull()

    /**
     * Writes everything after [bytes] from [source].
     *
     * @throws TransferFailure when going on makes no sense; any other exception is the connection's.
     */
    fun receive(
        source: BufferedSource,
        onBytes: (Long) -> Unit,
    ) {
        while (next < offer.files.size) {
            val file = offer.files[next]
            val uri = written.getOrNull(next) ?: create(file).also { written += it }
            val output =
                storing { context.contentResolver.openOutputStream(uri, if (inFile == 0L) "w" else "wa") }
                    ?: throw TransferFailure("Cannot write $uri")
            Kept(output.sink(), onBytes).buffer().use { sink ->
                TransferStream.copyExactly(source, sink, file.size - inFile)
            }
            if (file.sha256.size > 0 && digest.digest().toByteString() != file.sha256) {
                throw TransferFailure("SHA-256 mismatch for ${file.name}")
            }
            publish(uri)
            next++
            inFile = 0
            digest = newDigest()
        }
    }

    /** Removes everything written, also the files that were whole: half a transfer helps nobody. */
    fun discard() {
        written.forEach { runCatching { context.contentResolver.delete(it, null, null) } }
        written.clear()
        next = 0
        inFile = 0
        bytes = 0
        digest = newDigest()
    }

    /** Counts what really reached the file; the buffer above it empties when the connection breaks too. */
    private inner class Kept(
        file: Sink,
        private val onBytes: (Long) -> Unit,
    ) : ForwardingSink(file) {
        override fun write(
            source: Buffer,
            byteCount: Long,
        ) {
            val chunk = source.readByteArray(byteCount)
            storing { super.write(Buffer().write(chunk), byteCount) }
            digest.update(chunk)
            inFile += byteCount
            bytes += byteCount
            onBytes(bytes)
        }

        override fun flush() = storing { super.flush() }

        override fun close() = storing { super.close() }
    }

    /**
     * The phone's storage refuses in many ways (no room, the file gone, no access), and none of them
     * is the connection's fault.
     */
    private inline fun <T> storing(block: () -> T): T =
        try {
            block()
        } catch (e: Exception) {
            throw TransferFailure("Cannot write to Downloads", e)
        }

    private fun create(file: FileInfo): Uri {
        val values =
            ContentValues().apply {
                put(MediaStore.Downloads.DISPLAY_NAME, FileNames.safe(file.name))
                put(MediaStore.Downloads.MIME_TYPE, file.mime_type.ifEmpty { "application/octet-stream" })
                put(MediaStore.Downloads.RELATIVE_PATH, "${Environment.DIRECTORY_DOWNLOADS}/$FOLDER")
                put(MediaStore.Downloads.IS_PENDING, 1)
            }
        return storing { context.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) }
            ?: throw TransferFailure("No room in Downloads")
    }

    private fun publish(uri: Uri) {
        val values = ContentValues().apply { put(MediaStore.Downloads.IS_PENDING, 0) }
        storing { context.contentResolver.update(uri, values, null, null) }
    }

    private fun newDigest() = MessageDigest.getInstance("SHA-256")

    private companion object {
        const val FOLDER = "Fenpo"
    }
}
