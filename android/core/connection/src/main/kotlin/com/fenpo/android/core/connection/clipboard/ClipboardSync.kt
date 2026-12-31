package com.fenpo.android.core.connection.clipboard

import android.Manifest
import android.app.NotificationChannel
import android.app.NotificationManager
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.pm.PackageManager
import android.net.Uri
import android.os.PersistableBundle
import android.os.SystemClock
import android.util.Log
import android.util.Patterns
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import androidx.core.content.FileProvider
import androidx.datastore.core.DataStore
import androidx.datastore.preferences.core.Preferences
import androidx.datastore.preferences.core.edit
import androidx.datastore.preferences.core.longPreferencesKey
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.R
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.ClipboardImage
import com.fenpo.protocol.v1.ClipboardItem
import com.fenpo.protocol.v1.ClipboardRequest
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Error
import com.fenpo.protocol.v1.ErrorCode
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import okio.ByteString.Companion.toByteString
import java.io.ByteArrayOutputStream
import java.io.File
import java.time.Instant
import java.util.UUID
import javax.inject.Inject
import javax.inject.Singleton
import com.fenpo.android.core.designsystem.R as DesignR

/** What happened to "Send clipboard". */
enum class ClipboardSendResult {
    SENT,

    /** The PC is away; it goes when the PC is back within a few minutes. */
    HELD,
    EMPTY,
    TOO_LARGE,
    NOT_CONNECTED,
    UNSUPPORTED,
    TURNED_OFF,
}

/**
 * Clipboard between the phone and the PC (docs/ANDROID.md §8). PC → phone is automatic: an item
 * from the PC goes straight to the phone's clipboard, which Android allows from the background.
 * Phone → PC needs a focused activity, because Android only lets the app in focus read the
 * clipboard; [ClipboardSendActivity] calls [sendCurrent].
 *
 * What is sent while the PC is away waits in memory for five minutes; the newest copy counts, and
 * passwords do not wait.
 */
@Singleton
class ClipboardSync
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val settingsRepository: SettingsRepository,
        private val dataStore: DataStore<Preferences>,
        private val pairedPcRepository: PairedPcRepository,
    ) {
        /** @property heldAt [SystemClock.elapsedRealtime]. */
        private class Held(
            val item: ClipboardItem,
            val copiedAt: Long,
            val heldAt: Long,
        )

        @Volatile private var held: Held? = null

        /** Both paths can open at once, and it goes only on one of them. */
        private val sendingHeld = Mutex()

        private fun fresh(): Held? =
            held?.takeIf { SystemClock.elapsedRealtime() - it.heldAt < HOLD_MS }.also { if (it == null) held = null }

        private val clipboard = context.getSystemService(ClipboardManager::class.java)
        private val sentIds = ArrayDeque<String>()
        private val _fromPc = MutableStateFlow<String?>(null)

        /** Start of the last text that came from the PC, for the home screen. */
        val fromPc: StateFlow<String?> = _fromPc.asStateFlow()

        private val _toPc = MutableStateFlow<String?>(null)

        /** Start of the last text the phone sent. */
        val toPc: StateFlow<String?> = _toPc.asStateFlow()

        /** Handles the PC's clipboard messages until cancelled; started by the connection service. */
        suspend fun run(): Unit =
            coroutineScope {
                launch {
                    // Also when a second path opens: what is too large for Bluetooth waits for Wi-Fi.
                    combine(messenger.capabilities, messenger.sessions) { offers, _ -> offers }.collect {
                        if (Capability.CAPABILITY_CLIPBOARD in it) sendHeld()
                    }
                }
                receiveAll()
            }

        /** Name of the other side when it is a phone (DECISIONS #100). */
        @Volatile internal var phone: String? = null

        /** What waits is for the PC the user had in mind, and the previews are about that one. */
        internal suspend fun leavePc() =
            sendingHeld.withLock {
                held = null
                _fromPc.value = null
                _toPc.value = null
            }

        private suspend fun sendHeld() =
            sendingHeld.withLock {
                val waiting = fresh() ?: return
                if (!sharingOn()) {
                    held = null
                    return
                }
                if (!messenger.send(Envelope.Body.Clipboard(waiting.item), Capability.CAPABILITY_CLIPBOARD)) return
                // Something newer may wait by now.
                if (held === waiting) held = null
                Log.i(TAG, "Sent what was copied while the PC was away")
                sent(waiting.item, waiting.copiedAt)
            }

        private suspend fun receiveAll() {
            messenger.incoming.collect { envelope ->
                when (val body = envelope.body) {
                    is Envelope.Body.Clipboard -> {
                        receive(body.value, phone)
                    }

                    // Android does not let a background app read the clipboard (§8).
                    is Envelope.Body.ClipboardRequest -> {
                        messenger.send(
                            Envelope.Body.Error(
                                Error(
                                    code = ErrorCode.ERROR_CODE_UNSUPPORTED,
                                    message = "Android does not allow reading the clipboard in the background",
                                ),
                            ),
                            replyTo = envelope.id,
                        )
                    }

                    else -> {
                        Unit
                    }
                }
            }
        }

        /**
         * Asks the PC for its latest item ("Paste from PC"); it arrives through [run].
         *
         * @return The text that says why it cannot be asked, or `null` when it was.
         */
        suspend fun requestFromPc(): Int? {
            val request = Envelope.Body.ClipboardRequest(ClipboardRequest())
            return when {
                !sharingOn() -> R.string.clipboard_turned_off
                messenger.send(request, Capability.CAPABILITY_CLIPBOARD) -> null
                messenger.connected -> R.string.pc_update_needed
                else -> R.string.pc_not_connected
            }
        }

        /**
         * Sends what the user copied elsewhere since the last item that went either way, when Fenpo
         * comes to the front (Android lets only the focused app read the clipboard, so this is as
         * close to automatic as it gets). Leaves out clips marked sensitive and clips older than ten
         * minutes, and does nothing while sharing is off or the PC is not connected.
         *
         * @return [ClipboardSendResult.SENT] when something went, else `null`.
         */
        suspend fun sendIfNew(): ClipboardSendResult? {
            if (!sharingOn()) return null
            val description = clipboard.primaryClipDescription ?: return null
            val copiedAt = description.timestamp
            val lastSeen = dataStore.data.first()[LAST_SEEN] ?: 0L
            if (copiedAt <= lastSeen || System.currentTimeMillis() - copiedAt > AUTO_SEND_WINDOW_MS) return null
            if (description.extras?.getBoolean(EXTRA_IS_SENSITIVE) == true) return null
            // It waits already; reading it again would only show Android's message once more.
            if (fresh()?.copiedAt == copiedAt) return null
            return sendCurrent().takeIf { it == ClipboardSendResult.SENT }?.also {
                Log.i(TAG, "Sent what was copied while Fenpo was in the background")
            }
        }

        /** Reads the clipboard and sends it. Call only while an activity of this app has focus. */
        suspend fun sendCurrent(): ClipboardSendResult {
            if (!sharingOn()) return ClipboardSendResult.TURNED_OFF
            val connected = messenger.connected
            if (!connected && pairedPcRepository.pairedPc.first() == null) return ClipboardSendResult.NOT_CONNECTED
            if (connected && Capability.CAPABILITY_CLIPBOARD !in messenger.capabilities.value) {
                return ClipboardSendResult.UNSUPPORTED
            }
            val clip = clipboard.primaryClip?.takeIf { it.itemCount > 0 } ?: return ClipboardSendResult.EMPTY
            val item =
                when (val content = read(clip)) {
                    null -> return ClipboardSendResult.EMPTY
                    Content.TooLarge -> return ClipboardSendResult.TOO_LARGE
                    is Content.Ready -> content.item
                }
            remember(item.item_id)
            val copiedAt = clip.description.timestamp
            if (!connected) {
                if (item.sensitive) return ClipboardSendResult.NOT_CONNECTED
                held = Held(item, copiedAt, SystemClock.elapsedRealtime())
                // The PC may have come while the clipboard was read.
                if (messenger.connected) sendHeld()
                return if (held == null) ClipboardSendResult.SENT else ClipboardSendResult.HELD
            }
            // A newer copy counts; the same one may still wait for Wi-Fi if it does not go now.
            if (held?.copiedAt != copiedAt) held = null
            if (!messenger.send(Envelope.Body.Clipboard(item), Capability.CAPABILITY_CLIPBOARD)) {
                // Connected but neither path took it: an image while only Bluetooth is up.
                val image = item.content is ClipboardItem.Content.Image
                return if (image) ClipboardSendResult.TOO_LARGE else ClipboardSendResult.NOT_CONNECTED
            }
            held = null
            sent(item, copiedAt)
            return ClipboardSendResult.SENT
        }

        private suspend fun sent(
            item: ClipboardItem,
            copiedAt: Long,
        ) {
            _toPc.value = if (item.sensitive) hidden() else item.content.plainText()?.take(PREVIEW_CHARS)
            seen(copiedAt)
        }

        /** The clipboard for a phone that uses this one ([PhoneHost][com.fenpo.android.core.connection.host.PhoneHost]). */
        internal sealed interface ForGuest {
            data class Ready(
                val item: ClipboardItem,
            ) : ForGuest

            data object Empty : ForGuest

            data object TooLarge : ForGuest

            data object TurnedOff : ForGuest
        }

        internal suspend fun forGuest(): ForGuest {
            if (!sharingOn()) return ForGuest.TurnedOff
            val clip = clipboard.primaryClip?.takeIf { it.itemCount > 0 } ?: return ForGuest.Empty
            return when (val content = read(clip)) {
                null -> ForGuest.Empty
                Content.TooLarge -> ForGuest.TooLarge
                is Content.Ready -> ForGuest.Ready(content.item)
            }
        }

        /** What [name], a phone that uses this one, copied. */
        internal suspend fun fromGuest(
            item: ClipboardItem,
            name: String,
        ) = receive(item, name)

        private sealed interface Content {
            data class Ready(
                val item: ClipboardItem,
            ) : Content

            data object TooLarge : Content
        }

        private suspend fun read(clip: ClipData): Content? {
            val first = clip.getItemAt(0)
            val id = UUID.randomUUID().toString()
            val now = Instant.now()
            first.uri?.let { uri ->
                val type = context.contentResolver.getType(uri)
                if (type in IMAGE_TYPES) {
                    val bytes = readLimited(uri) ?: return Content.TooLarge
                    return Content.Ready(
                        ClipboardItem(
                            item_id = id,
                            created_at = now,
                            content =
                                ClipboardItem.Content.Image(
                                    ClipboardImage(mime_type = type.orEmpty(), data_ = bytes.toByteString()),
                                ),
                        ),
                    )
                }
            }
            val text = first.coerceToText(context)?.toString()?.takeIf { it.isNotEmpty() } ?: return null
            // Password managers mark what they copy (Android 13+); the PC keeps it out of history.
            val sensitive = clip.description.extras?.getBoolean(EXTRA_IS_SENSITIVE) == true
            val isUrl =
                text.trim().let {
                    it.startsWith("http", ignoreCase = true) &&
                        Patterns.WEB_URL.matcher(it).matches()
                }
            return Content.Ready(
                if (isUrl) {
                    ClipboardItem(
                        item_id = id,
                        created_at = now,
                        sensitive = sensitive,
                        content = ClipboardItem.Content.Url(text.trim()),
                    )
                } else {
                    ClipboardItem(
                        item_id = id,
                        created_at = now,
                        sensitive = sensitive,
                        content = ClipboardItem.Content.Text(text),
                    )
                },
            )
        }

        /** The image's bytes, or `null` above the protocol's 512 KB clipboard limit. */
        private suspend fun readLimited(uri: Uri): ByteArray? =
            withContext(Dispatchers.IO) {
                // InputStream.readNBytes is API 33; this module runs on 31.
                context.contentResolver.openInputStream(uri)?.use { input ->
                    val out = ByteArrayOutputStream()
                    val buffer = ByteArray(BUFFER_BYTES)
                    while (out.size() <= MAX_IMAGE_BYTES) {
                        val read = input.read(buffer)
                        if (read < 0) return@use out.toByteArray()
                        out.write(buffer, 0, read)
                    }
                    null
                }
            }

        /** @param phone Name of the phone it is from, `null` for the PC. */
        private suspend fun receive(
            item: ClipboardItem,
            phone: String? = null,
        ) {
            if (item.item_id in sentIds || !sharingOn()) return
            val text = item.content.plainText()
            val image = (item.content as? ClipboardItem.Content.Image)?.value
            val clip =
                when {
                    text != null -> ClipData.newPlainText(LABEL, text)
                    image != null -> imageClip(image) ?: return
                    else -> return
                }
            // Android 13+ hides a sensitive clip in its own copy preview.
            if (item.sensitive) {
                clip.description.extras =
                    PersistableBundle().apply { putBoolean(EXTRA_IS_SENSITIVE, true) }
            }
            // Newer than what waits here.
            held = null
            clipboard.setPrimaryClip(clip)
            val setAt = System.currentTimeMillis()
            val preview = if (item.sensitive) hidden() else text?.take(PREVIEW_CHARS)
            if (phone == null) _fromPc.value = preview ?: context.getString(R.string.clipboard_image)
            Log.i(
                TAG,
                "Clipboard from ${if (phone == null) "the PC" else "a phone"}: ${if (image != null) "image" else "${preview?.length} chars"}",
            )
            notifyReceived(preview, phone)
            // Not to be sent back when Fenpo comes to the front.
            seen(setAt)
        }

        /** The image as a cache file named here, never from the PC's item id: the PC's text stays out of paths. */
        private suspend fun imageClip(image: ClipboardImage): ClipData? {
            val extension =
                when (image.mime_type) {
                    "image/png" -> "png"
                    "image/jpeg" -> "jpg"
                    else -> return null
                }
            val file =
                withContext(Dispatchers.IO) {
                    val folder = File(context.cacheDir, CLIPBOARD_FOLDER).apply { mkdirs() }
                    folder.listFiles()?.forEach { it.delete() }
                    File(folder, "${UUID.randomUUID()}.$extension").apply { writeBytes(image.data_.toByteArray()) }
                }
            val uri = FileProvider.getUriForFile(context, "${context.packageName}$AUTHORITY_SUFFIX", file)
            return ClipData.newUri(context.contentResolver, LABEL, uri)
        }

        private fun notifyReceived(
            preview: String?,
            phone: String?,
        ) {
            if (ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) !=
                PackageManager.PERMISSION_GRANTED
            ) {
                return
            }
            val manager = context.getSystemService(NotificationManager::class.java)
            manager.createNotificationChannel(
                NotificationChannel(
                    CHANNEL_ID,
                    context.getString(R.string.clipboard_channel_name),
                    NotificationManager.IMPORTANCE_LOW,
                ),
            )
            val notification =
                NotificationCompat
                    .Builder(context, CHANNEL_ID)
                    .setSmallIcon(DesignR.drawable.ic_notification)
                    .setContentTitle(
                        phone?.let { context.getString(R.string.clipboard_received_phone, it) }
                            ?: context.getString(R.string.clipboard_received),
                    ).setContentText(preview ?: context.getString(R.string.clipboard_image))
                    .setTimeoutAfter(NOTIFICATION_TIMEOUT_MS)
                    .setSilent(true)
                    .build()
            manager.notify(NOTIFICATION_ID, notification)
        }

        /** Settings > Features > "Clipboard sharing" covers both directions. */
        private suspend fun sharingOn(): Boolean =
            settingsRepository.settings
                .first()
                .features.clipboardSharing

        private fun hidden(): String = context.getString(R.string.clipboard_sensitive)

        private fun ClipboardItem.Content?.plainText(): String? =
            when (this) {
                is ClipboardItem.Content.Text -> value
                is ClipboardItem.Content.Url -> value
                else -> null
            }

        /** Remembers that the clip copied at [timestamp] went to or came from the PC. */
        private suspend fun seen(timestamp: Long) {
            dataStore.edit { it[LAST_SEEN] = maxOf(timestamp, it[LAST_SEEN] ?: 0L) }
        }

        private fun remember(id: String) {
            sentIds.addLast(id)
            while (sentIds.size > SENT_IDS) sentIds.removeFirst()
        }

        private companion object {
            const val TAG = "FenpoClipboard"
            const val LABEL = "Fenpo"
            const val CHANNEL_ID = "clipboard"
            const val NOTIFICATION_ID = 2
            const val NOTIFICATION_TIMEOUT_MS = 120_000L
            const val PREVIEW_CHARS = 80
            const val SENT_IDS = 16
            const val CLIPBOARD_FOLDER = "clipboard"
            const val AUTHORITY_SUFFIX = ".files"
            const val BUFFER_BYTES = 16 * 1024
            const val HOLD_MS = 5 * 60 * 1000L
            const val AUTO_SEND_WINDOW_MS = 10 * 60 * 1000L
            val LAST_SEEN = longPreferencesKey("clipboard_last_seen")

            /** ClipDescription.EXTRA_IS_SENSITIVE, API 33; the key is honoured as a plain string before that. */
            const val EXTRA_IS_SENSITIVE = "android.content.extra.IS_SENSITIVE"

            /** content.proto: larger images travel as a file transfer. */
            const val MAX_IMAGE_BYTES = 512 * 1024
            val IMAGE_TYPES = setOf("image/png", "image/jpeg")
        }
    }
