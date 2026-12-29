package com.fenpo.android.core.connection

import android.Manifest
import android.app.Application
import android.app.NotificationManager
import android.content.Intent
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.remote.DialRequests
import com.fenpo.android.core.connection.remote.DialableNumber
import com.fenpo.protocol.v1.DialNumber
import com.fenpo.protocol.v1.Envelope
import kotlinx.coroutines.launch
import kotlinx.coroutines.test.runCurrent
import kotlinx.coroutines.test.runTest
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import kotlin.test.assertEquals
import kotlin.test.assertNull
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class DialRequestsTest {
    private val context = ApplicationProvider.getApplicationContext<Application>()
    private val messenger = PcMessenger()
    private val manager = shadowOf(context.getSystemService(NotificationManager::class.java))

    @Test
    fun acceptsOnlyWhatADialerTakes() {
        assertEquals("+905321234567", DialableNumber.of("+90 (532) 123-45\u00a067"))
        assertEquals("*123#", DialableNumber.of(" *123# "))
        assertEquals("1".repeat(32), DialableNumber.of("1".repeat(32)))
        for (bad in listOf("", "  ", "+", "1".repeat(33), "0532,1", "0532;1", "tel:112", "112\u0661", "call me")) {
            assertNull(DialableNumber.of(bad), bad)
        }
        assertEquals("tel:*123%23", DialableNumber.uri("*123#").toString())
    }

    @Test
    fun asksWithOneNotificationThatOpensTheDialer() =
        runTest {
            shadowOf(context).grantPermissions(Manifest.permission.POST_NOTIFICATIONS)
            val job = launch { DialRequests(context, messenger).run() }
            runCurrent()

            fun dial(
                number: String,
                name: String = "",
            ) {
                val body = Envelope.Body.DialNumber(DialNumber(number = number, name = name))
                messenger.deliver(Envelope(id = 5, body = body), LinkPath.WIFI)
                runCurrent()
            }
            dial("javascript:1")
            assertEquals(0, manager.size())

            dial("0532 123 45 67", "Mert")
            dial("*100#")
            assertEquals(1, manager.size(), "The newer one takes its place")
            val notification = manager.getNotification(DialRequests.NOTIFICATION_ID)
            assertTrue("*100#" in shadowOf(notification).contentTitle.toString())
            val intent = shadowOf(notification.contentIntent).savedIntent
            assertEquals(Intent.ACTION_DIAL, intent.action)
            assertEquals("tel:*100%23", intent.dataString)
            job.cancel()
        }
}
