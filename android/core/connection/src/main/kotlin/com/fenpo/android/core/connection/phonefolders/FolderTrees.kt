package com.fenpo.android.core.connection.phonefolders

import android.content.Context
import android.content.Intent
import android.database.Cursor
import android.graphics.Bitmap
import android.graphics.Point
import android.net.Uri
import android.os.Bundle
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import com.fenpo.android.core.connection.transfer.TreePlace
import com.fenpo.protocol.v1.FolderEntry
import kotlinx.coroutines.delay
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.security.MessageDigest
import java.text.Collator
import java.time.Instant
import kotlin.time.Duration.Companion.days
import kotlin.time.Duration.Companion.milliseconds

/** One file or folder inside a folder the user picked. */
internal class TreeItem(
    val tree: Uri,
    val id: String,
    val name: String,
    val mimeType: String,
    val size: Long,
    val changedAt: Long,
    private val flags: Int,
) {
    val isFolder: Boolean get() = mimeType == Document.MIME_TYPE_DIR

    /** Google Docs and the like have no bytes of their own. */
    val isVirtual: Boolean get() = flags and Document.FLAG_VIRTUAL_DOCUMENT != 0

    val hasThumbnail: Boolean get() = flags and Document.FLAG_SUPPORTS_THUMBNAIL != 0

    /** Whether Android would let Fenpo change it. */
    val canChange: Boolean
        get() =
            flags and
                if (isFolder) {
                    Document.FLAG_DIR_SUPPORTS_CREATE
                } else {
                    Document.FLAG_SUPPORTS_DELETE or Document.FLAG_SUPPORTS_RENAME
                } != 0

    /** Also when the PC writes the id another way that Android reads as the same folder. */
    val isPicked: Boolean get() = plain(id).equals(plain(DocumentsContract.getTreeDocumentId(tree)), ignoreCase = true)

    private fun plain(id: String) = id.split('/', ':').filter { it.isNotEmpty() && it != "." }.joinToString("/")

    val uri: Uri get() = DocumentsContract.buildDocumentUriUsingTree(tree, id)

    /** The name the PC knows it by: which picked folder, and Android's own id in there. */
    val path: String get() = "${keyOf(tree)}/$id"

    fun entry(changes: Boolean): FolderEntry =
        FolderEntry(
            name = name,
            path = path,
            is_folder = isFolder,
            size = if (isFolder) 0 else size,
            modified_at = changedAt.takeIf { it > 0 }?.let(Instant::ofEpochMilli),
            mime_type = if (isFolder) "" else mimeType,
            read_only = !changes || !canChange,
        )

    companion object {
        private const val KEY_BYTES = 6

        /** Says which picked folder without spelling out where it is; the same after a restart. */
        fun keyOf(tree: Uri): String =
            MessageDigest
                .getInstance("SHA-256")
                .digest(tree.toString().toByteArray())
                .take(KEY_BYTES)
                .joinToString("") { "%02x".format(it) }
    }
}

/**
 * What is in a folder.
 *
 * @property leftOut How many entries the PC cannot get: hidden ones, and documents without a file.
 */
internal class Children(
    val items: List<TreeItem>,
    val leftOut: Int,
)

/**
 * The folders the user picked, through Android's storage access framework: Android itself refuses
 * everything outside of them, and lets go of a folder when the user takes the access back in system
 * Settings. Every function reads storage, so call them off the main thread.
 */
internal class FolderTrees(
    private val context: Context,
) {
    private val resolver get() = context.contentResolver

    /** The picked folders that are there: not on a card that is out, access not taken back. */
    fun picked(folders: List<String>): List<TreeItem> = folders.mapNotNull { picked(Uri.parse(it)) }

    fun picked(tree: Uri): TreeItem? {
        val granted = resolver.persistedUriPermissions.any { it.isReadPermission && it.uri == tree }
        return if (granted) item(tree, DocumentsContract.getTreeDocumentId(tree)) else null
    }

    /** The item for a path [TreeItem.path] gave out; `null` when it is gone or not in a picked folder. */
    fun find(
        folders: List<String>,
        path: String,
    ): TreeItem? {
        val id = path.substringAfter('/', missingDelimiterValue = "")
        if (id.isEmpty() || id.split('/', ':').any { it == ".." }) return null
        val key = path.substringBefore('/')
        val tree = folders.map(Uri::parse).firstOrNull { TreeItem.keyOf(it) == key } ?: return null
        val isGranted = resolver.persistedUriPermissions.any { it.isReadPermission && it.uri == tree }
        return if (isGranted) item(tree, id) else null
    }

    private fun item(
        tree: Uri,
        id: String,
    ): TreeItem? =
        runCatching {
            resolver
                .query(DocumentsContract.buildDocumentUriUsingTree(tree, id), COLUMNS, null, null)
                ?.use { if (it.moveToFirst()) it.item(tree) else null }
        }.getOrNull()

    /**
     * What is in [folder], folders first, then by name as the phone's language sorts.
     *
     * @throws IOException when it cannot be read; an empty list would pass for an empty folder.
     */
    suspend fun children(folder: TreeItem): Children {
        val (parts, whole) = read(folder).partition { it.name.endsWith(TreePlace.PART) }
        dropLeftovers(parts)
        val (hidden, items) = whole.partition { it.isVirtual || it.name.startsWith(".") }
        return Children(sorted(items), hidden.size)
    }

    private suspend fun read(folder: TreeItem): List<TreeItem> {
        val uri = DocumentsContract.buildChildDocumentsUriUsingTree(folder.tree, folder.id)
        repeat(READS) {
            val cursor = resolver.query(uri, COLUMNS, null, null) ?: throw IOException("Not listed")
            cursor.use {
                val extras: Bundle? = it.extras
                if (extras?.getString(DocumentsContract.EXTRA_ERROR) != null) throw IOException("Listed with an error")
                // A cloud app answers at once with what it has and goes on loading.
                if (extras?.getBoolean(DocumentsContract.EXTRA_LOADING) != true) {
                    return generateSequence { if (it.moveToNext()) it.item(folder.tree) else null }.toList()
                }
            }
            delay(READ_PAUSE)
        }
        throw IOException("Still loading")
    }

    /** Files whose transfer ended with the app or the phone; a running one was written to lately. */
    private fun dropLeftovers(parts: List<TreeItem>) {
        val before = System.currentTimeMillis() - LEFTOVER_AGE.inWholeMilliseconds
        parts.filter { it.changedAt in 1..before }.forEach { runCatching { delete(it) } }
    }

    private fun sorted(items: List<TreeItem>): List<TreeItem> {
        val collator = Collator.getInstance()
        return items
            .map { collator.getCollationKey(it.name) to it }
            .sortedWith(compareBy({ !it.second.isFolder }, { it.first }))
            .map { it.second }
    }

    /** A small JPEG, or no bytes when there is none. */
    fun thumbnail(
        item: TreeItem,
        px: Int,
    ): ByteArray {
        if (!item.hasThumbnail) return ByteArray(0)
        val bitmap =
            DocumentsContract.getDocumentThumbnail(resolver, item.uri, Point(px, px), null) ?: return ByteArray(0)
        return ByteArrayOutputStream().use { out ->
            bitmap.compress(Bitmap.CompressFormat.JPEG, JPEG_QUALITY, out)
            bitmap.recycle()
            out.toByteArray()
        }
    }

    fun delete(item: TreeItem): Boolean = DocumentsContract.deleteDocument(resolver, item.uri)

    /** @return the item under its new name; Android adds a number when the name is taken. */
    fun rename(
        item: TreeItem,
        name: String,
    ): TreeItem? {
        val renamed = DocumentsContract.renameDocument(resolver, item.uri, name) ?: return null
        return item(item.tree, DocumentsContract.getDocumentId(renamed))
    }

    fun createFolder(
        parent: TreeItem,
        name: String,
    ): TreeItem? {
        val made = DocumentsContract.createDocument(resolver, parent.uri, Document.MIME_TYPE_DIR, name) ?: return null
        return item(parent.tree, DocumentsContract.getDocumentId(made))
    }

    private fun Cursor.item(tree: Uri) =
        TreeItem(
            tree = tree,
            id = getString(ID),
            name = getString(NAME).orEmpty(),
            mimeType = getString(TYPE).orEmpty(),
            size = getLong(SIZE),
            changedAt = getLong(CHANGED),
            flags = getInt(FLAGS),
        )

    companion object {
        private const val JPEG_QUALITY = 80

        /** Together below the 20 s the PC waits for a listing. */
        private const val READS = 20
        private val READ_PAUSE = 500.milliseconds
        private val LEFTOVER_AGE = 1.days
        private val COLUMNS =
            arrayOf(
                Document.COLUMN_DOCUMENT_ID,
                Document.COLUMN_DISPLAY_NAME,
                Document.COLUMN_MIME_TYPE,
                Document.COLUMN_SIZE,
                Document.COLUMN_LAST_MODIFIED,
                Document.COLUMN_FLAGS,
            )
        private const val ID = 0
        private const val NAME = 1
        private const val TYPE = 2
        private const val SIZE = 3
        private const val CHANGED = 4
        private const val FLAGS = 5

        const val ACCESS = Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_WRITE_URI_PERMISSION
    }
}
