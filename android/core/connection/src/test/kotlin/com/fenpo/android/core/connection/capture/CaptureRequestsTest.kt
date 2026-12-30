package com.fenpo.android.core.connection.capture

import android.content.Context
import android.net.Uri
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.PcSession
import com.fenpo.android.core.connection.transfer.TransferManager
import com.fenpo.android.core.data.transfer.TransferHistory
import com.fenpo.android.core.data.transfer.TransferRecord
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.CaptureCancel
import com.fenpo.protocol.v1.CaptureKind
import com.fenpo.protocol.v1.CaptureRequest
import com.fenpo.protocol.v1.CaptureState
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.TransferOffer
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Test
import org.junit.runner.RunWith
import java.io.File
import java.time.LocalDateTime
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.seconds

/** What the PC is told about the photos and documents it asks for. */
@RunWith(AndroidJUnit4::class)
class CaptureRequestsTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val messenger = PcMessenger()
    private val history =
        object : TransferHistory {
            override val records = MutableStateFlow<List<TransferRecord>>(emptyList())

            override suspend fun add(record: TransferRecord) = Unit
        }
    private val manager = TransferManager(context, messenger, history)
    private val requests = CaptureRequests(context, messenger, manager).apply { addressOf = Uri::fromFile }
    private val fromPhone = CopyOnWriteArrayList<Envelope.Body>()
    private val states get() =
        fromPhone.filterIsInstance<Envelope.Body.CaptureStatus>().map {
            it.value.transfer_id to
                it.value.state
        }
    private val offers: List<TransferOffer>
        get() = fromPhone.filterIsInstance<Envelope.Body.TransferOffer>().map { it.value }

    private suspend fun connect(path: LinkPath) {
        val session =
            PcSession(path, ConnectionStatus(), { body, _ ->
                fromPhone += body
                1L
            }, {})
        val offered = listOf(Capability.CAPABILITY_FILE_TRANSFER, Capability.CAPABILITY_CAPTURE)
        session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(Hello(capabilities = offered))))
        messenger.onSession(path, session)
    }

    private fun ask(
        id: String,
        kind: CaptureKind = CaptureKind.CAPTURE_KIND_PHOTO,
    ) = messenger.deliver(
        Envelope(id = 2, body = Envelope.Body.CaptureRequest(CaptureRequest(kind = kind, transfer_id = id))),
        LinkPath.BLUETOOTH,
    )

    private fun giveUp(id: String) =
        messenger.deliver(
            Envelope(id = 3, body = Envelope.Body.CaptureCancel(CaptureCancel(transfer_id = id))),
            LinkPath.BLUETOOTH,
        )

    private fun session(
        path: LinkPath = LinkPath.BLUETOOTH,
        block: suspend () -> Unit,
    ) = runBlocking {
        val run = launch(Dispatchers.Default) { requests.run() }
        withTimeout(10.seconds) { messenger.incomingListeners.first { it == 1 } }
        connect(path)
        block()
        run.cancel()
    }

    private suspend fun until(condition: () -> Boolean) = withTimeout(10.seconds) { while (!condition()) delay(10) }

    private suspend fun waiting(id: String) = until { requests.pending.value?.id == id }

    @Test
    fun asksOnceHoweverOftenThePcRepeatsIt() =
        session {
            ask("a")
            waiting("a")
            ask("a")
            until { states.size == 2 }
            assertTrue(requests.open(PendingCapture("a", CaptureKind.CAPTURE_KIND_PHOTO)))
            ask("a")
            until { states.size == 4 }
            assertEquals(
                listOf(
                    "a" to CaptureState.CAPTURE_STATE_WAITING_FOR_TAP,
                    "a" to CaptureState.CAPTURE_STATE_WAITING_FOR_TAP,
                    "a" to CaptureState.CAPTURE_STATE_OPEN,
                    "a" to CaptureState.CAPTURE_STATE_OPEN,
                ),
                states,
            )

            requests.refuse("a")
            assertNull(requests.pending.value)
            ask("a")
            until { states.size == 6 }
            assertEquals("a" to CaptureState.CAPTURE_STATE_CANCELLED, states.last())
            assertNull(requests.pending.value, "Not asked again")
            requests.fail("a")
            assertEquals(6, states.size, "It ended once")
        }

    @Test
    fun aNewRequestTakesThePlaceOfTheOldOne() =
        session {
            ask("a")
            waiting("a")
            ask("b", CaptureKind.CAPTURE_KIND_DOCUMENT)
            waiting("b")
            assertTrue("a" to CaptureState.CAPTURE_STATE_CANCELLED in states)
            assertFalse(requests.open(PendingCapture("a", CaptureKind.CAPTURE_KIND_PHOTO)), "The old camera")
            assertEquals(CaptureKind.CAPTURE_KIND_DOCUMENT, requests.pending.value?.kind)
        }

    @Test
    fun somethingThisVersionDoesNotKnowFails() =
        session {
            ask("a", CaptureKind.CAPTURE_KIND_UNSPECIFIED)
            until { states == listOf("a" to CaptureState.CAPTURE_STATE_FAILED) }
            assertNull(requests.pending.value)
        }

    @Test
    fun thePcGivesUp() =
        session {
            ask("a")
            waiting("a")
            val file = requests.newFile("a", "1.jpg").apply { writeText("x") }
            giveUp("a")
            until { requests.pending.value == null }
            until { !file.exists() }
            assertEquals(1, states.size, "It knows already")
            requests.send("a", file)
            assertTrue(offers.isEmpty())
        }

    @Test
    fun saysAgainWhereItIsWhenThePcComesBack() =
        session {
            ask("a")
            waiting("a")
            requests.open(PendingCapture("a", CaptureKind.CAPTURE_KIND_PHOTO))
            connect(LinkPath.WIFI)
            until { states.size == 3 }
            assertEquals("a" to CaptureState.CAPTURE_STATE_OPEN, states.last())
            requests.refuse("a")
            messenger.onSession(LinkPath.WIFI, null)
            connect(LinkPath.WIFI)
            delay(300)
            assertEquals(4, states.size, "Nothing is open any more")
        }

    @Test
    fun oldPagesGoAtTheStart() {
        val old = requests.newFile("old", "1.jpg").apply { writeText("x") }
        val new = requests.newFile("new", "1.jpg").apply { writeText("x") }
        old.parentFile!!.setLastModified(System.currentTimeMillis() - 2 * 24 * 60 * 60 * 1000L)
        session {
            until { !old.exists() }
            assertTrue(new.exists())
        }
    }

    @Test
    fun aRestoredCameraGoesOn() =
        session {
            val restored = PendingCapture("a", CaptureKind.CAPTURE_KIND_PHOTO)
            assertTrue(requests.open(restored), "This process never saw the request")
            assertEquals("a", requests.pending.value?.id)
            assertEquals(listOf("a" to CaptureState.CAPTURE_STATE_OPEN), states)
        }

    @Test
    fun onlyAnUnopenedRequestRunsOut() {
        requests.openWithin = 300.milliseconds
        session {
            ask("a")
            waiting("a")
            until { requests.pending.value == null }
            assertEquals(1, states.size)

            ask("b")
            waiting("b")
            requests.open(PendingCapture("b", CaptureKind.CAPTURE_KIND_PHOTO))
            delay(600)
            assertEquals("b", requests.pending.value?.id)
        }
    }

    @Test
    fun theFileGoesUnderThePcsIdOnceWifiIsThere() =
        session {
            ask("a")
            waiting("a")
            val file = requests.newFile("a", "Foto.jpg").apply { writeBytes(ByteArray(50_000)) }
            requests.send("a", file)
            assertNull(requests.pending.value)
            delay(300)
            assertTrue(offers.isEmpty(), "Bluetooth only")
            ask("a")
            connect(LinkPath.WIFI)
            until { offers.isNotEmpty() }
            assertEquals("a", offers.single().transfer_id)
            assertEquals(listOf("Foto.jpg"), offers.single().files.map { it.name })
            // Windows deletes no file that is open.
            if (File.separatorChar == '/') until { !file.exists() }
            assertEquals(1, states.size, "Nothing more is said while the file is on its way")
        }

    @Test
    fun withoutWifiItFails() {
        requests.wifiWithin = 200.milliseconds
        session {
            ask("a")
            waiting("a")
            val file = requests.newFile("a", "Foto.jpg").apply { writeText("x") }
            requests.send("a", file)
            until { states.last() == "a" to CaptureState.CAPTURE_STATE_FAILED }
            until { !file.exists() }
        }
    }

    @Test
    fun leftoversGoAndNamesStayInTheFolder() =
        session {
            val old = requests.newFile("../../old", "1.jpg").apply { writeText("x") }
            assertTrue(old.canonicalPath.startsWith(File(context.cacheDir, "capture").canonicalPath))
            ask("b")
            waiting("b")
            assertFalse(old.exists())
            val at = LocalDateTime.of(2026, 12, 29, 14, 5, 12)
            assertEquals("Photo 2026-12-29 14.05.12.jpg", requests.nameFor(CaptureKind.CAPTURE_KIND_PHOTO, at))
            assertEquals("Document 2026-12-29 14.05.12.pdf", requests.nameFor(CaptureKind.CAPTURE_KIND_DOCUMENT, at))
        }
}
