package com.fenpo.android.core.connection.notifications

import android.app.ActivityOptions
import android.app.Notification
import android.app.PendingIntent
import android.app.RemoteInput
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.os.Build
import android.os.Bundle
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification
import android.util.Log
import com.fenpo.android.core.connection.LinkPath
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.PcSession
import com.fenpo.android.core.connection.R
import com.fenpo.android.core.data.notifications.NotificationAppSettings
import com.fenpo.android.core.data.notifications.NotificationAppsRepository
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.protocol.v1.AppIcon
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.Error
import com.fenpo.protocol.v1.ErrorCode
import com.fenpo.protocol.v1.NotificationRemoved
import com.fenpo.protocol.v1.NotificationSnapshotDone
import com.fenpo.protocol.v1.PhoneNotification
import com.fenpo.protocol.v1.RunNotificationAction
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.asStateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.time.Instant
import java.time.LocalTime
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.atomic.AtomicLong
import javax.inject.Inject
import javax.inject.Singleton

/** The last notification that went to the PC, for "Notifications go to your PC" on the home screen. */
data class MirroredNotification(
    val sender: String,
    val at: Instant,
)

/**
 * Sends the phone's notifications to the PC and carries out what the PC asks back: dismiss, press
 * an action, reply (notification.proto, docs/ANDROID.md §6).
 *
 * After every `Hello` the channel gets a snapshot of the current notifications ending with
 * `NotificationSnapshotDone`; then posts and removals go on the best open path. `seq` is
 * time-based, so it keeps growing across process restarts without being stored.
 */
@Singleton
class NotificationMirror
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val apps: NotificationAppsRepository,
        private val settingsRepository: SettingsRepository,
    ) {
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)
        private val converter = NotificationConverter(context)
        private val pictures = NotificationPictures(context)
        private val seq = AtomicLong()
        private val sentKeys = ConcurrentHashMap.newKeySet<String>()
        private val mirroredApps = ConcurrentHashMap.newKeySet<String>()
        private val sendLock = Mutex()

        @Volatile private var listener: NotificationListenerService? = null

        @Volatile private var enabled = true

        @Volatile private var appSettings = NotificationAppSettings()

        private val _listening = MutableStateFlow(false)

        /** Whether Android runs Fenpo's listener now; it can stay off although the access is granted. */
        val listening: StateFlow<Boolean> = _listening.asStateFlow()

        private val _last = MutableStateFlow<MirroredNotification?>(null)

        /** The last notification sent, or `null` since the app started. */
        val last: StateFlow<MirroredNotification?> = _last.asStateFlow()

        /** Runs while the connection service runs: follows the settings, sessions and PC requests. */
        suspend fun run(): Unit =
            coroutineScope {
                launch { settingsRepository.settings.collect { enabled = it.features.notificationMirroring } }
                launch {
                    apps.settings.collect {
                        val before = appSettings
                        appSettings = it
                        rulesChanged(before, it)
                    }
                }
                launch { snapshots() }
                messenger.incoming.collect { envelope ->
                    when (val body = envelope.body) {
                        is Envelope.Body.DismissNotification -> dismiss(body.value.key)
                        is Envelope.Body.RunNotificationAction -> runAction(body.value, envelope.id)
                        is Envelope.Body.AppIconRequest -> sendIcon(body.value.app_id)
                        else -> Unit
                    }
                }
            }

        internal fun attach(service: NotificationListenerService) {
            listener = service
            _listening.value = true
        }

        internal fun detach(service: NotificationListenerService) {
            if (listener !== service) return
            listener = null
            _listening.value = false
        }

        /** Whether the browser [appId] says in a notification that it has private tabs open. */
        fun hasPrivateTabs(appId: String): Boolean =
            runCatching { listener?.activeNotifications.orEmpty() }
                .getOrDefault(emptyArray())
                .any { it.packageName == appId && it.notification.channelId in PRIVATE_TABS }

        /** Asks Android to run the listener again when it stopped, e.g. after an update of Fenpo. */
        fun listenAgain() {
            if (listener != null) return
            val component = ComponentName(context, FenpoNotificationListener::class.java)
            runCatching { NotificationListenerService.requestRebind(component) }
                .onFailure { Log.w(TAG, "The listener was not started again: ${it.message}") }
        }

        internal fun onPosted(sbn: StatusBarNotification) {
            if (!shouldMirror(sbn)) return
            scope.launch {
                val update = sbn.key in sentKeys
                apps.recordSeen(
                    sbn.packageName,
                    converter.appName(sbn.packageName),
                    converter.hasReply(sbn.notification),
                )
                // Read here: right after the start [appSettings] does not know the user's rules yet.
                val rules = apps.settings.first()
                if (!rules.isEnabled(sbn.packageName)) return@launch
                mirroredApps += sbn.packageName
                val notification = convert(sbn, rules, preExisting = false, update = update)
                val sent = sendBest(notification)
                Log.d(
                    TAG,
                    "${if (update) "Updated" else "New"} ${sbn.packageName}, ${notification.actions.size} action(s): ${if (sent) "sent" else "not sent"}",
                )
                if (sent) {
                    sentKeys += sbn.key
                    _last.value =
                        MirroredNotification(notification.title.ifEmpty { notification.app_name }, Instant.now())
                }
            }
        }

        internal fun onRemoved(sbn: StatusBarNotification) {
            if (!sentKeys.remove(sbn.key)) return
            scope.launch {
                val removed = NotificationRemoved(key = sbn.key, seq = nextSeq())
                messenger.send(Envelope.Body.NotificationRemoved(removed), Capability.CAPABILITY_NOTIFICATION_MIRROR)
            }
        }

        /** The picture is read only for Wi-Fi, and never for an app whose text is hidden: it says as much. */
        private suspend fun convert(
            sbn: StatusBarNotification,
            rules: NotificationAppSettings,
            preExisting: Boolean,
            update: Boolean,
            wifi: Boolean = messenger.wifiOpen,
        ): PhoneNotification {
            val notification =
                NotificationRules.apply(
                    converter.convert(sbn, nextSeq(), preExisting, update),
                    rules,
                    LocalTime.now(),
                    context.getString(R.string.notification_new),
                )
            if (!wifi || rules.hidesText(sbn.packageName) || notification.content_hidden) return notification
            return notification.copy(picture_jpeg = pictures.of(sbn.notification))
        }

        /** What the PC has already follows a changed rule: an app turned off goes, a text hides or comes back. */
        private suspend fun rulesChanged(
            before: NotificationAppSettings,
            now: NotificationAppSettings,
        ) {
            if (!messenger.connected) return
            for (sbn in listener?.activeNotifications.orEmpty()) {
                val app = sbn.packageName
                if (sbn.key !in sentKeys) continue
                if (!now.isEnabled(app)) {
                    onRemoved(sbn)
                } else if (before.hidesText(app) != now.hidesText(app)) {
                    sendBest(convert(sbn, now, preExisting = false, update = true).copy(silent = true))
                }
            }
        }

        /** New sessions get the snapshot; Bluetooth only when Wi-Fi is not open (protocol/README). */
        private suspend fun snapshots() {
            val served = HashSet<PcSession>()
            messenger.sessions.collect { open ->
                served.retainAll(open.values.toSet())
                for ((path, session) in open) {
                    if (session in served) continue
                    served += session
                    if (path == LinkPath.BLUETOOTH && LinkPath.WIFI in open) continue
                    scope.launch { snapshot(session, path) }
                }
            }
        }

        private suspend fun snapshot(
            session: PcSession,
            path: LinkPath,
        ) {
            if (Capability.CAPABILITY_NOTIFICATION_MIRROR !in session.awaitHello().capabilities) return
            val active = if (enabled) listener?.activeNotifications.orEmpty() else emptyArray()
            try {
                val rules = apps.settings.first()
                var sent = 0
                for (sbn in active) {
                    if (!shouldMirror(sbn) || !rules.isEnabled(sbn.packageName)) continue
                    mirroredApps += sbn.packageName
                    val wifi = path == LinkPath.WIFI
                    val full = convert(sbn, rules, preExisting = true, update = false, wifi)
                    val notification = if (wifi) full else NotificationConverter.fitForBle(full)
                    sendLock.withLock { session.send(Envelope.Body.PhoneNotification(notification)) }
                    sentKeys += sbn.key
                    sent++
                }
                session.send(Envelope.Body.NotificationSnapshotDone(NotificationSnapshotDone()))
                Log.i(TAG, "Snapshot of $sent notification(s) on $path")
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                Log.d(TAG, "Snapshot on $path cut short: ${e.message}")
            }
        }

        private suspend fun sendBest(notification: PhoneNotification): Boolean =
            sendLock.withLock {
                // When Wi-Fi goes at this moment it moves to Bluetooth, so what does not fit there goes first.
                sendOnWifi(notification) ||
                    messenger.send(
                        Envelope.Body.PhoneNotification(NotificationConverter.fitForBle(notification)),
                        Capability.CAPABILITY_NOTIFICATION_MIRROR,
                    )
            }

        private suspend fun sendOnWifi(notification: PhoneNotification): Boolean {
            // While it waits for its next connection, Bluetooth is faster.
            val session = messenger.sessions.value[LinkPath.WIFI]?.takeUnless { it.waits } ?: return false
            if (Capability.CAPABILITY_NOTIFICATION_MIRROR !in messenger.capabilities.value) return false
            return try {
                session.send(Envelope.Body.PhoneNotification(notification))
                true
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                Log.d(TAG, "Not sent on Wi-Fi: ${e.message}")
                false
            }
        }

        private fun shouldMirror(sbn: StatusBarNotification): Boolean {
            if (!enabled || sbn.packageName == context.packageName) return false
            val n = sbn.notification
            if (n.flags and Notification.FLAG_GROUP_SUMMARY != 0) return false
            // Ongoing ones are services, media and downloads, except a ringing call.
            if (sbn.isOngoing && n.category != Notification.CATEGORY_CALL) return false
            return true
        }

        /**
         * The active notification with [key], only if the PC was sent it and it is still mirrored: the
         * mirror is on, and the app is not turned off. Anything else is treated as gone, so the PC
         * cannot act on notifications the phone never showed it.
         */
        private fun mirroredNotification(key: String): StatusBarNotification? {
            if (!enabled || key !in sentKeys) return null
            return listener
                ?.activeNotifications
                ?.firstOrNull { it.key == key }
                ?.takeIf { shouldMirror(it) && appSettings.isEnabled(it.packageName) }
        }

        private fun dismiss(key: String) {
            val sbn = mirroredNotification(key)
            Log.i(
                TAG,
                "Dismiss from the PC: ${sbn?.packageName ?: "not mirrored or already gone"}${if (sbn?.isClearable == false) ", not clearable" else ""}",
            )
            if (sbn?.isClearable == true) listener?.cancelNotification(key)
        }

        private suspend fun runAction(
            request: RunNotificationAction,
            envelopeId: Long,
        ) {
            val sbn = mirroredNotification(request.key)
            val action =
                sbn
                    ?.takeUnless { appSettings.hidesText(it.packageName) }
                    ?.notification
                    ?.actions
                    ?.getOrNull(request.action_index)
            if (action == null) {
                keepReply(request)
                Log.i(
                    TAG,
                    "Action ${request.action_index} from the PC: ${if (sbn == null) "not mirrored or gone" else "no such action"}",
                )
                messenger.send(
                    Envelope.Body.Error(
                        Error(code = ErrorCode.ERROR_CODE_INVALID_REQUEST, message = "Notification or action is gone"),
                    ),
                    replyTo = envelopeId,
                )
                return
            }
            try {
                val fillIn = Intent()
                val inputs = action.remoteInputs.orEmpty()
                if (request.reply_text.isNotEmpty() && inputs.isNotEmpty()) {
                    val results =
                        Bundle().apply {
                            inputs.forEach {
                                putCharSequence(
                                    it.resultKey,
                                    request.reply_text,
                                )
                            }
                        }
                    RemoteInput.addResultsToIntent(inputs, fillIn, results)
                    RemoteInput.setResultsSource(fillIn, RemoteInput.SOURCE_FREE_FORM_INPUT)
                }
                action.actionIntent.send(context, 0, fillIn, null, null, null, startOptions())
                Log.i(
                    TAG,
                    "Ran \"${action.title}\" for the PC${if (request.reply_text.isNotEmpty()) " with a reply" else ""}",
                )
            } catch (e: PendingIntent.CanceledException) {
                keepReply(request)
                messenger.send(
                    Envelope.Body.Error(
                        Error(code = ErrorCode.ERROR_CODE_INVALID_REQUEST, message = "Action no longer available"),
                    ),
                    replyTo = envelopeId,
                )
            }
        }

        /** The PC knows only that the reply reached the phone, so the phone keeps what its app did not take. */
        private fun keepReply(request: RunNotificationAction) {
            if (request.reply_text.isNotEmpty()) UnsentReply.show(context, request.key, request.reply_text)
        }

        /**
         * Lets an action that opens a screen do so: apps with a companion device association may
         * start activities from the background for actions taken on the paired device.
         */
        private fun startOptions(): Bundle? =
            if (Build.VERSION.SDK_INT >= ANDROID_14) {
                ActivityOptions
                    .makeBasic()
                    .setPendingIntentBackgroundActivityStartMode(ActivityOptions.MODE_BACKGROUND_ACTIVITY_START_ALLOWED)
                    .toBundle()
            } else {
                null
            }

        private suspend fun sendIcon(appId: String) {
            // Only icons of apps whose notifications were mirrored: the PC asks for those.
            if (appId !in mirroredApps) return
            val png = converter.appIcon(appId) ?: return
            // Too large for Bluetooth: the PC asks again once Wi-Fi is up.
            messenger.send(
                Envelope.Body.AppIcon(AppIcon(app_id = appId, png = png)),
                Capability.CAPABILITY_NOTIFICATION_MIRROR,
            )
        }

        private fun nextSeq(): Long = seq.updateAndGet { maxOf(it + 1, System.currentTimeMillis() * MICROS_PER_MILLI) }

        private companion object {
            const val TAG = "FenpoMirror"
            const val ANDROID_14 = 34
            const val MICROS_PER_MILLI = 1000L

            /** Channels of the "close all private tabs" notification: Chrome and its relatives, Firefox. */
            val PRIVATE_TABS = setOf("incognito", "browsing-session")
        }
    }
