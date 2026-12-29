package com.fenpo.android.core.connection.transfer

import android.content.Context
import android.net.Uri
import android.os.ParcelFileDescriptor
import android.provider.OpenableColumns
import android.system.Os
import com.fenpo.protocol.v1.FileInfo
import okio.BufferedSource
import okio.buffer
import okio.source
import java.io.Closeable
import java.io.File
import java.io.FileInputStream
import java.util.UUID

/** A file on its way to the PC. It stays open until the transfer ends, so it can be read again from anywhere. */
internal class OutgoingFile private constructor(
    val info: FileInfo,
    private val descriptor: ParcelFileDescriptor,
    private val temp: File?,
) : Closeable {
    private val changed = lastChange()

    /** Whether the file is still the one that was offered: same size, not written since. */
    val unchanged: Boolean get() = descriptor.statSize == info.size && lastChange() == changed

    /** The file's bytes from [offset] on. Closing the source would close the file, so do not. */
    fun source(offset: Long): BufferedSource {
        val stream = FileInputStream(descriptor.fileDescriptor)
        stream.channel.position(offset)
        return stream.source().buffer()
    }

    private fun lastChange(): Long = runCatching { Os.fstat(descriptor.fileDescriptor).st_mtime }.getOrDefault(0)

    override fun close() {
        runCatching { descriptor.close() }
        temp?.delete()
    }

    companion object {
        private const val OUTGOING_FOLDER = "outgoing"

        /**
         * @param prepare Adds what only the caller knows to the offer, e.g. when a photo was taken.
         * @return `null` when the file cannot be read.
         */
        fun open(
            context: Context,
            uri: Uri,
            prepare: (FileInfo) -> FileInfo = { it },
        ): OutgoingFile? {
            val resolver = context.contentResolver
            var descriptor = runCatching { resolver.openFileDescriptor(uri, "r") }.getOrNull() ?: return null
            var name: String? = null
            resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c ->
                if (c.moveToFirst()) name = c.getString(0)
            }
            var temp: File? = null
            if (descriptor.statSize < 0) {
                // A pipe (Samsung Gallery's share provider): its length is unknown and the provider's SIZE
                // column may describe a different file, so copy it first and offer the real size.
                temp = File(File(context.cacheDir, OUTGOING_FOLDER).apply { mkdirs() }, UUID.randomUUID().toString())
                val copied =
                    runCatching {
                        ParcelFileDescriptor.AutoCloseInputStream(descriptor).use { input ->
                            temp.outputStream().use { input.copyTo(it) }
                        }
                    }
                if (copied.isFailure) {
                    temp.delete()
                    return null
                }
                descriptor = ParcelFileDescriptor.open(temp, ParcelFileDescriptor.MODE_READ_ONLY)
            }
            val info =
                FileInfo(
                    file_id = UUID.randomUUID().toString(),
                    name = FileNames.safe(name ?: uri.lastPathSegment.orEmpty()),
                    size = descriptor.statSize,
                    mime_type = resolver.getType(uri) ?: "application/octet-stream",
                )
            return OutgoingFile(prepare(info), descriptor, temp)
        }
    }
}
