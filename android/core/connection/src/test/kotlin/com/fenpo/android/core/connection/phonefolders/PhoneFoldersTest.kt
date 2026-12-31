package com.fenpo.android.core.connection.phonefolders

import android.Manifest
import android.content.Context
import android.content.pm.ProviderInfo
import android.database.Cursor
import android.database.MatrixCursor
import android.os.Bundle
import android.os.CancellationSignal
import android.os.Environment
import android.os.ParcelFileDescriptor
import android.provider.DocumentsContract
import android.provider.DocumentsContract.Document
import android.provider.DocumentsProvider
import android.webkit.MimeTypeMap
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.PcSession
import com.fenpo.android.core.connection.files.PcDocumentsProvider
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.phonefolders.PhoneFolderSettings
import com.fenpo.android.core.data.phonefolders.PhoneFoldersRepository
import com.fenpo.android.core.data.transfer.TransferHistory
import com.fenpo.android.core.data.transfer.TransferOutcome
import com.fenpo.android.core.data.transfer.TransferRecord
import com.fenpo.android.core.transport.TransferStream
import com.fenpo.android.core.transport.testing.TestTls
import com.fenpo.android.core.transport.testing.TestTlsServer
import com.fenpo.android.core.transport.tls.TlsConnector
import com.fenpo.android.core.transport.tls.sha256
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.ErrorCode
import com.fenpo.protocol.v1.FileChange
import com.fenpo.protocol.v1.FileChangeKind
import com.fenpo.protocol.v1.FileChangeResult
import com.fenpo.protocol.v1.FileFetch
import com.fenpo.protocol.v1.FileInfo
import com.fenpo.protocol.v1.FileThumbnailRequest
import com.fenpo.protocol.v1.FolderEntry
import com.fenpo.protocol.v1.FolderListRequest
import com.fenpo.protocol.v1.FolderListing
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.TransferAccept
import com.fenpo.protocol.v1.TransferOffer
import com.fenpo.protocol.v1.TransferState
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.Shadows.shadowOf
import org.robolectric.shadows.ShadowStatFs
import java.io.File
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.random.Random
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.days
import kotlin.time.Duration.Companion.seconds

/** The phone's folders as the PC sees them, on a storage provider over real files. */
@RunWith(AndroidJUnit4::class)
class PhoneFoldersTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val messenger = PcMessenger()
    private val history =
        object : TransferHistory {
            override val records = MutableStateFlow<List<TransferRecord>>(emptyList())

            override suspend fun add(record: TransferRecord) {
                records.value = listOf(record) + records.value
            }
        }
    private val repository =
        object : PhoneFoldersRepository {
            override val settings = MutableStateFlow(PhoneFolderSettings())

            override suspend fun add(folder: String) = settings.update { it.copy(folders = it.folders + folder) }

            override suspend fun remove(folder: String) = settings.update { it.copy(folders = it.folders - folder) }

            override suspend fun setChanges(allowed: Boolean) = settings.update { it.copy(changes = allowed) }
        }
    private val manager = TransferManager(context, messenger, history)
    private val folders = PhoneFolders(context, messenger, repository, manager)
    private val pc = TestTls.identity("pc")
    private val phone = TestTls.identity("phone")
    private val fromPhone = CopyOnWriteArrayList<Pair<Envelope.Body, Long>>()
    private var lastId = 100L

    private val storage = File(context.cacheDir, "storage").apply { deleteRecursively() }

    @Before
    fun files() {
        val blocks = 1_000_000
        ShadowStatFs.registerStats(Environment.getExternalStorageDirectory(), blocks, blocks, blocks)
        FakeStorage.root = storage
        FakeStorage.extras = Bundle.EMPTY
        // Robolectric knows no types of its own; Android goes by them when it numbers a name.
        shadowOf(MimeTypeMap.getSingleton()).apply {
            addExtensionMimeTypeMapping("txt", "text/plain")
            addExtensionMimeTypeMapping("mp4", "video/mp4")
        }
        File(storage, "Belgeler/Vergi").mkdirs()
        File(storage, "Belgeler/not.txt").writeText("merhaba")
        File(storage, "Belgeler/Çay.txt").writeText("çay")
        File(storage, "Belgeler/.gizli").writeText("x")
        File(storage, "Gizli").mkdirs()
        File(storage, "Gizli/sir.txt").writeText("sır")
        val info =
            ProviderInfo().apply {
                authority = AUTHORITY
                exported = true
                grantUriPermissions = true
                readPermission = Manifest.permission.MANAGE_DOCUMENTS
                writePermission = Manifest.permission.MANAGE_DOCUMENTS
            }
        Robolectric.buildContentProvider(FakeStorage::class.java).create(info)
    }

    private suspend fun pick(name: String) = folders.add(DocumentsContract.buildTreeDocumentUri(AUTHORITY, name))

    private suspend fun connect(
        server: TestTlsServer? = null,
        onSent: (Envelope.Body) -> Unit = {},
    ) {
        val session =
            PcSession(
                LinkPath.WIFI,
                ConnectionStatus(),
                transport = { body, replyTo ->
                    fromPhone += body to replyTo
                    onSent(body)
                    1L
                },
                onAddresses = {},
                openData = { TlsConnector(phone).connectData(server!!.endpoint, pc.certificate.sha256()) },
            )
        val hello = Hello(capabilities = listOf(Capability.CAPABILITY_FILE_TRANSFER))
        session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(hello)))
        messenger.onSession(LinkPath.WIFI, session)
    }

    private fun session(block: suspend () -> Unit) =
        runBlocking {
            val features: Job =
                launch(Dispatchers.Default) {
                    launch { manager.run() }
                    launch { folders.run() }
                }
            withTimeout(10.seconds) { messenger.incomingListeners.first { it == 2 } }
            block()
            features.cancel()
        }

    private fun fromPc(body: Envelope.Body): Long {
        messenger.deliver(Envelope(id = ++lastId, body = body), LinkPath.WIFI)
        return lastId
    }

    private suspend fun until(condition: () -> Boolean) = withTimeout(20.seconds) { while (!condition()) delay(10) }

    private suspend fun ask(body: Envelope.Body): Envelope.Body {
        val id = fromPc(body)
        until { fromPhone.any { it.second == id } }
        return fromPhone.first { it.second == id }.first
    }

    private suspend fun list(path: String): FolderListing =
        assertIs<Envelope.Body.FolderListing>(ask(Envelope.Body.FolderListRequest(FolderListRequest(path)))).value

    private suspend fun change(
        kind: FileChangeKind,
        path: String,
        name: String = "",
    ): FileChangeResult =
        assertIs<Envelope.Body.FileChangeResult>(ask(Envelope.Body.FileChange(FileChange(kind, path, name)))).value

    private fun FolderListing.named(name: String): FolderEntry = entries.single { it.name == name }

    @Test
    fun listsThePickedFoldersAndWhatIsInThem() =
        session {
            connect()
            assertTrue(list("").entries.isEmpty(), "Nothing picked yet")
            pick("Belgeler")

            val top = list("")
            assertEquals(listOf("Belgeler"), top.entries.map { it.name })
            assertTrue(top.read_only)
            val folder = list(top.entries.single().path)
            assertEquals(listOf("Vergi", "Çay.txt", "not.txt"), folder.entries.map { it.name })
            assertTrue(folder.read_only && folder.entries.all { it.read_only }, "Changes are off")
            assertEquals(7, folder.named("not.txt").size)
            assertEquals(1, folder.left_out, "The hidden one is counted")
            assertEquals(0, list(folder.named("Vergi").path).entries.size)
        }

    @Test
    fun nothingOutsideThePickedFoldersCanBeReached() =
        session {
            connect()
            pick("Belgeler")
            val key =
                list("")
                    .entries
                    .single()
                    .path
                    .substringBefore('/')
            val outside =
                listOf("$key/Gizli", "$key/Gizli/sir.txt", "$key/Belgeler/../Gizli", "$key/", "x/Belgeler", "Belgeler")
            for (path in outside) {
                val answer = ask(Envelope.Body.FolderListRequest(FolderListRequest(path)))
                assertEquals(
                    ErrorCode.ERROR_CODE_INVALID_REQUEST,
                    assertIs<Envelope.Body.Error>(answer).value.code,
                    path,
                )
                val fetched = ask(Envelope.Body.FileFetch(FileFetch(path, "t")))
                assertIs<Envelope.Body.Error>(fetched, path)
            }
            assertTrue(fromPhone.none { it.first is Envelope.Body.TransferOffer })
        }

    @Test
    fun thePcsOwnFoldersAreNotShownBackToIt() =
        session {
            folders.add(DocumentsContract.buildTreeDocumentUri(PcDocumentsProvider.authority(context), "pc:Belgeler"))
            assertTrue(
                repository.settings.value.folders
                    .isEmpty(),
            )
        }

    @Test
    fun aFolderTakenOutIsGoneForThePc() =
        session {
            connect()
            pick("Belgeler")
            val path = list("").entries.single().path
            folders.remove(
                repository.settings.value.folders
                    .single(),
            )
            assertTrue(list("").entries.isEmpty())
            assertIs<Envelope.Body.Error>(ask(Envelope.Body.FolderListRequest(FolderListRequest(path))))
            assertTrue(context.contentResolver.persistedUriPermissions.isEmpty())
        }

    @Test
    fun changesNeedTheUsersPermission() =
        session {
            connect()
            pick("Belgeler")
            val top = list("").entries.single().path
            val note = list(top).named("not.txt").path
            assertFalse(change(FileChangeKind.FILE_CHANGE_KIND_DELETE, note).ok)
            assertFalse(change(FileChangeKind.FILE_CHANGE_KIND_CREATE_FOLDER, top, "Yeni").ok)

            repository.setChanges(true)
            assertFalse(list(top).read_only)
            val renamed = change(FileChangeKind.FILE_CHANGE_KIND_RENAME, note, "liste.txt")
            assertEquals("liste.txt", renamed.entry?.name)
            assertEquals("merhaba", File(storage, "Belgeler/liste.txt").readText())
            assertEquals("Yeni", change(FileChangeKind.FILE_CHANGE_KIND_CREATE_FOLDER, top, " Yeni ").entry?.name)
            assertTrue(change(FileChangeKind.FILE_CHANGE_KIND_DELETE, renamed.entry!!.path).ok)
            assertFalse(File(storage, "Belgeler/liste.txt").exists())

            assertFalse(change(FileChangeKind.FILE_CHANGE_KIND_DELETE, top).ok, "The picked folder itself stays")
            assertFalse(change(FileChangeKind.FILE_CHANGE_KIND_RENAME, top, "Başka").ok)
            for (same in listOf("$top/", "$top/.", top.replace("/", "//"))) {
                assertFalse(change(FileChangeKind.FILE_CHANGE_KIND_DELETE, same).ok, same)
            }
            assertTrue(File(storage, "Belgeler").exists())
            for (name in listOf("", " ", ".", "..", "a/b")) {
                assertFalse(change(FileChangeKind.FILE_CHANGE_KIND_CREATE_FOLDER, top, name).ok, "'$name'")
            }
        }

    @Test
    fun sendsSeveralFilesInOneTransferAndLeavesOutTheOneThatIsGone() =
        session {
            connect()
            pick("Belgeler")
            val folder = list(list("").entries.single().path)
            val wanted =
                listOf(folder.named("not.txt").path, folder.named("Çay.txt").path + "x", folder.named("Çay.txt").path)
            fromPc(Envelope.Body.FileFetch(FileFetch(wanted.first(), "pc-1", wanted.drop(1))))
            until { fromPhone.any { it.first is Envelope.Body.TransferOffer } }
            val offer =
                fromPhone
                    .map { it.first }
                    .filterIsInstance<Envelope.Body.TransferOffer>()
                    .single()
                    .value
            assertEquals("pc-1", offer.transfer_id)
            assertEquals(listOf("not.txt", "Çay.txt"), offer.files.map { it.name })
            assertTrue(offer.can_resume)
            manager.cancel("pc-1")
        }

    @Test
    fun aFileWithoutAPictureIsAnsweredWithNone() =
        session {
            connect()
            pick("Belgeler")
            val note = list(list("").entries.single().path).named("not.txt").path
            val answer = ask(Envelope.Body.FileThumbnailRequest(FileThumbnailRequest(note, 96)))
            val thumbnail = assertIs<Envelope.Body.FileThumbnail>(answer).value
            assertEquals(note to 0, thumbnail.path to thumbnail.jpeg.size)
        }

    @Test
    fun anUploadGoesIntoTheFolderItNames() {
        val bytes = Random.nextBytes(600_000)
        var attempts = 0
        TestTls
            .startDataServer(pc) { data ->
                val from = TransferStream.readHeader(data.source).offset.toInt()
                // Breaks once, so the file is continued as well.
                val to = if (attempts++ == 0) 250_000 else bytes.size
                data.sink.write(bytes, from, to - from)
                data.sink.flush()
            }.use { server ->
                session {
                    connect(server)
                    pick("Belgeler")
                    val top = list("").entries.single().path
                    val offer =
                        TransferOffer(
                            transfer_id = "up",
                            files =
                                listOf(
                                    FileInfo(name = "not.txt", size = bytes.size.toLong(), mime_type = "text/plain"),
                                ),
                            total_bytes = bytes.size.toLong(),
                            can_resume = true,
                            destination_path = top,
                        )
                    fromPc(Envelope.Body.TransferOffer(offer))
                    until { answers.isNotEmpty() }
                    assertFalse(answers.single().accepted, "Changes are off")

                    repository.setChanges(true)
                    fromPc(Envelope.Body.TransferOffer(offer))
                    withTimeout(20.seconds) { manager.active.first { list -> list.any { it.waiting } } }
                    fromPc(Envelope.Body.TransferOffer(offer))
                    val record = withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }.single()
                    assertEquals(TransferOutcome.COMPLETED, record.outcome)
                    assertContentEquals(bytes, File(storage, "Belgeler/not (1).txt").readBytes())
                    assertEquals("merhaba", File(storage, "Belgeler/not.txt").readText(), "The old one stays")
                }
            }
    }

    /** How the PC keeps a folder the same on both: the old file steps aside until the new one is there. */
    @Test
    fun aNewVersionTakesTheNameOfTheOneThatStepsAside() {
        val bytes = Random.nextBytes(300_000)
        TestTls
            .startDataServer(pc) { data ->
                TransferStream.readHeader(data.source)
                data.sink.write(bytes)
                data.sink.flush()
            }.use { server ->
                session {
                    connect(server)
                    pick("Belgeler")
                    repository.setChanges(true)
                    val top = list("").entries.single().path
                    val before = list(top).named("not.txt")
                    val old = change(FileChangeKind.FILE_CHANGE_KIND_RENAME, before.path, "not.txt.fenpo-old").entry!!
                    assertEquals("not.txt.fenpo-old", old.name)
                    assertEquals(old, list(top).named("not.txt.fenpo-old"), "Known by the path the answer gave")
                    assertEquals(before.modified_at, old.modified_at)

                    val started = System.currentTimeMillis()
                    val file = FileInfo(name = "not.txt", size = bytes.size.toLong(), mime_type = "text/plain")
                    fromPc(
                        Envelope.Body.TransferOffer(
                            TransferOffer("up", listOf(file), bytes.size.toLong(), destination_path = top),
                        ),
                    )
                    until {
                        fromPhone.any {
                            (it.first as? Envelope.Body.TransferProgress)?.value?.state ==
                                TransferState.TRANSFER_STATE_COMPLETED
                        }
                    }
                    val new = list(top).named("not.txt")
                    assertEquals(before.path, new.path)
                    assertEquals(bytes.size.toLong(), new.size)
                    // Files keep whole seconds in some places.
                    assertTrue(new.modified_at!!.toEpochMilli() >= started - 2_000, "When it was written here")

                    assertTrue(change(FileChangeKind.FILE_CHANGE_KIND_DELETE, old.path).ok)
                    assertEquals(new, list(top).named("not.txt"))
                    assertTrue(list(top).entries.none { it.name.endsWith(".fenpo-old") })
                }
            }
    }

    private val answers get() =
        fromPhone
            .map {
                it.first
            }.filterIsInstance<Envelope.Body.TransferAccept>()
            .map { it.value }

    private fun film(folder: String) =
        TransferOffer(
            transfer_id = "up",
            files = listOf(FileInfo(name = "film.mp4", size = 900_000)),
            total_bytes = 900_000,
            can_resume = true,
            destination_path = folder,
        )

    @Test
    fun anUploadThatIsCancelledLeavesNothing() = brokenOffUpload { manager.cancel(it) }

    @Test
    fun anUploadEndsWhenItsFolderIsTakenOut() =
        brokenOffUpload {
            folders.remove(
                repository.settings.value.folders
                    .single(),
            )
        }

    private fun brokenOffUpload(end: suspend (String) -> Unit) {
        TestTls
            .startDataServer(pc) { data ->
                TransferStream.readHeader(data.source)
                data.sink.write(ByteArray(200_000))
                data.sink.flush()
                data.source.exhausted()
            }.use { server ->
                session {
                    connect(server)
                    pick("Belgeler")
                    repository.setChanges(true)
                    val before = File(storage, "Belgeler").list()!!.toSet()
                    val offer = film(list("").entries.single().path)
                    fromPc(Envelope.Body.TransferOffer(offer))
                    withTimeout(20.seconds) { manager.active.first { list -> list.any { it.bytesDone > 0 } } }
                    val part = File(storage, "Belgeler/film.mp4.fenpo-part")
                    assertTrue(part.exists() && !File(storage, "Belgeler/film.mp4").exists(), "Not whole yet")
                    assertTrue(list(offer.destination_path).entries.none { it.name.startsWith("film") })
                    end("up")
                    withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }
                    until { !part.exists() }
                    assertEquals(before, File(storage, "Belgeler").list()!!.toSet())
                }
            }
    }

    @Test
    fun aWaitingUploadStopsWhenChangesAreTurnedOff() {
        TestTls
            .startDataServer(pc) { data ->
                TransferStream.readHeader(data.source)
                data.sink.write(ByteArray(200_000))
                data.sink.flush()
            }.use { server ->
                session {
                    connect(server)
                    pick("Belgeler")
                    repository.setChanges(true)
                    val offer = film(list("").entries.single().path)
                    fromPc(Envelope.Body.TransferOffer(offer))
                    withTimeout(20.seconds) { manager.active.first { list -> list.any { it.waiting } } }
                    repository.setChanges(false)
                    fromPc(Envelope.Body.TransferOffer(offer))
                    until { answers.lastOrNull()?.accepted == false }
                    withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }
                    until { File(storage, "Belgeler").list()!!.none { it.startsWith("film") } }
                }
            }
    }

    @Test
    fun aFolderThatCannotBeReadIsNotAnEmptyOne() =
        session {
            connect()
            pick("Belgeler")
            val top = list("").entries.single().path
            FakeStorage.extras = Bundle().apply { putString(DocumentsContract.EXTRA_ERROR, "offline") }
            val answer = assertIs<Envelope.Body.Error>(ask(Envelope.Body.FolderListRequest(FolderListRequest(top))))
            assertEquals(ErrorCode.ERROR_CODE_INTERNAL, answer.value.code)

            FakeStorage.extras = Bundle().apply { putBoolean(DocumentsContract.EXTRA_LOADING, true) }
            val asked = fromPc(Envelope.Body.FolderListRequest(FolderListRequest(top)))
            delay(700)
            assertTrue(fromPhone.none { it.second == asked }, "Waits while the provider loads")
            FakeStorage.extras = Bundle.EMPTY
            until { fromPhone.any { it.second == asked } }
            assertIs<Envelope.Body.FolderListing>(fromPhone.first { it.second == asked }.first)
        }

    @Test
    fun whatAnUploadLeftLongAgoIsRemoved() =
        session {
            connect()
            pick("Belgeler")
            val old = File(storage, "Belgeler/eski.mp4.fenpo-part").apply { writeText("x") }
            old.setLastModified(System.currentTimeMillis() - 2.days.inWholeMilliseconds)
            val new = File(storage, "Belgeler/yeni.mp4.fenpo-part").apply { writeText("x") }
            val listing = list(list("").entries.single().path)
            assertEquals(3 to 1, listing.entries.size to listing.left_out)
            assertTrue(!old.exists() && new.exists())
        }

    @Test
    fun aCancelWhileThePcIsAwayIsToldWhenItIsBack() =
        session {
            connect()
            pick("Belgeler")
            fromPc(
                Envelope.Body.FileFetch(FileFetch(list(list("").entries.single().path).named("not.txt").path, "pc-1")),
            )
            until { fromPhone.any { it.first is Envelope.Body.TransferOffer } }
            messenger.onSession(LinkPath.WIFI, null)
            manager.cancel("pc-1")
            withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }
            assertTrue(fromPhone.none { it.first is Envelope.Body.TransferCancel })

            connect()
            until { fromPhone.any { (it.first as? Envelope.Body.TransferCancel)?.value?.transfer_id == "pc-1" } }
        }

    @Test
    fun aCancelAtTheMomentOfTheOfferIsNotLost() =
        session {
            connect(onSent = { if (it is Envelope.Body.TransferOffer) manager.cancel(it.value.transfer_id) })
            pick("Belgeler")
            val path = list(list("").entries.single().path).named("not.txt").path
            repeat(50) { fromPc(Envelope.Body.FileFetch(FileFetch(path, "pc-$it"))).also { delay(2) } }
            until { fromPhone.count { it.first is Envelope.Body.TransferCancel } == 50 }
            until { manager.active.value.isEmpty() }
        }

    @Test
    fun aListingStaysBelowOneMessage() {
        val entry = FolderEntry(name = "a".repeat(100), path = "b".repeat(200))
        val (kept, truncated) = PhoneFolders.fitting(generateSequence { entry }.take(5_000))
        assertTrue(truncated)
        assertTrue(FolderListing.ADAPTER.encodedSize(FolderListing(entries = kept)) <= PhoneFolders.MAX_LISTING)
        assertEquals(
            10 to false,
            PhoneFolders.fitting(generateSequence { entry }.take(10)).let {
                it.first.size to
                    it.second
            },
        )
    }

    private companion object {
        const val AUTHORITY = "com.fenpo.test.storage"
    }
}

/** Android's storage as a folder of plain files; a document's id is its path. */
class FakeStorage : DocumentsProvider() {
    override fun onCreate(): Boolean = true

    private fun file(id: String) = File(root, id)

    private fun idOf(file: File) = file.relativeTo(root).invariantSeparatorsPath

    private fun unique(
        parent: File,
        name: String,
        type: String? = null,
    ): File =
        generateSequence(0) { it + 1 }
            .map { n ->
                // As Android: an ending that does not stand for the type belongs to the name.
                val known = MimeTypeMap.getSingleton().getMimeTypeFromExtension(name.substringAfterLast('.', ""))
                val fits = type == null || type == (known ?: "application/octet-stream")
                val ending = name.substringAfterLast('.', "").let { if (it.isEmpty() || !fits) "" else ".$it" }
                File(parent, if (n == 0) name else "${name.removeSuffix(ending)} ($n)$ending")
            }.first { !it.exists() }

    override fun isChildDocument(
        parentDocumentId: String,
        documentId: String,
    ): Boolean = file(documentId).canonicalFile.startsWith(file(parentDocumentId).canonicalFile)

    override fun queryRoots(projection: Array<out String>?): Cursor = MatrixCursor(arrayOf("root"))

    private fun MatrixCursor.add(file: File) {
        val flags =
            Document.FLAG_SUPPORTS_DELETE or Document.FLAG_SUPPORTS_RENAME or
                if (file.isDirectory) Document.FLAG_DIR_SUPPORTS_CREATE else Document.FLAG_SUPPORTS_WRITE
        val type = if (file.isDirectory) Document.MIME_TYPE_DIR else "text/plain"
        // Only what was asked for, as Android's own providers do.
        val row = newRow()
        val values = listOf(idOf(file), file.name, type, file.length(), file.lastModified(), flags)
        COLUMNS.zip(values).forEach { (column, value) -> row.add(column, value) }
    }

    override fun queryDocument(
        documentId: String,
        projection: Array<out String>?,
    ): Cursor = MatrixCursor(projection ?: COLUMNS).apply { file(documentId).takeIf { it.exists() }?.let { add(it) } }

    override fun queryChildDocuments(
        parentDocumentId: String,
        projection: Array<out String>?,
        sortOrder: String?,
    ): Cursor =
        MatrixCursor(projection ?: COLUMNS).apply {
            file(parentDocumentId).listFiles().orEmpty().forEach { add(it) }
            extras = FakeStorage.extras
        }

    override fun openDocument(
        documentId: String,
        mode: String,
        signal: CancellationSignal?,
    ): ParcelFileDescriptor = ParcelFileDescriptor.open(file(documentId), ParcelFileDescriptor.parseMode(mode))

    override fun createDocument(
        parentDocumentId: String,
        mimeType: String,
        displayName: String,
    ): String {
        val made = unique(file(parentDocumentId), displayName, mimeType)
        if (mimeType == Document.MIME_TYPE_DIR) made.mkdir() else made.createNewFile()
        return idOf(made)
    }

    override fun renameDocument(
        documentId: String,
        displayName: String,
    ): String {
        val target = unique(file(documentId).parentFile!!, displayName)
        file(documentId).renameTo(target)
        return idOf(target)
    }

    override fun deleteDocument(documentId: String) {
        file(documentId).deleteRecursively()
    }

    companion object {
        lateinit var root: File

        /** What the provider says about a listing besides its rows. */
        @Volatile var extras: Bundle = Bundle.EMPTY
        private val COLUMNS =
            arrayOf(
                Document.COLUMN_DOCUMENT_ID,
                Document.COLUMN_DISPLAY_NAME,
                Document.COLUMN_MIME_TYPE,
                Document.COLUMN_SIZE,
                Document.COLUMN_LAST_MODIFIED,
                Document.COLUMN_FLAGS,
            )
    }
}
