package com.fenpo.android.core.host

import com.fenpo.android.core.pairing.PairingClient
import com.fenpo.android.core.pairing.PairingError
import com.fenpo.android.core.pairing.PairingOutcome
import com.fenpo.android.core.pairing.PairingUri
import com.fenpo.android.core.pairing.PairingUriResult
import com.fenpo.android.core.transport.Endpoint
import com.fenpo.android.core.transport.MediaFraming
import com.fenpo.android.core.transport.TransferStream
import com.fenpo.android.core.transport.session.LocalDevice
import com.fenpo.android.core.transport.testing.TestTls
import com.fenpo.android.core.transport.tls.DataConnection
import com.fenpo.android.core.transport.tls.EnvelopeConnection
import com.fenpo.android.core.transport.tls.TlsConnector
import com.fenpo.android.core.transport.tls.sha256
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.ClipboardItem
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.ErrorCode
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.Ping
import com.fenpo.protocol.v1.StreamPacket
import com.fenpo.protocol.v1.TransferStreamHeader
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancel
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import okio.ByteString
import okio.ByteString.Companion.encodeUtf8
import java.net.InetAddress
import java.net.ServerSocket
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.test.AfterTest
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertIs
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TestTimeSource

/** The other phone here is the app's own client, over real TLS. */
class HostServerTest {
    private val phone = TestTls.identity("phone")
    private val stranger = TestTls.identity("other")
    private val host = TestTls.identity("pc")
    private val clock = TestTimeSource()
    private val codes = PairingCodes(time = clock)
    private val policy = Policy()
    private val scope = CoroutineScope(Dispatchers.IO)
    private val listener = ServerSocket(0, 50, InetAddress.getLoopbackAddress())
    private val endpoint = Endpoint(listener.inetAddress.hostAddress, listener.localPort)
    private val server = HostServer(host, codes, policy, askLimit = 300.milliseconds)

    init {
        scope.launch { server.run(listener) }
    }

    @AfterTest
    fun stop() = scope.cancel()

    @Test
    fun pairsWithTheAppsOwnClient() =
        run {
            val uri = code()
            val outcome = assertIs<PairingOutcome.Paired>(client().pair(uri))
            outcome.connection.use {
                assertEquals("host", outcome.pc.pcId)
                assertEquals("Test phone", outcome.pc.pcName)
                assertEquals(setOf(Capability.CAPABILITY_CLIPBOARD), outcome.pc.session.capabilities)
                assertEquals(listOf(Guest("guest", "Tablet", phone.certificate.sha256())), policy.guests)
                assertEquals(listOf("Tablet"), policy.asked)
            }
        }

    @Test
    fun aCodeIsGoodOnce() =
        run {
            val uri = code()
            assertIs<PairingOutcome.Paired>(client().pair(uri)).connection.close()
            assertEquals(PairingError.TOKEN_INVALID, failure(uri))
            assertEquals(1, policy.asked.size)
        }

    @Test
    fun anOldOrHiddenCodeIsWorthNothing() =
        run {
            val old = code()
            clock += 301.seconds
            assertEquals(PairingError.TOKEN_EXPIRED, failure(old))
            val hidden = code()
            codes.drop()
            assertEquals(PairingError.TOKEN_INVALID, failure(hidden))
            assertTrue(policy.asked.isEmpty())
        }

    @Test
    fun theUserDecides() =
        run {
            policy.answer = { false }
            assertEquals(PairingError.REJECTED_BY_USER, failure(code()))
            policy.answer = { awaitCancellation() }
            assertEquals(PairingError.NO_ANSWER, failure(code()))
            assertTrue(policy.guests.isEmpty())
        }

    @Test
    fun aStrangerGetsNothing() =
        run {
            val control = connector(stranger).connect(endpoint, pin)
            control.send(Envelope.Body.Hello(device.hello()))
            val error = assertIs<Envelope.Body.Error>(control.receive(LIMIT)?.body)
            assertEquals(ErrorCode.ERROR_CODE_NOT_PAIRED, error.value.code)
            control.close()

            connector(stranger).connectData(endpoint, pin).use { data ->
                TransferStream.writeHeader(data.sink, TransferStreamHeader(transfer_id = "t"))
                data.setReadTimeout(LIMIT)
                assertTrue(runCatching { data.source.exhausted() }.getOrDefault(true))
            }
            connector(stranger).connectData(endpoint, pin).use { data ->
                MediaFraming.writeOpen(data.sink, MediaStreamOpen(stream_id = "s"))
                data.setReadTimeout(LIMIT)
                assertTrue(runCatching { data.source.exhausted() }.getOrDefault(true))
            }
            assertTrue(policy.transfers.isEmpty())
            assertTrue(policy.streams.isEmpty())
        }

    @Test
    fun answersPingAndPassesTheRestOn() =
        run {
            val control = connected()
            val ping = control.send(Envelope.Body.Ping(Ping(nonce = 7)))
            val pong = control.receive(LIMIT)
            assertEquals(ping, pong?.reply_to)
            assertEquals(7, assertIs<Envelope.Body.Pong>(pong?.body).value.nonce)

            val item = ClipboardItem(item_id = "1", content = ClipboardItem.Content.Text("hello"))
            control.send(Envelope.Body.Clipboard(item))
            assertEquals(item, assertIs<Envelope.Body.Clipboard>(policy.came.receive().body).value)
            control.close()
        }

    @Test
    fun aGuestThatCannotBeServedIsSentAway() =
        run {
            policy.broken = true
            val control = connected()
            control.send(Envelope.Body.Clipboard(ClipboardItem(item_id = "1")))
            assertTrue(runCatching { control.receive(LIMIT) == null }.getOrDefault(true))
            policy.broken = false
            connected().close()
        }

    @Test
    fun aNewConnectionReplacesTheOneBefore() =
        run {
            val first = connected()
            val second = connected()
            assertTrue(runCatching { first.receive(LIMIT) == null }.getOrDefault(true))
            second.send(Envelope.Body.Ping(Ping(nonce = 1)))
            assertIs<Envelope.Body.Pong>(second.receive(LIMIT)?.body)
            assertEquals(1, server.connected.size)
            second.close()
        }

    @Test
    fun saysHelloAgainWhenItOffersSomethingElse() =
        run {
            val control = connected()
            policy.offers += Capability.CAPABILITY_PC_SCREEN
            server.offerChanged()
            val hello = assertIs<Envelope.Body.Hello>(control.receive(LIMIT)?.body).value
            assertTrue(Capability.CAPABILITY_PC_SCREEN in hello.capabilities)
            control.close()
        }

    @Test
    fun aRemovedPhoneIsToldAndSentAway() =
        run {
            val control = connected()
            policy.guests.clear()
            server.dismiss(phone.certificate.sha256())
            val error = assertIs<Envelope.Body.Error>(control.receive(LIMIT)?.body).value
            assertEquals(ErrorCode.ERROR_CODE_NOT_PAIRED, error.code)
            assertTrue(runCatching { control.receive(LIMIT) }.getOrNull() == null)
        }

    @Test
    fun aPhoneRemovedWhileItConnectsIsSentAway() =
        run {
            policy.guests += Guest("guest", "Tablet", phone.certificate.sha256())
            policy.removedOnceSeen = true
            val control = connector().connect(endpoint, pin)
            control.send(Envelope.Body.Hello(device.hello()))
            val error = assertIs<Envelope.Body.Error>(control.receive(LIMIT)?.body).value
            assertEquals(ErrorCode.ERROR_CODE_NOT_PAIRED, error.code)
            control.close()
        }

    @Test
    fun givesDataConnectionsToWhomTheyAreFor() =
        run {
            policy.guests += Guest("guest", "Tablet", phone.certificate.sha256())
            connector().connectData(endpoint, pin).use { data ->
                TransferStream.writeHeader(data.sink, TransferStreamHeader(transfer_id = "file", offset = 3))
                data.sink.writeUtf8("bytes").flush()
                assertEquals("bytes", data.source.readUtf8(5))
            }
            assertEquals(TransferStreamHeader(transfer_id = "file", offset = 3), policy.transfers.single())
            connector().connectData(endpoint, pin).use { data ->
                MediaFraming.writeOpen(data.sink, MediaStreamOpen(stream_id = "screen"))
                assertEquals("picture".encodeUtf8(), MediaFraming.readPacket(data.source)?.data_)
                assertNull(MediaFraming.readPacket(data.source))
            }
            assertEquals("screen", policy.streams.single().stream_id)
        }

    private suspend fun connected(): EnvelopeConnection {
        if (policy.guests.isEmpty()) policy.guests += Guest("guest", "Tablet", phone.certificate.sha256())
        val control = connector().connect(endpoint, pin)
        control.send(Envelope.Body.Hello(device.hello()))
        assertIs<Envelope.Body.Hello>(control.receive(LIMIT)?.body)
        return control
    }

    private suspend fun failure(uri: PairingUri) = assertIs<PairingOutcome.Failed>(client().pair(uri)).error

    private fun client() = PairingClient(connector(), device)

    private fun connector(identity: com.fenpo.android.core.transport.tls.TlsIdentity = phone) = TlsConnector(identity)

    /** Through the text of the QR code and back. */
    private fun code(): PairingUri {
        val made = PairingUri(1, "host", "Test phone", listOf(endpoint), pin, codes.next())
        return assertIs<PairingUriResult.Valid>(PairingUri.parse(made.text())).uri.also { assertEquals(made, it) }
    }

    private val pin get() = host.certificate.sha256()

    private val device =
        LocalDevice(
            id = "guest",
            name = "Tablet",
            appVersion = "1.0",
            capabilities = setOf(Capability.CAPABILITY_CLIPBOARD, Capability.CAPABILITY_RING),
            protocolVersions = listOf(1),
        )

    private fun run(test: suspend () -> Unit) = runBlocking { withTimeout(20.seconds) { test() } }

    private class Policy : HostPolicy {
        val guests = CopyOnWriteArrayList<Guest>()
        val asked = CopyOnWriteArrayList<String>()
        val offers = CopyOnWriteArrayList(listOf(Capability.CAPABILITY_CLIPBOARD))
        val transfers = CopyOnWriteArrayList<TransferStreamHeader>()
        val streams = CopyOnWriteArrayList<MediaStreamOpen>()
        val came = Channel<Envelope>(Channel.UNLIMITED)
        var broken = false
        var removedOnceSeen = false
        var answer: suspend () -> Boolean = { true }

        override suspend fun hello() =
            Hello(
                device_id = "host",
                device_name = "Test phone",
                protocol_versions = listOf(1),
                capabilities = offers.toList(),
            )

        override suspend fun guest(certificateSha256: ByteString) =
            guests
                .firstOrNull {
                    it.certificateSha256 == certificateSha256
                }.also { if (removedOnceSeen) guests.clear() }

        override suspend fun allows(name: String): Boolean {
            asked += name
            return answer()
        }

        override suspend fun save(guest: Guest) {
            guests += guest
        }

        override suspend fun serve(session: GuestSession) {
            for (envelope in session.incoming) {
                check(!broken)
                came.send(envelope)
            }
        }

        override suspend fun transfer(
            guest: Guest,
            header: TransferStreamHeader,
            data: DataConnection,
        ) {
            transfers += header
            data.sink.writeUtf8(data.source.readUtf8(5)).flush()
        }

        override suspend fun stream(
            guest: Guest,
            open: MediaStreamOpen,
            data: DataConnection,
        ) {
            streams += open
            MediaFraming.writePacket(data.sink, StreamPacket(data_ = "picture".encodeUtf8()))
            data.sink.flush()
        }

        override fun log(message: String) = println(message)
    }

    private companion object {
        val LIMIT = 5.seconds
    }
}
