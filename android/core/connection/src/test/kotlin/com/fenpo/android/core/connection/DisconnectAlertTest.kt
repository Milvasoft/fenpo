package com.fenpo.android.core.connection

import android.app.AlarmManager
import android.app.NotificationManager
import android.content.Context
import android.os.Looper
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.data.pc.PairedPc
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.TestScope
import kotlinx.coroutines.test.UnconfinedTestDispatcher
import kotlinx.coroutines.test.advanceTimeBy
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import kotlin.test.assertEquals
import kotlin.test.assertTrue
import kotlin.time.Duration.Companion.minutes

@RunWith(AndroidJUnit4::class)
class DisconnectAlertTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val manager = shadowOf(context.getSystemService(NotificationManager::class.java))
    private val status = ConnectionStatus()
    private val settings = FakeSettings()

    private fun TestScope.start(minutes: Int) {
        val pcs = FakePairedPc().apply { pairedPc.value = PairedPc(id = "pc", name = "BUGRA-PC") }
        settings.update { it.copy(disconnectAlertMinutes = minutes) }
        val alert = DisconnectAlert(context, status, settings, pcs).apply { wait = { delay(it.minutes) } }
        backgroundScope.launch { alert.run() }
        runCurrent()
    }

    private fun TestScope.wifi(state: LinkState) {
        status.update { it.copy(wifi = state) }
        runCurrent()
    }

    private fun TestScope.shownAfter(minutes: Int): Int {
        advanceTimeBy(minutes.minutes)
        runCurrent()
        return manager.size()
    }

    @Test
    fun tellsOnceAfterTheDelayAndGoesWhenThePcIsBack() =
        runTest {
            start(5)
            // Not there since the start: nothing was lost.
            assertEquals(0, shownAfter(10))
            wifi(LinkState.CONNECTED)
            wifi(LinkState.OFF)
            assertEquals(0, shownAfter(4))
            assertEquals(1, shownAfter(2))
            wifi(LinkState.CONNECTING)
            wifi(LinkState.CONNECTED)
            assertEquals(0, manager.size())
        }

    @Test
    fun theAlarmRingsAlsoWhileThePhoneLiesStill() =
        runTest(UnconfinedTestDispatcher()) {
            val pcs = FakePairedPc().apply { pairedPc.value = PairedPc(id = "pc", name = "BUGRA-PC") }
            settings.update { it.copy(disconnectAlertMinutes = 5) }
            backgroundScope.launch { DisconnectAlert(context, status, settings, pcs).run() }
            wifi(LinkState.CONNECTED)
            wifi(LinkState.OFF)
            val alarms = shadowOf(context.getSystemService(AlarmManager::class.java))
            val alarm = alarms.scheduledAlarms.single()
            assertTrue(alarm.isAllowWhileIdle)

            // Back before it rings.
            wifi(LinkState.CONNECTED)
            assertEquals(0, alarms.scheduledAlarms.size)

            wifi(LinkState.OFF)
            alarms.scheduledAlarms
                .single()
                .operation!!
                .send()
            shadowOf(Looper.getMainLooper()).idle()
            runCurrent()
            assertEquals(1, manager.size())
        }

    @Test
    fun aShortLossOrTheSettingOffSaysNothing() =
        runTest {
            start(5)
            wifi(LinkState.CONNECTED)
            wifi(LinkState.OFF)
            assertEquals(0, shownAfter(3))
            wifi(LinkState.CONNECTED)
            assertEquals(0, shownAfter(10))
            settings.update { it.copy(disconnectAlertMinutes = 0) }
            wifi(LinkState.OFF)
            assertEquals(0, shownAfter(60))
        }
}
