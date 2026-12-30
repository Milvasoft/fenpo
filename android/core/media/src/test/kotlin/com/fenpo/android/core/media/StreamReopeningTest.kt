package com.fenpo.android.core.media

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.WifiLine
import com.fenpo.android.core.transport.MediaFraming
import com.fenpo.android.core.transport.media.DatagramSeal
import com.fenpo.android.core.transport.testing.TestTls
import com.fenpo.android.core.transport.testing.TestTlsServer
import com.fenpo.android.core.transport.tls.TlsConnector
import com.fenpo.android.core.transport.tls.sha256
import com.fenpo.protocol.v1.DatagramPiece
import com.fenpo.protocol.v1.MediaDatagram
import com.fenpo.protocol.v1.MediaStreamOpen
import com.fenpo.protocol.v1.StreamKind
import com.fenpo.protocol.v1.StreamPacket
import com.fenpo.protocol.v1.StreamTrack
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import okio.ByteString.Companion.encodeUtf8
import org.junit.Test
import org.junit.runner.RunWith
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetAddress
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.seconds
import kotlin.time.TestTimeSource

/** Streams whose connection breaks while the session goes on, against an in-process TLS server. */
@RunWith(AndroidJUnit4::class)
class StreamReopeningTest {
    private val pc = TestTls.identity("pc")
    private val phone = TestTls.identity("phone")
    private val open = MediaStreamOpen(stream_id = "stream")

    private inner class Way(
        private val server: TestTlsServer,
        override val goesOn: Boolean = true,
    ) : StreamWay {
        override val line = MutableStateFlow<WifiLine?>(WifiLine("session", 0, open = true))

        override suspend fun open() = TlsConnector(phone).connectData(server.endpoint, pc.certificate.sha256())

        fun breaks() {
            line.value = WifiLine("session", 1, open = false)
        }

        fun isBack() {
            line.value = WifiLine("session", 2, open = true)
        }
    }

    private fun video(
        text: String,
        key: Boolean = false,
        config: Boolean = false,
    ) = StreamPacket(
        track = StreamTrack.STREAM_TRACK_VIDEO,
        key_frame = key,
        codec_config = config,
        data_ = text.encodeUtf8(),
    )

    @Test
    fun aStreamGoesOnWithConfigAndKeyFrame() =
        runBlocking(Dispatchers.Default) {
            val opened = Channel<String>(Channel.UNLIMITED)
            val got = Channel<String>(Channel.UNLIMITED)
            TestTls
                .startDataServer(pc) { data ->
                    opened.send(MediaFraming.readOpen(data.source)!!.stream_id)
                    runCatching {
                        while (true) got.send(MediaFraming.readPacket(data.source)?.data_?.utf8() ?: break)
                    }
                }.use { server ->
                    val way = Way(server)
                    lateinit var sender: MediaStreamSender
                    sender =
                        MediaStreamSender(way, open, onCongestion = {}, onReopened = {
                            sender.offer(video("too early"))
                            sender.offer(video("key 2", key = true))
                        })
                    val ran = async { sender.run() }
                    withTimeout(20.seconds) {
                        assertEquals("stream", opened.receive())
                        sender.offer(video("config", config = true))
                        sender.offer(video("key 1", key = true))
                        assertEquals(listOf("config", "key 1"), List(2) { got.receive() })
                        way.breaks()
                        delay(200.milliseconds)
                        sender.offer(video("lost"))
                        way.isBack()
                        assertEquals("stream", opened.receive())
                        assertEquals(listOf("config", "key 2"), List(2) { got.receive() })
                        sender.close()
                        assertTrue(ran.await())
                    }
                }
        }

    @Test
    fun withAnOlderPcItEndsAsBefore() =
        runBlocking(Dispatchers.Default) {
            TestTls.startDataServer(pc) { data -> MediaFraming.readOpen(data.source) }.use { server ->
                val sender = MediaStreamSender(Way(server, goesOn = false), open, onCongestion = {}, onReopened = {})
                val ran = async { sender.run() }
                withTimeout(20.seconds) {
                    while (ran.isActive) {
                        sender.offer(StreamPacket(data_ = "x".encodeUtf8()))
                        delay(20.milliseconds)
                    }
                    assertFalse(ran.await())
                }
            }
        }

    @Test
    fun whatThePhoneReadsIsOpenedAgainAlsoWhenThePcIsSilent() =
        runBlocking(Dispatchers.Default) {
            val opened = Channel<String>(Channel.UNLIMITED)
            var times = 0
            TestTls
                .startDataServer(pc) { data ->
                    opened.send(MediaFraming.readOpen(data.source)!!.stream_id)
                    times++
                    MediaFraming.writePacket(data.sink, video("$times"))
                    data.sink.flush()
                    // Silent until the phone cuts it; the second time the PC ends the stream.
                    if (times == 1) runCatching { data.source.exhausted() }
                }.use { server ->
                    val way = Way(server)
                    val got = Channel<String>(Channel.UNLIMITED)
                    val receiver = MediaStreamReceiver(way, open)
                    val ran = async { receiver.run { got.trySend(it.data_.utf8()) } }
                    withTimeout(20.seconds) {
                        assertEquals("1", got.receive())
                        way.breaks()
                        way.isBack()
                        assertEquals("2", got.receive())
                        assertTrue(ran.await())
                    }
                    assertEquals("stream", opened.receive())
                    assertEquals("stream", opened.receive())
                }
        }

    @Test
    fun picturesOfThePcsScreenComeAsDatagramsToo() =
        runBlocking(Dispatchers.Default) {
            val answered = Channel<Boolean>(Channel.UNLIMITED)
            TestTls
                .startDataServer(pc) { data ->
                    val offer = MediaFraming.readOpen(data.source)!!.datagrams!!
                    val seal = DatagramSeal(offer.key.toByteArray(), DatagramSeal.Side.PC)
                    DatagramSocket().use { socket ->
                        val piece =
                            DatagramPiece(
                                picture = 1,
                                count = 1,
                                pts_us = 5,
                                key_frame = true,
                                data_ = "picture".encodeUtf8(),
                            )
                        val sealed = seal.seal(MediaDatagram(body = MediaDatagram.Body.Piece(piece)))
                        socket.send(DatagramPacket(sealed, sealed.size, InetAddress.getLoopbackAddress(), offer.port))
                        val answer = DatagramPacket(ByteArray(2048), 2048)
                        socket.soTimeout = 5000
                        socket.receive(answer)
                        answered.send(seal.open(answer.data, answer.length)?.message?.body is MediaDatagram.Body.Report)
                    }
                    MediaFraming.writePacket(data.sink, video("late", key = true).copy(pts_us = 4))
                    MediaFraming.writePacket(data.sink, video("next").copy(pts_us = 6))
                    data.sink.flush()
                }.use { server ->
                    val got = Channel<String>(Channel.UNLIMITED)
                    val receiver = MediaStreamReceiver(Way(server), open.copy(kind = StreamKind.STREAM_KIND_PC_SCREEN))
                    val ran = async { receiver.run { got.trySend(it.data_.utf8()) } }
                    withTimeout(20.seconds) {
                        assertEquals(listOf("picture", "next"), List(2) { got.receive() })
                        assertTrue(answered.receive())
                        assertTrue(ran.await())
                    }
                }
        }

    @Test
    fun givesUpWhenItKeepsBreakingWithTheSessionInPlace() {
        val time = TestTimeSource()
        val breaks = StreamBreaks(time)
        assertTrue(breaks.mayTryAgain(moved = false, lived = 1.seconds))
        time += 11.seconds
        assertTrue(breaks.mayTryAgain(moved = false, lived = 1.seconds))
        time += 2.seconds
        assertFalse(breaks.mayTryAgain(moved = false, lived = 1.seconds))
        assertTrue(breaks.mayTryAgain(moved = true, lived = 1.seconds))
        time += 30.seconds
        assertTrue(breaks.mayTryAgain(moved = false, lived = 30.seconds))
    }
}
