package com.fenpo.android.core.connection.phonefolders

import android.content.Context
import android.net.Uri
import android.util.Log
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.files.PcDocumentsProvider
import com.fenpo.android.core.connection.transfer.SendResult
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.connection.transfer.TreePlace
import com.fenpo.android.core.data.phonefolders.PhoneFolderSettings
import com.fenpo.android.core.data.phonefolders.PhoneFoldersRepository
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Error
import com.fenpo.protocol.v1.ErrorCode
import com.fenpo.protocol.v1.FileChange
import com.fenpo.protocol.v1.FileChangeKind
import com.fenpo.protocol.v1.FileChangeResult
import com.fenpo.protocol.v1.FileFetch
import com.fenpo.protocol.v1.FileThumbnail
import com.fenpo.protocol.v1.FileThumbnailRequest
import com.fenpo.protocol.v1.FolderEntry
import com.fenpo.protocol.v1.FolderListing
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flowOn
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import okio.ByteString.Companion.toByteString
import javax.inject.Inject
import javax.inject.Singleton

/**
 * A folder the user picked, for Settings.
 *
 * @property name `null` while it is not there, e.g. on a memory card that is out.
 */
data class PickedFolder(
    val uri: String,
    val name: String?,
)

/**
 * The phone's folders on the PC (files.proto, CAPABILITY_PHONE_FOLDERS): the PC lists the folders the
 * user picked in Settings and what is in them, takes files as a transfer with its own id, puts files
 * into them, and renames, deletes and creates when the user allowed changes. Over Wi-Fi only. Nothing
 * else on the phone can be reached: Android keeps Fenpo inside the picked folders.
 */
@Singleton
class PhoneFolders
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val repository: PhoneFoldersRepository,
        private val transferManager: TransferManager,
    ) : PcFeature {
        private val trees = FolderTrees(context)
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)

        // The PC asks for a preview per row; decoding them all at once would take the phone's memory.
        private val previews = Semaphore(PREVIEWS_AT_ONCE)

        /** The picked folders with their names, for Settings. */
        val picked: Flow<List<PickedFolder>> =
            repository.settings
                .map { settings -> settings.folders.map { PickedFolder(it, trees.picked(Uri.parse(it))?.name) } }
                .flowOn(Dispatchers.IO)

        /** Keeps the access Android gave for [folder] over restarts and shows it to the PC. */
        suspend fun add(folder: Uri) {
            // The picker also has the PC's own shared folders; the PC would ask the phone to ask it.
            if (folder.authority == PcDocumentsProvider.authority(context)) return
            context.contentResolver.takePersistableUriPermission(folder, FolderTrees.ACCESS)
            repository.add(folder.toString())
        }

        suspend fun remove(folder: String) {
            repository.remove(folder)
            // Half a file could not be deleted any more once the access is gone.
            val inFolder = TreeItem.keyOf(Uri.parse(folder)) + "/"
            transferManager.stopInto { it.startsWith(inFolder) }
            runCatching {
                context.contentResolver.releasePersistableUriPermission(Uri.parse(folder), FolderTrees.ACCESS)
            }
        }

        override suspend fun run() {
            transferManager.placeFor = ::placeFor
            messenger.incoming.collect { envelope ->
                val body = envelope.body
                val isFolders =
                    body is Envelope.Body.FolderListRequest ||
                        body is Envelope.Body.FileThumbnailRequest ||
                        body is Envelope.Body.FileChange ||
                        body is Envelope.Body.FileFetch
                if (!isFolders) return@collect
                scope.launch {
                    val answer =
                        if (!messenger.wifiOpen) {
                            error(ErrorCode.ERROR_CODE_BUSY, "Folders need Wi-Fi")
                        } else {
                            answer(body, repository.settings.first())
                        }
                    if (answer != null) messenger.send(answer, replyTo = envelope.id)
                }
            }
        }

        private suspend fun answer(
            body: Envelope.Body,
            settings: PhoneFolderSettings,
        ): Envelope.Body? =
            try {
                when (body) {
                    is Envelope.Body.FolderListRequest -> list(body.value.path, settings)
                    is Envelope.Body.FileThumbnailRequest -> thumbnail(body.value, settings)
                    is Envelope.Body.FileChange -> Envelope.Body.FileChangeResult(change(body.value, settings))
                    is Envelope.Body.FileFetch -> fetch(body.value, settings)
                    else -> null
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                // Providers fail in many ways; paths and names stay out of the log.
                Log.w(TAG, "${body.javaClass.simpleName} failed: ${e.javaClass.simpleName}")
                error(ErrorCode.ERROR_CODE_INTERNAL, "The phone's storage did not do it")
            }

        private suspend fun list(
            path: String,
            settings: PhoneFolderSettings,
        ): Envelope.Body {
            if (path.isEmpty()) {
                val entries = trees.picked(settings.folders).map { it.entry(settings.changes) }
                return Envelope.Body.FolderListing(FolderListing(entries = entries, read_only = true))
            }
            val folder = trees.find(settings.folders, path)?.takeIf { it.isFolder } ?: return gone()
            val children = trees.children(folder)
            val (entries, truncated) = fitting(children.items.asSequence().map { it.entry(settings.changes) })
            return Envelope.Body.FolderListing(
                FolderListing(
                    path = path,
                    entries = entries,
                    truncated = truncated,
                    read_only = !settings.changes || !folder.canChange,
                    left_out = children.leftOut,
                ),
            )
        }

        private suspend fun thumbnail(
            request: FileThumbnailRequest,
            settings: PhoneFolderSettings,
        ): Envelope.Body {
            val px = request.max_px.takeIf { it > 0 }?.coerceAtMost(MAX_THUMBNAIL) ?: MAX_THUMBNAIL
            val jpeg =
                previews.withPermit {
                    // One that cannot be drawn is no reason to fail.
                    runCatching {
                        trees
                            .find(
                                settings.folders,
                                request.path,
                            )?.let { trees.thumbnail(it, px) }
                    }.getOrNull()
                }
            return Envelope.Body.FileThumbnail(
                FileThumbnail(path = request.path, jpeg = (jpeg ?: ByteArray(0)).toByteString()),
            )
        }

        private fun change(
            change: FileChange,
            settings: PhoneFolderSettings,
        ): FileChangeResult {
            val item = trees.find(settings.folders, change.path)
            val name = change.new_name.trim()
            val validName = name.isNotEmpty() && name != "." && name != ".." && '/' !in name
            if (!settings.changes || item == null || !item.canChange) return FileChangeResult(ok = false)
            // The picked folders themselves stay as they are.
            val made =
                when (change.kind) {
                    FileChangeKind.FILE_CHANGE_KIND_DELETE -> {
                        return FileChangeResult(ok = !item.isPicked && trees.delete(item))
                    }

                    FileChangeKind.FILE_CHANGE_KIND_RENAME -> {
                        if (validName && !item.isPicked) trees.rename(item, name) else null
                    }

                    FileChangeKind.FILE_CHANGE_KIND_CREATE_FOLDER -> {
                        if (validName && item.isFolder) trees.createFolder(item, name) else null
                    }

                    else -> {
                        null
                    }
                }
            return FileChangeResult(ok = made != null, entry = made?.entry(changes = true))
        }

        /** Offers the files; only a refusal is answered. */
        private suspend fun fetch(
            request: FileFetch,
            settings: PhoneFolderSettings,
        ): Envelope.Body? {
            val uris =
                (listOf(request.path) + request.more_paths)
                    .take(MAX_FILES)
                    .mapNotNull { path -> trees.find(settings.folders, path)?.takeIf { !it.isFolder }?.uri }
            if (uris.isEmpty() || request.transfer_id.isEmpty()) return gone()
            val result = transferManager.send(uris, transferId = request.transfer_id)
            Log.i(TAG, "The PC asked for ${uris.size} file(s): $result")
            return when (result) {
                SendResult.STARTED -> null
                SendResult.NOTHING_TO_SEND -> gone()
                else -> error(ErrorCode.ERROR_CODE_BUSY, "Files not sent: $result")
            }
        }

        /** Where an upload goes that names [path]; `null` when it may not. */
        private suspend fun placeFor(path: String): TreePlace? {
            val settings = repository.settings.first()
            if (!settings.changes) return null
            val folder = runCatching { trees.find(settings.folders, path) }.getOrNull() ?: return null
            return if (folder.isFolder && folder.canChange) TreePlace(context, folder.uri) else null
        }

        private fun gone() = error(ErrorCode.ERROR_CODE_INVALID_REQUEST, "Not in a picked folder")

        private fun error(
            code: ErrorCode,
            message: String,
        ) = Envelope.Body.Error(Error(code = code, message = message))

        internal companion object {
            private const val TAG = "FenpoPhoneFolders"
            private const val PREVIEWS_AT_ONCE = 3
            private const val MAX_THUMBNAIL = 512
            private const val MAX_FILES = 100

            /** Protobuf puts a tag and a length before each entry. */
            private const val PER_ENTRY = 8

            /** Below the 1 MiB one message may have. */
            const val MAX_LISTING = 900_000

            /** As many entries as one message holds, and whether some did not fit. */
            fun fitting(
                entries: Sequence<FolderEntry>,
                limit: Int = MAX_LISTING,
            ): Pair<List<FolderEntry>, Boolean> {
                val kept = mutableListOf<FolderEntry>()
                var bytes = 0
                for (entry in entries) {
                    bytes += FolderEntry.ADAPTER.encodedSize(entry) + PER_ENTRY
                    if (bytes > limit) return kept to true
                    kept += entry
                }
                return kept to false
            }
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class PhoneFoldersModule {
    @Binds
    @IntoSet
    abstract fun feature(folders: PhoneFolders): PcFeature
}
