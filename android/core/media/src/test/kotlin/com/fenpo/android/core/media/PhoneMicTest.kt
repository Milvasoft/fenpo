package com.fenpo.android.core.media

import android.Manifest
import android.app.Application
import android.app.NotificationManager
import android.content.pm.PackageManager
import android.media.AudioManager
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PhoneMicPlace
import com.fenpo.protocol.v1.PhoneMicRequest
import kotlinx.coroutines.test.runTest
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class PhoneMicTest {
    private val context = ApplicationProvider.getApplicationContext<Application>()
    private val mic = PhoneMic(context, PcMessenger())
    private val notifications = shadowOf(context.getSystemService(NotificationManager::class.java))
    private var shown = 0
    private var listens = 0
    private var stops = 0

    private val service =
        object : PhoneMic.Running {
            override val streamId = "stream"

            override fun mute(muted: Boolean) = Unit

            override fun stop() {
                stops++
            }
        }

    @Before
    fun setUp() {
        shadowOf(context.packageManager).setSystemFeature(PackageManager.FEATURE_MICROPHONE, true)
        mic.show = { shown++ }
        mic.listen = { listens++ }
        mic.inFront = { true }
    }

    private fun allow() = shadowOf(context).grantPermissions(Manifest.permission.RECORD_AUDIO)

    private suspend fun asks(on: Boolean = true) =
        mic.onMessage(Envelope.Body.PhoneMicRequest(PhoneMicRequest(on = on)))

    private val phase get() = mic.state.value.phase

    @Test
    fun withFenpoInFrontThePcStartsItAfterThePermission() =
        runTest {
            asks()
            assertEquals(1, shown, "The question first")
            assertEquals(0, listens)
            assertEquals(PhoneMicPhase.STARTING, phase)

            allow()
            mic.start()
            assertEquals(1, listens)
        }

    @Test
    fun fromTheBackgroundItIsATapAway() =
        runTest {
            allow()
            mic.inFront = { false }
            asks()
            assertEquals(1, notifications.size())
            assertEquals(0, listens)
            assertEquals(0, shown)

            asks(on = false)
            assertEquals(0, notifications.size())
            assertEquals(PhoneMicPhase.OFF, phase)
        }

    @Test
    fun aQuestionNobodySeesIsNotWaitedFor() =
        runTest {
            mic.inFront = { false }
            notifications.setNotificationsEnabled(false)
            asks()
            assertEquals(PhoneMicPhase.OFF, phase)
        }

    @Test
    fun withoutAMicrophoneThereIsNothingToStart() =
        runTest {
            shadowOf(context.packageManager).setSystemFeature(PackageManager.FEATURE_MICROPHONE, false)
            asks()
            assertEquals(PhoneMicPhase.OFF, phase)
            assertEquals(0, shown + listens)
        }

    @Test
    fun aRunningOneIsStoppedNotStartedAgain() =
        runTest {
            allow()
            mic.attach(service)
            mic.listens()
            asks()
            mic.start()
            assertEquals(0, listens)
            assertEquals(PhoneMicPhase.ON, phase)
            asks(on = false)
            assertEquals(1, stops)
            mic.detach(service, failed = false)
            assertEquals(PhoneMicPhase.OFF, phase)
        }

    @Test
    fun muteCallAndPlaceBelongToOneTimeOfListening() =
        runTest {
            val place = Envelope.Body.PhoneMicPlace(PhoneMicPlace(as_microphone = true, name = "CABLE Output"))
            mic.onMessage(place)
            assertNull(mic.state.value.place, "Nothing runs")
            mic.attach(service)
            mic.listens()
            mic.onMessage(place)
            mic.quiet(muted = true, inCall = true)
            assertEquals(
                PhoneMicState(PhoneMicPhase.ON, muted = true, inCall = true, place = MicPlace("CABLE Output")),
                mic.state.value,
            )
            mic.heard(0.7f)
            mic.detach(service, failed = true)
            assertEquals(PhoneMicState(PhoneMicPhase.FAILED), mic.state.value)
            assertEquals(0f, mic.level.value)
        }

    @Test
    fun aNoIsKeptApartFromAFailure() {
        mic.refused(PhoneMicPhase.NOT_ALLOWED)
        assertEquals(PhoneMicPhase.NOT_ALLOWED, phase)
        mic.attach(service)
        mic.refused(PhoneMicPhase.OFF)
        assertEquals(PhoneMicPhase.STARTING, phase, "Too late for a no")
    }

    @Test
    fun theNameFromThePcIsLimited() {
        assertNull(PhoneMic.placeOf(PhoneMicPlace(as_microphone = false, name = "x")).microphone)
        val name = PhoneMic.placeOf(PhoneMicPlace(as_microphone = true, name = "\n A\u0000B " + "c".repeat(500)))
        assertEquals("AB " + "c".repeat(57), name.microphone)
    }

    @Test
    fun onlyTalkingIsACall() {
        assertTrue(PhoneMic.isCall(AudioManager.MODE_IN_CALL))
        assertTrue(PhoneMic.isCall(AudioManager.MODE_IN_COMMUNICATION))
        assertTrue(PhoneMic.isCall(AudioManager.MODE_CALL_REDIRECT))
        assertFalse(PhoneMic.isCall(AudioManager.MODE_NORMAL))
        assertFalse(PhoneMic.isCall(AudioManager.MODE_RINGTONE))
        assertFalse(PhoneMic.isCall(AudioManager.MODE_CALL_SCREENING))
    }
}
