package com.fenpo.android.core.media

import com.fenpo.protocol.v1.StreamPacket
import okio.ByteString.Companion.encodeUtf8
import org.junit.Test
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

class VideoGateTest {
    private val gate = VideoGate()

    private fun VideoGate.open(
        data: String,
        key: Boolean = false,
        config: Boolean = false,
    ) = open(StreamPacket(data_ = data.encodeUtf8(), key_frame = key, codec_config = config))?.decodeToString()

    @Test
    fun startsWithTheKeyFrameAndItsParameters() {
        assertNull(gate.open("p1"))
        assertNull(gate.open("sps", config = true))
        assertNull(gate.open("p2"))
        assertTrue(gate.waiting)
        assertEquals("spsK", gate.open("K", key = true))
        assertEquals("p3", gate.open("p3"))
        assertFalse(gate.waiting)
    }

    @Test
    fun afterALossOnlyTheNextKeyFrameHelps() {
        gate.open("sps", config = true)
        gate.open("K", key = true)
        gate.lost()
        assertNull(gate.open("p"))
        assertEquals("spsK2", gate.open("K2", key = true))
    }

    @Test
    fun emptyPicturesAndHugeParametersAreIgnored() {
        gate.open("sps", config = true)
        gate.open("x".repeat(5000), config = true)
        assertNull(gate.open("", key = true))
        assertEquals("spsK", gate.open("K", key = true))
    }

    @Test
    fun keyFramesAreAskedForNowAndThen() {
        val requests = KeyFrameRequests(everyMs = 500)
        assertTrue(requests.due(0))
        assertFalse(requests.due(499))
        assertTrue(requests.due(500))
    }
}
