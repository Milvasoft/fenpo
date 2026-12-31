package com.fenpo.android.core.connection.transfer

import android.content.ContentProvider
import android.content.ContentUris
import android.content.ContentValues
import android.content.Context
import android.content.pm.ProviderInfo
import android.database.Cursor
import android.net.Uri
import android.os.Environment
import android.os.ParcelFileDescriptor
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.PcSession
import com.fenpo.android.core.connection.SessionLine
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
import com.fenpo.protocol.v1.FileInfo
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.PhotoThrow
import com.fenpo.protocol.v1.TransferAccept
import com.fenpo.protocol.v1.TransferOffer
import com.fenpo.protocol.v1.TransferPause
import com.fenpo.protocol.v1.TransferProgress
import com.fenpo.protocol.v1.TransferState
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import okio.ByteString.Companion.toByteString
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.shadows.ShadowStatFs
import java.io.File
import java.io.IOException
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch
import kotlin.random.Random
import kotlin.test.assertContentEquals
import kotlin.test.assertEquals
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.minutes
import kotlin.time.Duration.Companion.seconds

/** Transfers whose data connection breaks, against an in-process TLS server that plays the PC. */
@RunWith(AndroidJUnit4::class)
class ResumingTransfersTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val messenger = PcMessenger()
    private val history =
        object : TransferHistory {
            override val records = MutableStateFlow<List<TransferRecord>>(emptyList())

            override suspend fun add(record: TransferRecord) {
                records.value = listOf(record) + records.value
            }
        }
    private val manager = TransferManager(context, messenger, history).apply { retryPause = 50.milliseconds }
    private val pc = TestTls.identity("pc")
    private val phone = TestTls.identity("phone")
    private val fromPhone = CopyOnWriteArrayList<Envelope.Body>()

    @Before
    fun mediaStore() {
        val blocks = 1_000_000
        ShadowStatFs.registerStats(Environment.getExternalStorageDirectory(), blocks, blocks, blocks)
        val info = ProviderInfo().apply { authority = "media" }
        Robolectric.buildContentProvider(FakeDownloads::class.java).create(info)
        FakeDownloads.folder = File(context.cacheDir, "downloads").apply { mkdirs() }
        FakeDownloads.deleted.clear()
        FakeDownloads.refuses = false
    }

    /** Opens a Wi-Fi session to [server]; [onSent] sees everything the phone sends. */
    private suspend fun connect(
        server: TestTlsServer,
        line: MutableStateFlow<SessionLine>? = null,
        alsoOffers: Capability? = null,
        onSent: (Envelope.Body) -> Unit = {},
    ) {
        val session =
            PcSession(
                LinkPath.WIFI,
                ConnectionStatus(),
                transport = { body, _ ->
                    fromPhone += body
                    onSent(body)
                    1L
                },
                onAddresses = {},
                openData = { TlsConnector(phone).connectData(server.endpoint, pc.certificate.sha256()) },
                line = line ?: MutableStateFlow(SessionLine()),
            )
        val goesOn = Capability.CAPABILITY_SESSION_RESUME.takeIf { line != null }
        val hello =
            Hello(
                capabilities =
                    listOfNotNull(
                        Capability.CAPABILITY_FILE_TRANSFER,
                        Capability.CAPABILITY_TRANSFER_PAUSE,
                        goesOn,
                        alsoOffers,
                    ),
            )
        session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(hello)))
        messenger.onSession(LinkPath.WIFI, session)
    }

    private fun fromPc(body: Envelope.Body) = messenger.deliver(Envelope(id = 2, body = body), LinkPath.WIFI)

    private fun completed(id: String) =
        Envelope.Body.TransferProgress(
            TransferProgress(transfer_id = id, state = TransferState.TRANSFER_STATE_COMPLETED),
        )

    /** What the PC is offered when a photo is thrown; it declines. */
    private fun offeredThrown(alsoOffers: Capability?): TransferOffer =
        runBlocking {
            val file = File(context.cacheDir, "photo.jpg").apply { writeBytes(ByteArray(100)) }
            val offer = CompletableDeferred<TransferOffer>()
            TestTls.startDataServer(pc) {}.use { server ->
                connect(server, alsoOffers = alsoOffers) { body ->
                    if (body !is Envelope.Body.TransferOffer) return@connect
                    offer.complete(body.value)
                    fromPc(Envelope.Body.TransferAccept(TransferAccept(transfer_id = body.value.transfer_id)))
                }
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                assertEquals(
                    SendResult.STARTED,
                    manager.send(listOf(Uri.fromFile(file)), thrown = PhotoThrow(x = 0.5f)),
                )
                withTimeout(20.seconds) { offer.await() }.also { handler.cancelAndJoin() }
            }
        }

    @Test
    fun tellsHowAPhotoWasThrownOnlyToAPcThatShowsIt() {
        assertEquals(PhotoThrow(x = 0.5f), offeredThrown(Capability.CAPABILITY_THROW).thrown)
        assertEquals(null, offeredThrown(null).thrown)
    }

    /** The session goes on over another connection: the file is offered at once and goes on where it stopped. */
    @Test
    fun goesOnAtOnceInASessionThatGoesOn() =
        runBlocking {
            manager.retryPause = 1.minutes
            val bytes = Random.nextBytes(3_000_000)
            val file = File(context.cacheDir, "film.mp4").apply { writeBytes(bytes) }
            val line = MutableStateFlow(SessionLine())
            val offsets = CopyOnWriteArrayList<Long>()
            var got = ByteArray(0)
            TestTls
                .startDataServer(pc) { data ->
                    val header = TransferStream.readHeader(data.source)
                    offsets += header.offset
                    if (got.isEmpty()) {
                        got = data.source.readByteArray(200_000)
                        // The connection hangs; only the session's own one tells that it is dead.
                        line.value = SessionLine(1, open = false)
                        runCatching { while (!data.source.exhausted()) data.source.skip(1) }
                        line.value = SessionLine(2)
                        return@startDataServer
                    }
                    got += data.source.readByteArray(bytes.size - header.offset)
                    fromPc(completed(header.transfer_id))
                    data.source.exhausted()
                }.use { server ->
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    connect(server, line) { body ->
                        val offer = (body as? Envelope.Body.TransferOffer)?.value ?: return@connect
                        fromPc(
                            Envelope.Body.TransferAccept(
                                TransferAccept(
                                    transfer_id = offer.transfer_id,
                                    accepted = true,
                                    resume_from = got.size.toLong(),
                                ),
                            ),
                        )
                    }
                    assertEquals(SendResult.STARTED, manager.send(listOf(Uri.fromFile(file))))
                    val record = withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }.single()
                    assertEquals(TransferOutcome.COMPLETED, record.outcome)
                    handler.cancelAndJoin()
                }
            assertEquals(listOf(0L, 200_000L), offsets.toList())
            assertContentEquals(bytes, got)
        }

    @Test
    fun goesOnSendingWhereThePcStopped() =
        runBlocking {
            val bytes = Random.nextBytes(3_000_000)
            val file = File(context.cacheDir, "film.mp4").apply { writeBytes(bytes) }
            val offers = CopyOnWriteArrayList<TransferOffer>()
            val offsets = CopyOnWriteArrayList<Long>()
            var got = ByteArray(0)
            TestTls
                .startDataServer(pc) { data ->
                    val header = TransferStream.readHeader(data.source)
                    offsets += header.offset
                    if (got.isEmpty()) {
                        got = data.source.readByteArray(200_000)
                        return@startDataServer
                    }
                    got += data.source.readByteArray(bytes.size - header.offset)
                    fromPc(completed(header.transfer_id))
                    // The phone closes first, once it knows.
                    data.source.exhausted()
                }.use { server ->
                    connect(server) { body ->
                        if (body !is Envelope.Body.TransferOffer) return@connect
                        offers += body.value
                        val id = body.value.transfer_id
                        val accept = TransferAccept(transfer_id = id, accepted = true, resume_from = got.size.toLong())
                        fromPc(Envelope.Body.TransferAccept(accept))
                    }
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    assertEquals(SendResult.STARTED, manager.send(listOf(Uri.fromFile(file))))
                    val record = withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }.single()
                    handler.cancel()

                    assertEquals(TransferOutcome.COMPLETED, record.outcome)
                    assertContentEquals(bytes, got)
                    assertEquals(listOf(0L, 200_000L), offsets)
                    assertEquals(2, offers.size)
                    assertTrue(offers.all { it.can_resume })
                    assertEquals(offers[0], offers[1], "The same offer again")
                }
        }

    @Test
    fun anOlderPcThatSaysFailedIsNotAskedAgain() =
        runBlocking {
            val file = File(context.cacheDir, "old.bin").apply { writeBytes(Random.nextBytes(3_000_000)) }
            TestTls
                .startDataServer(pc) { data ->
                    val header = TransferStream.readHeader(data.source)
                    val progress =
                        TransferProgress(
                            transfer_id = header.transfer_id,
                            state = TransferState.TRANSFER_STATE_FAILED,
                        )
                    fromPc(Envelope.Body.TransferProgress(progress))
                }.use { server ->
                    connect(server) { body ->
                        if (body !is Envelope.Body.TransferOffer) return@connect
                        val accept = TransferAccept(transfer_id = body.value.transfer_id, accepted = true)
                        fromPc(Envelope.Body.TransferAccept(accept))
                    }
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    manager.send(listOf(Uri.fromFile(file)))
                    val record = withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }.single()
                    handler.cancel()

                    assertEquals(TransferOutcome.FAILED, record.outcome)
                    assertEquals(1, fromPhone.count { it is Envelope.Body.TransferOffer })
                }
        }

    private val parts = listOf(Random.nextBytes(100_000), ByteArray(0), Random.nextBytes(300_000))
    private val offer =
        TransferOffer(
            transfer_id = "from-pc",
            files =
                parts.mapIndexed { i, part ->
                    FileInfo(file_id = "$i", name = "$i.bin", size = part.size.toLong(), sha256 = part.sha())
                },
            total_bytes = parts.sumOf { it.size.toLong() },
            can_resume = true,
        )
    private val all = parts.reduce(ByteArray::plus)

    private fun ByteArray.sha() = toByteString().sha256()

    @Test
    fun goesOnReceivingWhereItStopped() =
        runBlocking {
            val offsets = CopyOnWriteArrayList<Long>()
            TestTls
                .startDataServer(pc) { data ->
                    val header = TransferStream.readHeader(data.source)
                    offsets += header.offset
                    val from = header.offset.toInt()
                    val until = if (from == 0) 250_000 else all.size
                    data.sink.write(all, from, until - from)
                    data.sink.flush()
                }.use { server ->
                    connect(server)
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    fromPc(Envelope.Body.TransferOffer(offer))
                    withTimeout(20.seconds) { manager.active.first { list -> list.any { it.waiting } } }
                    assertEquals(0, fromPhone.count { it.failed }, "Neither side reports a failure")

                    fromPc(Envelope.Body.TransferOffer(offer))
                    val record = withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }.single()
                    handler.cancel()

                    assertEquals(TransferOutcome.COMPLETED, record.outcome)
                    assertEquals(listOf(0L, 250_000L), offsets)
                    val resumed =
                        fromPhone.filterIsInstance<Envelope.Body.TransferAccept>().map {
                            it.value.resume_from
                        }
                    assertEquals(listOf(0L, 250_000L), resumed)
                    val saved =
                        FakeDownloads.folder
                            .listFiles()
                            .orEmpty()
                            .sortedBy { it.name.toLong() }
                    assertEquals(parts.map { it.sha() }, saved.takeLast(parts.size).map { it.readBytes().sha() })
                }
        }

    @Test
    fun startsOverWhenTheFilesChangedOnThePc() =
        runBlocking {
            val changed = Random.nextBytes(50_000)
            TestTls
                .startDataServer(pc) { data ->
                    val header = TransferStream.readHeader(data.source)
                    if (fromPhone.count { it is Envelope.Body.TransferAccept } == 1) {
                        data.sink.write(all, 0, 250_000)
                    } else {
                        assertEquals(0L, header.offset)
                        data.sink.write(changed)
                    }
                    data.sink.flush()
                }.use { server ->
                    connect(server)
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    fromPc(Envelope.Body.TransferOffer(offer))
                    withTimeout(20.seconds) { manager.active.first { list -> list.any { it.waiting } } }
                    val file = FileInfo(name = "0.bin", size = changed.size.toLong(), sha256 = changed.sha())
                    fromPc(
                        Envelope.Body.TransferOffer(
                            offer.copy(files = listOf(file), total_bytes = changed.size.toLong()),
                        ),
                    )
                    val record = withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }.single()
                    handler.cancel()

                    assertEquals(TransferOutcome.COMPLETED, record.outcome)
                    assertEquals(3, FakeDownloads.deleted.size, "What came before is thrown away")
                }
        }

    @Test
    fun aTransferCancelledHereIsDeclinedWhenThePcOffersItAgain() =
        runBlocking {
            val pcSide = TestTls.startDataServer(pc) { data -> TransferStream.readHeader(data.source) }
            pcSide.use { server ->
                connect(server)
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                withTimeout(20.seconds) { manager.active.first { list -> list.any { it.waiting } } }
                manager.cancel(offer.transfer_id)
                val record = withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }.single()
                assertEquals(TransferOutcome.CANCELLED, record.outcome)

                fromPhone.clear()
                fromPc(Envelope.Body.TransferOffer(offer))
                val answer =
                    withTimeout(20.seconds) {
                        while (fromPhone.none { it is Envelope.Body.TransferAccept }) delay(10)
                        fromPhone.filterIsInstance<Envelope.Body.TransferAccept>().single()
                    }
                handler.cancel()
                assertEquals(false, answer.value.accepted)
            }
        }

    /** A PC whose data connections break after the first 250 000 bytes, once. */
    private fun breakingOnce(offsets: MutableList<Long> = CopyOnWriteArrayList()) =
        TestTls.startDataServer(pc) { data ->
            val header = TransferStream.readHeader(data.source)
            val first = offsets.isEmpty()
            offsets += header.offset
            val from = header.offset.toInt()
            data.sink.write(all, from, (if (first) 250_000 else all.size) - from)
            data.sink.flush()
        }

    private suspend fun untilWaiting() =
        withTimeout(20.seconds) { manager.active.first { list -> list.any { it.waiting } } }

    private suspend fun record() = withTimeout(20.seconds) { history.records.first { it.isNotEmpty() } }.first()

    private suspend fun until(condition: () -> Boolean) = withTimeout(20.seconds) { while (!condition()) delay(10) }

    private val answers get() = fromPhone.filterIsInstance<Envelope.Body.TransferAccept>().map { it.value }

    private val pauses get() = fromPhone.filterIsInstance<Envelope.Body.TransferPause>().map { it.value.paused }

    private fun pcPauses(paused: Boolean) =
        fromPc(Envelope.Body.TransferPause(TransferPause(transfer_id = offer.transfer_id, paused = paused)))

    @Test
    fun aPausedSendWaitsAndGoesOnWhereItStopped() =
        runBlocking {
            val bytes = Random.nextBytes(3_000_000)
            val file = File(context.cacheDir, "paused.mp4").apply { writeBytes(bytes) }
            var got = ByteArray(0)
            TestTls
                .startDataServer(pc) { data ->
                    val header = TransferStream.readHeader(data.source)
                    if (got.isEmpty()) {
                        got = data.source.readByteArray(200_000)
                        // The PC reads no further, so the phone hangs in a write.
                        while (pauses.isEmpty()) Thread.sleep(10)
                        return@startDataServer
                    }
                    got += data.source.readByteArray(bytes.size - header.offset)
                    fromPc(completed(header.transfer_id))
                    data.source.exhausted()
                }.use { server ->
                    connect(server) { body ->
                        if (body !is Envelope.Body.TransferOffer) return@connect
                        val id = body.value.transfer_id
                        val accept = TransferAccept(transfer_id = id, accepted = true, resume_from = got.size.toLong())
                        fromPc(Envelope.Body.TransferAccept(accept))
                    }
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    manager.send(listOf(Uri.fromFile(file)))
                    until { got.isNotEmpty() }
                    val shown = manager.active.value.single()
                    assertTrue(shown.canPause)
                    manager.pause(shown.id, true)
                    until { pauses.isNotEmpty() }
                    assertTrue(
                        manager.active.value
                            .single()
                            .paused,
                    )
                    delay(400)
                    assertEquals(1, fromPhone.count { it is Envelope.Body.TransferOffer }, "Not offered while paused")

                    manager.pause(shown.id, false)
                    val record = record()
                    handler.cancel()
                    assertEquals(TransferOutcome.COMPLETED, record.outcome)
                    assertContentEquals(bytes, got)
                    assertEquals(listOf(true, false), pauses)
                }
        }

    @Test
    fun aSendPausedWithItsLastBytesOnTheWayGoesOn() =
        runBlocking {
            val bytes = Random.nextBytes(230_000)
            val file = File(context.cacheDir, "last.mp4").apply { writeBytes(bytes) }
            var got = ByteArray(0)
            TestTls
                .startDataServer(pc) { data ->
                    val header = TransferStream.readHeader(data.source)
                    if (got.isEmpty()) {
                        got = data.source.readByteArray(200_000)
                        // The rest fits into the socket: the phone has written everything, the PC has not read it.
                        while (pauses.isEmpty()) Thread.sleep(10)
                        return@startDataServer
                    }
                    got += data.source.readByteArray(bytes.size - header.offset)
                    fromPc(completed(header.transfer_id))
                    data.source.exhausted()
                }.use { server ->
                    connect(server) { body ->
                        if (body !is Envelope.Body.TransferOffer) return@connect
                        val id = body.value.transfer_id
                        val accept = TransferAccept(transfer_id = id, accepted = true, resume_from = got.size.toLong())
                        fromPc(Envelope.Body.TransferAccept(accept))
                    }
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    manager.send(listOf(Uri.fromFile(file)))
                    until { got.isNotEmpty() }
                    until {
                        manager.active.value
                            .single()
                            .bytesDone == bytes.size.toLong()
                    }
                    val shown = manager.active.value.single()
                    assertTrue(shown.canPause)
                    manager.pause(shown.id, true)
                    until { pauses.isNotEmpty() }
                    assertTrue(
                        manager.active.value
                            .single()
                            .paused,
                    )
                    delay(400)
                    assertEquals(1, fromPhone.count { it is Envelope.Body.TransferOffer }, "Not offered while paused")

                    manager.pause(shown.id, false)
                    val record = record()
                    handler.cancel()
                    assertEquals(TransferOutcome.COMPLETED, record.outcome)
                    assertContentEquals(bytes, got)
                    assertEquals(listOf(true, false), pauses)
                }
        }

    @Test
    fun thePcPausesWhatItSendsAndLetsItGoOn() =
        runBlocking {
            val offsets = CopyOnWriteArrayList<Long>()
            breakingOnce(offsets).use { server ->
                connect(server)
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                untilWaiting()
                pcPauses(true)
                withTimeout(20.seconds) { manager.active.first { list -> list.any { it.paused } } }

                // An offer that crossed the pause on its way is not taken.
                fromPc(Envelope.Body.TransferOffer(offer))
                until { pauses == listOf(true) }
                assertEquals(1, answers.size)

                pcPauses(false)
                fromPc(Envelope.Body.TransferOffer(offer))
                val record = record()
                handler.cancel()
                assertEquals(TransferOutcome.COMPLETED, record.outcome)
                assertEquals(listOf(0L, 250_000L), offsets)
                assertEquals(0, fromPhone.count { it.failed })
            }
        }

    @Test
    fun aTransferPausedTooLongIsCancelledOnBothSides() =
        runBlocking {
            manager.heldAtMost = 200.milliseconds
            breakingOnce().use { server ->
                connect(server)
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                untilWaiting()
                manager.pause(offer.transfer_id, true)
                assertEquals(TransferOutcome.CANCELLED, record().outcome)
                until { fromPhone.any { it is Envelope.Body.TransferCancel } }
                handler.cancel()
            }
        }

    @Test
    fun aPauseWhileThePcWasAwayIsToldWhenItIsBack() =
        runBlocking {
            breakingOnce().use { server ->
                connect(server)
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                untilWaiting()
                messenger.onSession(LinkPath.WIFI, null)
                manager.pause(offer.transfer_id, true)
                delay(100)
                assertTrue(pauses.isEmpty())
                connect(server)
                until { pauses == listOf(true) }
                handler.cancel()
            }
        }

    @Test
    fun aStorageThatRefusesIsNotABrokenConnection() =
        runBlocking {
            FakeDownloads.refuses = true
            breakingOnce().use { server ->
                connect(server)
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                assertEquals(TransferOutcome.FAILED, record().outcome)
                assertEquals(1, fromPhone.count { it.failed }, "The PC hears it at once")
                handler.cancel()
            }
        }

    @Test
    fun startsOverWhenTheHalfFileIsGone() =
        runBlocking {
            val offsets = CopyOnWriteArrayList<Long>()
            breakingOnce(offsets).use { server ->
                connect(server)
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                untilWaiting()
                FakeDownloads.folder
                    .listFiles()!!
                    .maxBy { it.name.toLong() }
                    .delete()
                fromPc(Envelope.Body.TransferOffer(offer))
                assertEquals(TransferOutcome.COMPLETED, record().outcome)
                assertEquals(listOf(0L, 0L), offsets)
                assertEquals(listOf(0L, 0L), answers.map { it.resume_from })
                handler.cancel()
            }
        }

    @Test
    fun everythingHereIsCompletedAlsoWhenThePcDoesNotHearIt() =
        runBlocking {
            TestTls
                .startDataServer(pc) { data ->
                    val header = TransferStream.readHeader(data.source)
                    data.sink.write(all, header.offset.toInt(), all.size - header.offset.toInt())
                    data.sink.flush()
                }.use { server ->
                    var deaf = true
                    connect(server) { body ->
                        val completed =
                            body is Envelope.Body.TransferProgress &&
                                body.value.state == TransferState.TRANSFER_STATE_COMPLETED
                        if (completed && deaf) throw IOException("Broken pipe")
                    }
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    fromPc(Envelope.Body.TransferOffer(offer))
                    assertEquals(TransferOutcome.COMPLETED, record().outcome)
                    assertTrue(FakeDownloads.deleted.isEmpty())

                    deaf = false
                    fromPhone.clear()
                    fromPc(Envelope.Body.TransferOffer(offer))
                    until {
                        fromPhone.any {
                            it is Envelope.Body.TransferProgress &&
                                it.value.state == TransferState.TRANSFER_STATE_COMPLETED
                        }
                    }
                    assertEquals(all.size.toLong(), answers.single().resume_from)
                    handler.cancel()
                }
        }

    @Test
    fun aWriteEndsWhenThePcIsGone() =
        runBlocking {
            val file = File(context.cacheDir, "big.bin").apply { writeBytes(ByteArray(40_000_000)) }
            val stuck = CompletableDeferred<Unit>()
            val released = CountDownLatch(1)
            TestTls
                .startDataServer(pc) { data ->
                    TransferStream.readHeader(data.source)
                    stuck.complete(Unit)
                    // Reads nothing more, as a PC that fell asleep.
                    released.await()
                }.use { server ->
                    connect(server) { body ->
                        if (body !is Envelope.Body.TransferOffer) return@connect
                        val accept = TransferAccept(transfer_id = body.value.transfer_id, accepted = true)
                        fromPc(Envelope.Body.TransferAccept(accept))
                    }
                    val handler = launch(Dispatchers.Default) { manager.run() }
                    messenger.awaitListener()
                    manager.send(listOf(Uri.fromFile(file)))
                    withTimeout(20.seconds) { stuck.await() }
                    delay(300)
                    messenger.onSession(LinkPath.WIFI, null)
                    untilWaiting()
                    manager.leave()
                    assertEquals(TransferOutcome.CANCELLED, record().outcome)
                    released.countDown()
                    handler.cancel()
                }
        }

    @Test
    fun turningTheConnectionOffEndsTheWaitAndKeepsTheBytes() =
        runBlocking {
            val offsets = CopyOnWriteArrayList<Long>()
            breakingOnce(offsets).use { server ->
                connect(server)
                val first = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                untilWaiting()
                first.cancelAndJoin()
                assertEquals(TransferOutcome.FAILED, record().outcome)
                assertTrue(manager.active.value.isEmpty())
                assertTrue(FakeDownloads.deleted.isEmpty())

                val second = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                withTimeout(20.seconds) {
                    history.records.first { it.first().outcome == TransferOutcome.COMPLETED }
                }
                assertEquals(listOf(0L, 250_000L), offsets)
                second.cancel()
            }
        }

    @Test
    fun leavingTellsThePcAndIsRememberedAfterARestart() =
        runBlocking {
            breakingOnce().use { server ->
                connect(server)
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                untilWaiting()
                manager.leave()
                val told = fromPhone.filterIsInstance<Envelope.Body.TransferCancel>().map { it.value.transfer_id }
                assertEquals(listOf(offer.transfer_id), told, "Before the connection closes")
                assertEquals(TransferOutcome.CANCELLED, record().outcome)
                until { FakeDownloads.deleted.isNotEmpty() }
                handler.cancelAndJoin()

                val restarted = TransferManager(context, messenger, history)
                val again = launch(Dispatchers.Default) { restarted.run() }
                messenger.awaitListener()
                fromPhone.clear()
                fromPc(Envelope.Body.TransferOffer(offer))
                until { answers.isNotEmpty() }
                assertEquals(false, answers.single().accepted)
                again.cancel()
            }
        }

    @Test
    fun whatThisPcDidNotHearIsNotForTheNextOne() =
        runBlocking {
            breakingOnce().use { server ->
                connect(server)
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                fromPc(Envelope.Body.TransferOffer(offer))
                untilWaiting()
                messenger.clear()
                manager.leavePc()
                assertEquals(TransferOutcome.CANCELLED, record().outcome)
                until { manager.active.value.isEmpty() }
                handler.cancelAndJoin()

                val another = launch(Dispatchers.Default) { manager.run() }
                fromPhone.clear()
                connect(server)
                messenger.awaitListener()
                delay(200)
                assertTrue(fromPhone.none { it is Envelope.Body.TransferCancel })
                another.cancel()
            }
        }

    @Test
    fun aPhotoThatDisconnectingInterruptsIsStillWanted() =
        runBlocking {
            val file = File(context.cacheDir, "photo.jpg").apply { writeText("photo") }
            val offered = CompletableDeferred<Unit>()
            breakingOnce().use { server ->
                connect(server) { if (it is Envelope.Body.TransferOffer) offered.complete(Unit) }
                val handler = launch(Dispatchers.Default) { manager.run() }
                messenger.awaitListener()
                val ending = async { manager.backUp(OutgoingFile.open(context, Uri.fromFile(file))!!) }
                withTimeout(20.seconds) { offered.await() }
                manager.leave()
                assertEquals(Ending.BROKEN, withTimeout(20.seconds) { ending.await() })
                assertEquals(1, fromPhone.count { it is Envelope.Body.TransferCancel })
                handler.cancel()
            }
        }

    private val Envelope.Body.failed: Boolean
        get() =
            this is Envelope.Body.TransferProgress &&
                value.state == TransferState.TRANSFER_STATE_FAILED

    /** Messages delivered before anyone collects would be lost. */
    private suspend fun PcMessenger.awaitListener() = withTimeout(10.seconds) { incomingListeners.first { it > 0 } }
}

/** MediaStore's Downloads as plain files, named by their row id. */
class FakeDownloads : ContentProvider() {
    private var lastId = 0L

    override fun onCreate(): Boolean = true

    override fun insert(
        uri: Uri,
        values: ContentValues?,
    ): Uri {
        if (refuses) throw IllegalStateException("Failed to build unique file")
        return ContentUris.withAppendedId(uri, ++lastId)
    }

    override fun openFile(
        uri: Uri,
        mode: String,
    ): ParcelFileDescriptor =
        ParcelFileDescriptor.open(File(folder, uri.lastPathSegment!!), ParcelFileDescriptor.parseMode(mode))

    override fun delete(
        uri: Uri,
        selection: String?,
        args: Array<out String>?,
    ): Int {
        deleted += uri
        return if (File(folder, uri.lastPathSegment!!).delete()) 1 else 0
    }

    override fun update(
        uri: Uri,
        values: ContentValues?,
        selection: String?,
        args: Array<out String>?,
    ): Int = 1

    override fun query(
        uri: Uri,
        projection: Array<out String>?,
        selection: String?,
        args: Array<out String>?,
        order: String?,
    ): Cursor? = null

    override fun getType(uri: Uri): String? = null

    companion object {
        lateinit var folder: File
        val deleted = CopyOnWriteArrayList<Uri>()
        var refuses = false
    }
}
