package com.fenpo.android.core.transport.media

import com.fenpo.protocol.v1.DatagramMissing
import com.fenpo.protocol.v1.DatagramPiece
import com.fenpo.protocol.v1.DatagramProbe
import com.fenpo.protocol.v1.DatagramReport
import com.fenpo.protocol.v1.MediaDatagram
import com.fenpo.protocol.v1.StreamPacket
import com.fenpo.protocol.v1.StreamTrack
import okio.ByteString.Companion.toByteString
import kotlin.random.Random
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class DatagramTest {
    private val key = ByteArray(32) { (it + 1).toByte() }
    private val pc = DatagramSeal(key, DatagramSeal.Side.PC)
    private var time = 0L
    private val shown = mutableListOf<StreamPacket>()
    private val reports = mutableListOf<DatagramReport>()
    private val receiver =
        DatagramReceiver(key, { time }, shown::add) { reports += pcOpens(it) }

    private fun pcOpens(datagram: ByteArray) =
        (DatagramSeal(key, DatagramSeal.Side.PC).open(datagram)!!.message.body as MediaDatagram.Body.Report).value

    private fun pieces(
        picture: Int,
        size: Int,
        key: Boolean = false,
        config: Int = 0,
    ): List<DatagramPiece> {
        val data = Random(picture).nextBytes(size).toList().chunked(1100)
        return data.mapIndexed { index, bytes ->
            DatagramPiece(
                picture = picture,
                index = index,
                count = data.size,
                pts_us = picture * 1000L,
                key_frame = key,
                config_length = config,
                data_ = bytes.toByteArray().toByteString(),
            )
        }
    }

    private fun arrives(piece: DatagramPiece) =
        receiver.take(pc.seal(MediaDatagram(body = MediaDatagram.Body.Piece(piece))))

    private fun probe(picture: Int) = receiver.take(pc.seal(probeOf(DatagramProbe(sent_ms = 7, picture = picture))))

    private fun probeOf(probe: DatagramProbe) = MediaDatagram(body = MediaDatagram.Body.Probe(probe))

    private fun pass(ms: Int) =
        repeat(ms) {
            time++
            receiver.tick()
        }

    /** The same bytes are in the tests of the PC and of the iPhone. */
    @Test
    fun theFormIsTheOneOfThePc() {
        val datagram = pc.seal(probeOf(DatagramProbe(sent_ms = 1234, picture = 5)))
        assertEquals(
            "0000000000000001320e69c5bdd88e40341ee91bf57df6449d69c906ce2f31",
            datagram.toByteString().hex(),
        )
        assertEquals(probeOf(DatagramProbe(sent_ms = 1234, picture = 5)), DatagramSeal(key).open(datagram)!!.message)
        assertNull(pc.open(datagram))
        datagram[datagram.size - 1] = 0
        assertNull(DatagramSeal(key).open(datagram))
        assertNull(DatagramSeal(key).open(ByteArray(5)))
    }

    @Test
    fun aKeyFrameComesWithItsParameterSets() {
        pieces(1, 5000, key = true, config = 30).reversed().forEach(::arrives)
        assertEquals(listOf(30, 4970), shown.map { it.data_.size })
        assertTrue(shown[0].codec_config)
        assertTrue(shown[1].key_frame)
        assertEquals(Random(1).nextBytes(5000).toList(), shown.flatMap { it.data_.toByteArray().toList() })
    }

    @Test
    fun whatIsMissingIsAskedForAndThenShownInOrder() {
        pieces(1, 3000, key = true).forEach(::arrives)
        val second = pieces(2, 5000)
        second.filter { it.index !in 1..2 }.forEach(::arrives)
        pieces(3, 100).forEach(::arrives)
        assertEquals(listOf(1000L), shown.map { it.pts_us })
        pass(5)
        assertEquals(listOf(DatagramMissing(picture = 2, index = listOf(1, 2))), reports.last().missing)
        second.filter { it.index in 1..2 }.forEach(::arrives)
        assertEquals(listOf(1000L, 2000L, 3000L), shown.map { it.pts_us })
        assertFalse(reports.last().key_frame_wanted)
    }

    @Test
    fun aLostLastPictureIsNoticedThroughAProbe() {
        pieces(1, 3000, key = true).forEach(::arrives)
        probe(2)
        pass(30)
        assertEquals(listOf(DatagramMissing(picture = 2)), reports.flatMap { it.missing }.distinct())
    }

    @Test
    fun givesUpAndGoesOnWithAKeyFrame() {
        pieces(1, 3000, key = true).forEach(::arrives)
        pieces(3, 100).forEach(::arrives)
        pass(300)
        assertTrue(reports.last().key_frame_wanted)
        pieces(4, 100).forEach(::arrives)
        assertEquals(listOf(1000L), shown.map { it.pts_us })
        pieces(5, 3000, key = true).forEach(::arrives)
        pieces(2, 100).forEach(::arrives)
        pieces(6, 100).forEach(::arrives)
        assertEquals(listOf(1000L, 5000L, 6000L), shown.map { it.pts_us })
    }

    @Test
    fun aProbeIsAnsweredAtOnceAndNothingWithoutOne() {
        pass(100)
        assertTrue(reports.isEmpty())
        time = 500
        assertTrue(probe(0))
        receiver.tick()
        assertEquals(DatagramReport(sent_ms = 7, arrived_ms = 500, highest = 1, received = 1), reports.single())
        pass(200)
        assertEquals(1, reports.size)
    }

    @Test
    fun nonsenseIsLeftOut() {
        val piece = pieces(1, 100).single()
        listOf(
            piece.copy(picture = 0),
            piece.copy(picture = -4),
            piece.copy(index = 3),
            piece.copy(index = -1),
            piece.copy(count = 1_000_000),
            piece.copy(count = 0),
        ).forEach(::arrives)
        assertTrue(shown.isEmpty())
        probe(Int.MAX_VALUE)
        receiver.tick()
        assertTrue(reports.last().key_frame_wanted)
    }

    @Test
    fun picturesOfTheOldWayComeTooLate() {
        val times = mutableListOf<Long>()
        val joined = NewestFirst { times += it.pts_us }

        fun video(
            pts: Long,
            config: Boolean = false,
            key: Boolean = false,
        ) = joined.take(StreamPacket(pts_us = pts, codec_config = config, key_frame = key))

        video(1, config = true)
        video(1, key = true)
        video(2)
        video(5, config = true)
        video(5, key = true)
        video(3)
        video(6)
        joined.take(StreamPacket(track = StreamTrack.STREAM_TRACK_AUDIO, pts_us = 1))
        assertEquals(listOf(1L, 1, 2, 5, 5, 6, 1), times)
    }
}
