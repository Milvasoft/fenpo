package com.fenpo.android.core.connection.transfer

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Environment
import android.os.StatFs
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import android.provider.MediaStore
import android.webkit.MimeTypeMap
import com.fenpo.protocol.v1.FileInfo
import java.io.File
import java.util.concurrent.ConcurrentHashMap

/** Where the files of an incoming transfer are written. */
internal interface Place {
    /** An empty file to write into, or `null` when the phone's storage refuses. */
    fun create(file: FileInfo): Uri?

    /** The file is whole. @return where it is now. */
    fun publish(uri: Uri): Uri

    fun delete(uri: Uri)

    /** Room for new files, `null` when nobody can tell. */
    fun freeBytes(): Long?
}

/** `Download/Fenpo` through MediaStore, which needs no permission and hides a file until it is whole. */
internal class DownloadsPlace(
    private val context: Context,
) : Place {
    override fun create(file: FileInfo): Uri? {
        val values =
            ContentValues().apply {
                put(MediaStore.Downloads.DISPLAY_NAME, FileNames.safe(file.name))
                put(MediaStore.Downloads.MIME_TYPE, file.mime_type.ifEmpty { ANY_TYPE })
                put(MediaStore.Downloads.RELATIVE_PATH, "${Environment.DIRECTORY_DOWNLOADS}/$FOLDER")
                put(MediaStore.Downloads.IS_PENDING, 1)
            }
        return context.contentResolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)
    }

    override fun publish(uri: Uri): Uri {
        val values = ContentValues().apply { put(MediaStore.Downloads.IS_PENDING, 0) }
        context.contentResolver.update(uri, values, null, null)
        return uri
    }

    override fun delete(uri: Uri) {
        context.contentResolver.delete(uri, null, null)
    }

    override fun freeBytes(): Long = StatFs(Environment.getExternalStorageDirectory().path).availableBytes

    private companion object {
        const val FOLDER = "Fenpo"
    }
}

/**
 * A folder the user picked, or one inside of it. A file has the ending [PART] until it is whole, so
 * one that never got there does not pass for the real one. A name already there gets a number from
 * Android.
 */
internal class TreePlace(
    private val context: Context,
    val folder: Uri,
) : Place {
    private val resolver get() = context.contentResolver

    /** The names the unfinished files get in the end. */
    private val names = ConcurrentHashMap<Uri, String>()

    override fun create(file: FileInfo): Uri? {
        val name = FileNames.safe(file.name)
        val part = DocumentsContract.createDocument(resolver, folder, ANY_TYPE, name + PART) ?: return null
        if (canRename(part)) {
            names[part] = name
            return part
        }
        // Some cloud apps cannot rename; there it has its own name from the start.
        delete(part)
        return DocumentsContract.createDocument(resolver, folder, typeOf(name), name)
    }

    /** The type the ending stands for: with any other one Android takes the ending for a part of the name. */
    private fun typeOf(name: String): String =
        MimeTypeMap.getSingleton().getMimeTypeFromExtension(name.substringAfterLast('.', "").lowercase()) ?: ANY_TYPE

    private fun canRename(uri: Uri): Boolean =
        resolver.query(uri, arrayOf(Document.COLUMN_FLAGS), null, null)?.use {
            it.moveToFirst() && it.getInt(0) and Document.FLAG_SUPPORTS_RENAME != 0
        } == true

    override fun publish(uri: Uri): Uri {
        val name = names[uri] ?: return uri
        val renamed = checkNotNull(DocumentsContract.renameDocument(resolver, uri, name)) { "Not renamed" }
        names.remove(uri)
        return renamed
    }

    override fun delete(uri: Uri) {
        DocumentsContract.deleteDocument(resolver, uri)
    }

    /** Only the phone's own storage and cards say it; an id there starts with the volume. */
    override fun freeBytes(): Long? {
        if (folder.authority != STORAGE) return null
        val volume = DocumentsContract.getDocumentId(folder).substringBefore(':')
        val card = File("/storage", volume)
        val root = if (card.isDirectory) card else Environment.getExternalStorageDirectory()
        return runCatching { StatFs(root.path).availableBytes }.getOrNull()
    }

    companion object {
        const val PART = ".fenpo-part"
        private const val STORAGE = "com.android.externalstorage.documents"
    }
}

private const val ANY_TYPE = "application/octet-stream"
