package com.fenpo.android.core.connection

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.DevicePlatform
import com.fenpo.protocol.v1.DeviceState
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Hello
import com.fenpo.protocol.v1.PcStatus
import com.fenpo.protocol.v1.Ping
import com.fenpo.protocol.v1.Pong
import com.fenpo.protocol.v1.WifiWanted
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertEquals

@RunWith(AndroidJUnit4::class)
class PcSessionTest {
    private val status = ConnectionStatus()
    private val sent = mutableListOf<Pair<Envelope.Body, Long>>()
    private val addresses = mutableListOf<List<String>>()
    private val session =
        PcSession(
            LinkPath.WIFI,
            status,
            transport = { body, replyTo ->
                sent += body to replyTo
                sent.size.toLong()
            },
            onAddresses = { addresses += it },
        )

    @Test
    fun helloFromThePcOpensTheSession() =
        runTest {
            val hello =
                Hello(
                    device_id = "pc",
                    platform = DevicePlatform.DEVICE_PLATFORM_WINDOWS,
                    capabilities = listOf(Capability.CAPABILITY_DEVICE_STATE),
                )

            session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(hello)))

            assertEquals(hello, session.awaitHello())
            assertEquals(hello, status.snapshot.value.remote)
        }

    @Test
    fun anotherHelloReplacesWhatThePcOffers() =
        runTest {
            var again = 0
            val session =
                PcSession(LinkPath.WIFI, status, { _, _ -> 1L }, onAddresses = {}, onHelloAgain = { again++ })
            session.onEnvelope(Envelope(id = 1, body = Envelope.Body.Hello(Hello(device_name = "Old"))))
            assertEquals(false, session.takesHelloAgain)
            assertEquals(0, again)

            val now = Hello(device_name = "New", capabilities = listOf(Capability.CAPABILITY_TRANSFER_PAUSE))
            session.onEnvelope(Envelope(id = 2, body = Envelope.Body.Hello(now)))

            assertEquals(1, again)
            assertEquals(now, session.awaitHello())
            assertEquals(
                "New",
                status.snapshot.value.remote
                    ?.device_name,
            )
            assertEquals(true, session.takesHelloAgain)
        }

    @Test
    fun saysHelloAgainOnlyWhenItChanged() =
        runTest {
            val hello = Hello(device_name = "Phone")
            session.sayHello(hello)
            session.sayHello(hello)
            session.sayHello(hello.copy(capabilities = listOf(Capability.CAPABILITY_PHONE_INPUT)))
            assertEquals(2, sent.size)
        }

    @Test
    fun answersPingWithTheSameNonce() =
        runTest {
            session.onEnvelope(Envelope(id = 7, body = Envelope.Body.Ping(Ping(nonce = 42))))

            assertEquals(listOf<Pair<Envelope.Body, Long>>(Envelope.Body.Pong(Pong(nonce = 42)) to 7L), sent)
        }

    @Test
    fun keepsPcStatusAndAddresses() =
        runTest {
            val pcStatus = PcStatus(notifications_subscribed = true)
            session.onEnvelope(Envelope(id = 2, body = Envelope.Body.PcStatus(pcStatus)))
            session.onEnvelope(
                Envelope(id = 3, body = Envelope.Body.DeviceState(DeviceState(addresses = listOf("10.0.0.5:52817")))),
            )
            session.onEnvelope(Envelope(id = 4, body = Envelope.Body.DeviceState(DeviceState(battery_percent = 80))))

            assertEquals(pcStatus, status.snapshot.value.pcStatus)
            assertEquals(listOf(listOf("10.0.0.5:52817")), addresses)
        }

    @Test
    fun wifiWantedAsksForTheWifiChannelWithoutAnAnswer() =
        runTest {
            val reasons = mutableListOf<String>()
            val ble =
                PcSession(LinkPath.BLUETOOTH, status, { _, _ -> 1L }, {}, onWifiWanted = { reasons += it })

            ble.onEnvelope(Envelope(id = 3, body = Envelope.Body.WifiWanted(WifiWanted(reason = "file"))))

            assertEquals(listOf("file"), reasons)
            assertEquals(emptyList(), sent)
        }
}
