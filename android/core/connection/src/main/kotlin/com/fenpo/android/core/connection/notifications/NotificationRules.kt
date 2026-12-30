package com.fenpo.android.core.connection.notifications

import com.fenpo.android.core.data.notifications.NotificationAppSettings
import com.fenpo.protocol.v1.PhoneNotification
import okio.ByteString
import java.time.LocalTime

/** What the user's rules make of a notification before it goes to the PC. */
internal object NotificationRules {
    /**
     * @param newText What the PC shows instead of a hidden text. Not `content_hidden`: the PC then
     *   says that unlocking the phone helps.
     */
    fun apply(
        notification: PhoneNotification,
        settings: NotificationAppSettings,
        time: LocalTime,
        newText: String,
    ): PhoneNotification {
        var result = notification
        if (settings.hidesText(notification.app_id)) {
            // Buttons can say it too ("Copy 123456").
            result =
                result.copy(
                    title = notification.app_name,
                    text = newText,
                    conversation_title = "",
                    messages = emptyList(),
                    actions = emptyList(),
                    large_icon_png = ByteString.EMPTY,
                    picture_jpeg = ByteString.EMPTY,
                )
        }
        if (settings.isQuiet(notification.app_id, time)) {
            // PCs before the end of 2026 look only at pre_existing.
            result = result.copy(silent = true, pre_existing = true)
        }
        return result
    }
}
