package com.fenpo.android.core.connection

import android.app.NotificationManager
import android.content.ClipboardManager
import android.content.Context
import androidx.test.core.app.ApplicationProvider
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.connection.notifications.NotificationRules
import com.fenpo.android.core.connection.notifications.UnsentReply
import com.fenpo.android.core.data.notifications.NotificationAppSettings
import com.fenpo.android.core.data.notifications.QuietHours
import com.fenpo.protocol.v1.NotificationAction
import com.fenpo.protocol.v1.NotificationMessage
import com.fenpo.protocol.v1.PhoneNotification
import okio.ByteString.Companion.encodeUtf8
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Shadows.shadowOf
import java.time.LocalTime
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
class NotificationRulesTest {
    private val context = ApplicationProvider.getApplicationContext<Context>()
    private val night = LocalTime.of(23, 30)
    private val noon = LocalTime.NOON
    private val message =
        PhoneNotification(
            key = "0|bank|1|null|10",
            app_id = "bank",
            app_name = "Bank",
            title = "Code 482913",
            text = "Your code is 482913",
            conversation_title = "482913",
            messages = listOf(NotificationMessage(text = "482913")),
            actions = listOf(NotificationAction(title = "Copy 482913")),
            large_icon_png = "482913".encodeUtf8(),
            dismissible = true,
        )

    private fun rules(
        settings: NotificationAppSettings,
        time: LocalTime = noon,
    ) = NotificationRules.apply(message, settings, time, "New notification")

    @Test
    fun aHiddenTextIsNowhereInWhatThePcGets() {
        val sent = rules(NotificationAppSettings(hidden = setOf("bank")))
        assertFalse("482913" in sent.toString())
        assertFalse("482913" in PhoneNotification.ADAPTER.encode(sent).decodeToString())
        assertEquals("Bank", sent.title)
        assertEquals("New notification", sent.text)
        assertTrue(sent.dismissible)
    }

    @Test
    fun quietHoursTakeOnlyThePopup() {
        val settings = NotificationAppSettings(quietHours = QuietHours(enabled = true))
        assertEquals(message, rules(settings))
        assertEquals(message.copy(silent = true, pre_existing = true), rules(settings, night))
        assertEquals(message, rules(settings.copy(loud = setOf("bank")), night))
        assertEquals(message, rules(NotificationAppSettings(), night))
    }

    @Test
    fun quietHoursGoOverMidnight() {
        val over = QuietHours(enabled = true, from = 23 * 60, to = 7 * 60)
        assertTrue(over.contains(LocalTime.of(23, 0)) && over.contains(LocalTime.of(6, 59)))
        assertFalse(over.contains(LocalTime.of(7, 0)) || over.contains(LocalTime.of(22, 59)))
        val day = QuietHours(enabled = true, from = 9 * 60, to = 12 * 60)
        assertTrue(day.contains(LocalTime.of(9, 0)))
        assertFalse(day.contains(LocalTime.NOON) || day.contains(night))
    }

    @Test
    fun anUnsentReplyWaitsInANotificationWithCopy() {
        val manager = context.getSystemService(NotificationManager::class.java)
        UnsentReply.show(context, message.key, "On my way")
        val shown = shadowOf(manager).allNotifications.single()
        assertEquals("On my way", shown.extras.getCharSequence("android.text").toString())

        val receiver =
            com.fenpo.android.core.connection.notifications
                .CopyReplyReceiver()
        receiver.onReceive(context, shadowOf(shown.actions.single().actionIntent).savedIntent)
        val clip = context.getSystemService(ClipboardManager::class.java).primaryClip
        assertEquals("On my way", clip?.getItemAt(0)?.text.toString())
        assertTrue(shadowOf(manager).allNotifications.isEmpty())
        assertEquals("bank", UnsentReply.appOf(message.key))
        assertNull(UnsentReply.appOf("odd"))
    }
}
