package com.fenpo.android.core.connection

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import androidx.datastore.preferences.core.PreferenceDataStoreFactory
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.ble.TooLargeForBleException
import com.fenpo.android.core.connection.clipboard.ClipboardSendResult
import com.fenpo.android.core.connection.clipboard.ClipboardSync
import com.fenpo.android.core.connection.remote.WebLink
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.ClipboardItem
import com.fenpo.protocol.v1.ClipboardRequest
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.ErrorCode
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.LockPc
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.shadows.ShadowSystemClock
import java.io.File
import java.time.Duration
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertIs
import kotlin.test.assertNull
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class FeatureMessagesTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val clipboard = context.getSystemService(ClipboardManager::class.java)
    private val messenger = PcMessenger()
    private val sent = mutableListOf<Pair<Envelope.Body, Long>>()
    private val settings = FakeSettings()

    @get:Rule val folder = TemporaryFolder()
    private val dataStore by lazy {
        PreferenceDataStoreFactory.create(produceFile = { File(folder.root, "test.preferences_pb") })
    }

    private val pcs = FakePairedPc()

    /** A Wi-Fi session whose PC offered [capabilities] in its Hello. */
    private suspend fun connect(vararg capabilities: Capability) {
        val session =
            PcSession(LinkPath.WIFI, ConnectionStatus(), { body, replyTo ->
                sent += body to replyTo
                sent.size.toLong()
            }, {})
        session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(Hello(capabilities = capabilities.toList()))))
        messenger.onSession(LinkPath.WIFI, session)
    }

    @Test
    fun sendsOnlyWhatThePcOffers() =
        runTest {
            assertFalse(messenger.send(Envelope.Body.LockPc(LockPc()), Capability.CAPABILITY_LOCK_PC))

            connect(Capability.CAPABILITY_DEVICE_STATE)
            assertFalse(messenger.send(Envelope.Body.LockPc(LockPc()), Capability.CAPABILITY_LOCK_PC))

            connect(Capability.CAPABILITY_LOCK_PC)
            assertTrue(messenger.send(Envelope.Body.LockPc(LockPc()), Capability.CAPABILITY_LOCK_PC))
            assertEquals(listOf<Pair<Envelope.Body, Long>>(Envelope.Body.LockPc(LockPc()) to 0L), sent)
        }

    @Test
    fun textFromThePcGoesToTheClipboard() =
        runTest {
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            val job = launch { sync.run() }
            runCurrent()
            val item = ClipboardItem(item_id = "a", content = ClipboardItem.Content.Text("docker compose up -d"))

            messenger.deliver(Envelope(id = 5, body = Envelope.Body.Clipboard(item)), LinkPath.WIFI)
            runCurrent()

            assertEquals(
                "docker compose up -d",
                clipboard.primaryClip
                    ?.getItemAt(0)
                    ?.text
                    .toString(),
            )
            assertEquals("docker compose up -d", sync.fromPc.value)
            job.cancel()
        }

    @Test
    fun clipboardRequestIsDeclinedBecauseAndroidForbidsBackgroundReads() =
        runTest {
            connect(Capability.CAPABILITY_CLIPBOARD)
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            val job = launch { sync.run() }
            runCurrent()

            messenger.deliver(
                Envelope(id = 9, body = Envelope.Body.ClipboardRequest(ClipboardRequest())),
                LinkPath.WIFI,
            )
            runCurrent()

            val (body, replyTo) = sent.single()
            assertEquals(ErrorCode.ERROR_CODE_UNSUPPORTED, assertIs<Envelope.Body.Error>(body).value.code)
            assertEquals(9L, replyTo)
            job.cancel()
        }

    @Test
    fun sendsTextAndLinksWithTheirKind() =
        runTest {
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            assertEquals(ClipboardSendResult.NOT_CONNECTED, sync.sendCurrent())

            connect(Capability.CAPABILITY_CLIPBOARD)
            clipboard.setPrimaryClip(ClipData.newPlainText("t", ""))
            assertEquals(ClipboardSendResult.EMPTY, sync.sendCurrent())

            clipboard.setPrimaryClip(ClipData.newPlainText("t", "hello"))
            assertEquals(ClipboardSendResult.SENT, sync.sendCurrent())
            clipboard.setPrimaryClip(ClipData.newPlainText("t", "https://fenpo.app/docs"))
            assertEquals(ClipboardSendResult.SENT, sync.sendCurrent())

            val contents = sent.map { (assertIs<Envelope.Body.Clipboard>(it.first)).value.content }
            assertEquals(
                listOf(ClipboardItem.Content.Text("hello"), ClipboardItem.Content.Url("https://fenpo.app/docs")),
                contents,
            )
            assertEquals("https://fenpo.app/docs", sync.toPc.value)
        }

    @Test
    fun whatIsCopiedWhileThePcIsAwayGoesWhenItIsBack() =
        runTest {
            pcs.pairedPc.value = PairedPc(id = "pc", name = "BUGRA-PC")
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            val job = launch { sync.run() }
            runCurrent()
            for (text in listOf("older", "newer")) {
                clipboard.setPrimaryClip(ClipData.newPlainText("t", text))
                assertEquals(ClipboardSendResult.HELD, sync.sendCurrent())
            }
            assertNull(sync.toPc.value)

            connect(Capability.CAPABILITY_CLIPBOARD)
            sync.toPc.first { it == "newer" }
            assertEquals(
                ClipboardItem.Content.Text("newer"),
                assertIs<Envelope.Body.Clipboard>(sent.single().first).value.content,
            )
            job.cancel()
        }

    @Test
    fun whatIsTooLargeForBluetoothWaitsForWifi() =
        runTest {
            pcs.pairedPc.value = PairedPc(id = "pc", name = "BUGRA-PC")
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            val job = launch { sync.run() }
            runCurrent()
            clipboard.setPrimaryClip(ClipData.newPlainText("t", "a long text"))
            assertEquals(ClipboardSendResult.HELD, sync.sendCurrent())

            val tried = CompletableDeferred<Unit>()
            val bluetooth =
                PcSession(LinkPath.BLUETOOTH, ConnectionStatus(), { _, _ ->
                    tried.complete(Unit)
                    throw TooLargeForBleException(9000)
                }, {})
            val hello = Hello(capabilities = listOf(Capability.CAPABILITY_CLIPBOARD))
            bluetooth.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(hello)))
            messenger.onSession(LinkPath.BLUETOOTH, bluetooth)
            tried.await()

            connect(Capability.CAPABILITY_CLIPBOARD)
            sync.toPc.first { it == "a long text" }
            runCurrent()
            assertEquals(1, sent.size)
            job.cancel()
        }

    @Test
    fun aHeldCopyGoesOldAfterFiveMinutes() =
        runTest {
            pcs.pairedPc.value = PairedPc(id = "pc", name = "BUGRA-PC")
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            clipboard.setPrimaryClip(ClipData.newPlainText("t", "late"))
            assertEquals(ClipboardSendResult.HELD, sync.sendCurrent())
            ShadowSystemClock.advanceBy(Duration.ofMinutes(6))

            val job = launch { sync.run() }
            connect(Capability.CAPABILITY_CLIPBOARD)
            runCurrent()
            assertTrue(sent.isEmpty())
            job.cancel()
        }

    @Test
    fun aHeldCopyIsNotForAnotherPc() =
        runTest {
            pcs.pairedPc.value = PairedPc(id = "pc", name = "BUGRA-PC")
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            val job = launch { sync.run() }
            runCurrent()
            clipboard.setPrimaryClip(ClipData.newPlainText("t", "for this one"))
            assertEquals(ClipboardSendResult.HELD, sync.sendCurrent())

            sync.leavePc()
            messenger.clear()
            connect(Capability.CAPABILITY_CLIPBOARD)
            runCurrent()
            assertTrue(sent.isEmpty())
            job.cancel()
        }

    @Test
    fun aPasswordDoesNotWaitForThePc() =
        runTest {
            pcs.pairedPc.value = PairedPc(id = "pc", name = "BUGRA-PC")
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            val copied = ClipData.newPlainText("t", "hunter2")
            copied.description.extras =
                android.os.PersistableBundle().apply { putBoolean("android.content.extra.IS_SENSITIVE", true) }
            clipboard.setPrimaryClip(copied)
            assertEquals(ClipboardSendResult.NOT_CONNECTED, sync.sendCurrent())
        }

    @Test
    fun ignoresItsOwnItemComingBack() =
        runTest {
            connect(Capability.CAPABILITY_CLIPBOARD)
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            clipboard.setPrimaryClip(ClipData.newPlainText("t", "mine"))
            sync.sendCurrent()
            val echoed = assertIs<Envelope.Body.Clipboard>(sent.single().first)
            val job = launch { sync.run() }
            runCurrent()

            messenger.deliver(Envelope(id = 3, body = echoed), LinkPath.WIFI)
            runCurrent()

            assertNull(sync.fromPc.value)
            job.cancel()
        }

    @Test
    fun clipboardSharingOffStopsBothDirections() =
        runTest {
            connect(Capability.CAPABILITY_CLIPBOARD)
            settings.update { it.copy(features = it.features.copy(clipboardSharing = false)) }
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            clipboard.setPrimaryClip(ClipData.newPlainText("t", "before"))
            val job = launch { sync.run() }
            runCurrent()

            assertEquals(ClipboardSendResult.TURNED_OFF, sync.sendCurrent())
            messenger.deliver(
                Envelope(
                    id = 4,
                    body =
                        Envelope.Body.Clipboard(
                            ClipboardItem(item_id = "x", content = ClipboardItem.Content.Text("from pc")),
                        ),
                ),
                LinkPath.WIFI,
            )
            runCurrent()

            assertEquals(
                "before",
                clipboard.primaryClip
                    ?.getItemAt(0)
                    ?.text
                    .toString(),
            )
            job.cancel()
        }

    @Test
    fun sensitiveItemsAreMarkedAndNotPreviewed() =
        runTest {
            connect(Capability.CAPABILITY_CLIPBOARD)
            val sync = ClipboardSync(context, messenger, settings, dataStore, pcs)
            val copied = ClipData.newPlainText("t", "hunter2")
            copied.description.extras =
                android.os.PersistableBundle().apply { putBoolean("android.content.extra.IS_SENSITIVE", true) }
            clipboard.setPrimaryClip(copied)

            assertEquals(ClipboardSendResult.SENT, sync.sendCurrent())
            assertTrue(assertIs<Envelope.Body.Clipboard>(sent.single().first).value.sensitive)
            assertEquals(context.getString(R.string.clipboard_sensitive), sync.toPc.value)

            val job = launch { sync.run() }
            runCurrent()
            val fromPc = ClipboardItem(item_id = "p", sensitive = true, content = ClipboardItem.Content.Text("s3cret"))
            messenger.deliver(Envelope(id = 6, body = Envelope.Body.Clipboard(fromPc)), LinkPath.WIFI)
            runCurrent()

            assertEquals(
                "s3cret",
                clipboard.primaryClip
                    ?.getItemAt(0)
                    ?.text
                    .toString(),
            )
            assertEquals(context.getString(R.string.clipboard_sensitive), sync.fromPc.value)
            job.cancel()
        }

    @Test
    fun rssiIsReportedOnChangeOrEveryHalfMinute() {
        val gate = RssiGate()
        assertTrue(gate.accept(-50, 0))
        assertFalse(gate.accept(-52, 5_000))
        assertTrue(gate.accept(-55, 10_000))
        assertFalse(gate.accept(-55, 35_000))
        assertTrue(gate.accept(-55, 40_000))
    }

    @Test
    fun mediaStatesDifferOnlyOnRealChanges() {
        val t0 = java.time.Instant.parse("2026-10-16T17:00:00Z")
        val playing =
            com.fenpo.protocol.v1.MediaState(
                active = true,
                title = "Song",
                playing = true,
                position_ms = 10_000,
                position_at = t0,
            )
        val later = playing.copy(position_ms = 15_000, position_at = t0.plusSeconds(5))

        assertTrue(
            com.fenpo.android.core.connection.media
                .sameState(playing, later),
        )
        assertFalse(
            com.fenpo.android.core.connection.media
                .sameState(playing, later.copy(position_ms = 60_000)),
        )
        assertFalse(
            com.fenpo.android.core.connection.media
                .sameState(playing, later.copy(playing = false)),
        )
        assertFalse(
            com.fenpo.android.core.connection.media
                .sameState(playing, later.copy(title = "Next")),
        )
    }

    @Test
    fun findsWebLinksOnly() {
        assertEquals("https://fenpo.app/a?b=1", WebLink.firstIn("Fenpo docs https://fenpo.app/a?b=1."))
        assertEquals("http://192.168.1.14:8080/x", WebLink.firstIn("http://192.168.1.14:8080/x"))
        assertNull(WebLink.firstIn("no link here"))
        assertFalse(WebLink.isWebLink("intent://scan/#Intent;scheme=zxing;end"))
        assertFalse(WebLink.isWebLink("file:///sdcard/secret.txt"))
        assertFalse(WebLink.isWebLink("https://"))
    }
}
