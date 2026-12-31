package com.fenpo.android.core.connection

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.data.pc.PairedPc
import com.fenpo.android.core.transport.testing.TestTls
import com.fenpo.android.core.transport.tls.EnvelopeConnection
import com.fenpo.android.core.transport.tls.TlsConnector
import com.fenpo.android.core.transport.tls.sha256
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.DeviceState
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.RingDevice
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import org.robolectric.shadows.ShadowNetwork
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.Executors
import kotlin.test.assertEquals
import kotlin.test.assertNotSame
import kotlin.test.assertSame
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.milliseconds
import kotlin.time.Duration.Companion.seconds

/** The Wi-Fi link against an in-process TLS server that plays a PC, with networks that come and go. */
@RunWith(AndroidJUnit4::class)
class WifiLinkTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val connectivity = context.getSystemService(ConnectivityManager::class.java)
    private val messenger = PcMessenger()
    private val status = ConnectionStatus()
    private val home = ShadowNetwork.newInstance(1)
    private val other = ShadowNetwork.newInstance(2)

    /** The PC's side of the sessions, as in protocol/README. */
    private inner class Pc(
        private val goesOn: Boolean = true,
    ) {
        val connections = CopyOnWriteArrayList<EnvelopeConnection>()
        val hellos = CopyOnWriteArrayList<Hello>()
        val got = CopyOnWriteArrayList<Envelope>()

        /** Forgets every session, as after a restart. */
        fun forget() {
            known = null
        }

        @Volatile private var known: String? = null

        @Volatile private var received = 0L

        /** The connection the session goes on over; what an older one still holds comes again over this one. */
        private var current: EnvelopeConnection? = null

        suspend fun serve(connection: EnvelopeConnection) {
            val said = (connection.receive(5.seconds)?.body as? Envelope.Body.Hello)?.value ?: return
            val resumed = goesOn && said.session_id == known
            val soFar =
                synchronized(this) {
                    current = connection
                    if (!resumed) received = 0
                    received
                }
            known = said.session_id
            hellos += said
            connections.lastOrNull()?.takeIf { goesOn }?.close()
            val offers =
                listOfNotNull(
                    Capability.CAPABILITY_RING,
                    Capability.CAPABILITY_SESSION_RESUME.takeIf { goesOn },
                )
            connection.send(
                Envelope.Body.Hello(Hello(capabilities = offers, resumed = resumed, received = soFar)),
            )
            connections += connection
            while (true) {
                val envelope = connection.receive(60.seconds) ?: return
                synchronized(this) {
                    if (goesOn && current !== connection) return
                    if (envelope.body !is Envelope.Body.Hello) {
                        if (goesOn && envelope.id <= received) error("${envelope.id} came twice")
                        received = envelope.id
                    }
                    got += envelope
                }
            }
        }

        val states get() = got.mapNotNull { (it.body as? Envelope.Body.DeviceState)?.value?.battery_percent }
    }

    private fun callbacks() = shadowOf(connectivity).networkCallbacks.toList()

    private fun comes(network: Network) = callbacks().take(1).forEach { it.onAvailable(network) }

    private fun goes(network: Network) = callbacks().take(1).forEach { it.onLost(network) }

    private suspend fun until(condition: () -> Boolean) =
        withTimeout(10.seconds) {
            while (!condition()) delay(20.milliseconds)
        }

    private fun state(percent: Int) = Envelope.Body.DeviceState(DeviceState(battery_percent = percent))

    /** Runs [test] on the link's own thread, which stands for the main thread. */
    private fun linkedTo(
        pc: Pc,
        test: suspend CoroutineScope.() -> Unit,
    ) = runBlocking {
        val identity = TestTls.identity("pc")
        val main = Executors.newSingleThreadExecutor().asCoroutineDispatcher()
        TestTls.startServer(identity, parallel = true) { pc.serve(it) }.use { server ->
            val paired =
                PairedPc(
                    id = "pc",
                    name = "PC",
                    certificateSha256 = identity.certificate.sha256().hex(),
                    addresses = listOf(server.endpoint.toString()),
                    pairing = "pairing",
                )
            val link =
                WifiLink(
                    context,
                    paired,
                    TlsConnector(TestTls.identity("phone")),
                    { Hello(device_name = "Phone") },
                    status,
                    RetryPace(min = 100.milliseconds, max = 100.milliseconds),
                    FakePairedPc().apply { pairedPc.value = paired },
                    vpnAllowed = flowOf(false),
                    onMetered = messenger::setMetered,
                    onOther = messenger::deliver,
                    onHelloAgain = messenger::readCapabilities,
                ) { messenger.onSession(LinkPath.WIFI, it) }
            withContext(main) {
                val running = launch { link.run() }
                until { callbacks().isNotEmpty() }
                test()
                running.cancelAndJoin()
            }
        }
        main.close()
    }

    @Test
    fun theSessionOutlivesItsConnection() {
        val pc = Pc()
        linkedTo(pc) {
            comes(home)
            until { messenger.wifiOpen }
            val session = messenger.sessions.value[LinkPath.WIFI]
            messenger.send(state(1))
            until { pc.states == listOf(1) }

            pc.connections.last().abort()
            until { session?.waits == true }
            assertTrue(messenger.send(state(2)))
            until { pc.states == listOf(1, 2) }

            assertSame(session, messenger.sessions.value[LinkPath.WIFI])
            assertEquals(LinkState.CONNECTED, status.snapshot.value.wifi)
            assertEquals(
                1,
                pc.hellos
                    .map { it.session_id }
                    .distinct()
                    .size,
            )
            // What the PC says still arrives, once.
            val heard = CopyOnWriteArrayList<Envelope>()
            val listener = launch { messenger.incoming.collect { heard += it } }
            pc.connections.last().send(Envelope.Body.Ring(RingDevice()))
            until { heard.size == 1 }
            listener.cancel()
        }
    }

    @Test
    fun movesToANewNetworkWhileTheOldOneWorks() {
        val pc = Pc()
        linkedTo(pc) {
            comes(home)
            until { messenger.wifiOpen }
            val session = messenger.sessions.value[LinkPath.WIFI]
            val waited = CopyOnWriteArrayList<Boolean>()
            val watch = launch { messenger.wifiLine.collect { waited += it?.open != true } }
            val before = messenger.wifiLine.first()
            comes(other)
            var sent = 0
            until {
                launch { messenger.send(state(++sent)) }
                pc.connections.size == 2
            }
            // The PC has answered, but the phone moves only once it has read that. Without the old network
            // before then it would have to connect a third time.
            withTimeout(10.seconds) { messenger.wifiLine.first { it != before && it?.open == true } }
            until { sent == pc.states.size }
            goes(home)
            messenger.send(state(++sent))
            until { sent == pc.states.size }

            assertEquals((1..sent).toList(), pc.states)
            assertSame(session, messenger.sessions.value[LinkPath.WIFI])
            assertEquals(2, pc.connections.size)
            watch.cancel()
        }
    }

    @Test
    fun aLostNetworkIsReplacedByAnother() {
        val pc = Pc()
        linkedTo(pc) {
            comes(home)
            until { messenger.wifiOpen }
            val session = messenger.sessions.value[LinkPath.WIFI]
            goes(home)
            until { session?.waits == true }
            messenger.send(state(7))
            comes(other)
            until { pc.states == listOf(7) }
            assertSame(session, messenger.sessions.value[LinkPath.WIFI])
        }
    }

    @Test
    fun aPcThatStartedAnewGetsANewSession() {
        val pc = Pc()
        linkedTo(pc) {
            comes(home)
            until { messenger.wifiOpen }
            val session = messenger.sessions.value[LinkPath.WIFI]
            pc.forget()
            pc.connections.last().abort()
            until { pc.hellos.size == 2 && messenger.sessions.value[LinkPath.WIFI] !== session }
            assertNotSame(session, messenger.sessions.first()[LinkPath.WIFI])
            messenger.send(state(1))
            until { pc.states == listOf(1) }
        }
    }

    @Test
    fun withAnOlderPcEveryConnectionIsASession() {
        val pc = Pc(goesOn = false)
        linkedTo(pc) {
            comes(home)
            until { messenger.wifiOpen }
            val session = messenger.sessions.value[LinkPath.WIFI]
            pc.connections.last().close()
            until { !messenger.wifiOpen }
            until { messenger.wifiOpen }
            assertNotSame(session, messenger.sessions.value[LinkPath.WIFI])
            assertEquals(
                2,
                pc.hellos
                    .map { it.session_id }
                    .distinct()
                    .size,
            )
            // A new network does not take over from a connection that works.
            comes(other)
            delay(500.milliseconds)
            assertEquals(2, pc.connections.size)
        }
    }
}
