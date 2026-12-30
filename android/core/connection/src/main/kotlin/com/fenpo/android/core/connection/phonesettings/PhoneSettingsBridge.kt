package com.fenpo.android.core.connection.phonesettings

import android.app.AppOpsManager
import android.app.NotificationManager
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.database.ContentObserver
import android.media.AudioManager
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.util.Log
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.PC_KNOWS_THE_NEW
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PhoneSettings
import com.fenpo.protocol.v1.PhoneSettingsChange
import com.fenpo.protocol.v1.RingMode
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.channels.awaitClose
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.callbackFlow
import kotlinx.coroutines.flow.conflate
import kotlinx.coroutines.launch
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.milliseconds

/**
 * The phone's brightness, volumes and ring mode on the PC (device.proto): tells them after `Hello` and on
 * every change, and sets what the PC wants. The volumes need no permission; brightness and silence do, and
 * the PC is told while they are missing.
 */
@Singleton
class PhoneSettingsBridge
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
    ) : PcFeature {
        private val audio = context.getSystemService(AudioManager::class.java)
        private val access = PhoneSettingsAccess(context)
        private var told: PhoneSettings? = null

        override suspend fun run() =
            coroutineScope {
                launch { messenger.newSessions(PC_KNOWS_THE_NEW).collect { tell(read()) } }
                launch {
                    changes().conflate().collect {
                        // A slider that is being dragged comes in many small steps.
                        delay(TOGETHER)
                        val now = read()
                        if (now != told) tell(now)
                    }
                }
                messenger.incoming.collect { envelope ->
                    val change = (envelope.body as? Envelope.Body.PhoneSettingsChange)?.value ?: return@collect
                    set(change)
                    // Also when nothing could be set, so that the PC's slider goes back.
                    tell(read())
                }
            }

        private suspend fun tell(settings: PhoneSettings) {
            told = settings
            messenger.send(Envelope.Body.PhoneSettings(settings), PC_KNOWS_THE_NEW)
        }

        private fun read(): PhoneSettings {
            val resolver = context.contentResolver
            return PhoneSettings(
                brightness_percent =
                    Settings.System
                        .getInt(resolver, Settings.System.SCREEN_BRIGHTNESS, -1)
                        .takeIf { it >= 0 }
                        ?.let(Levels::sliderOf),
                brightness_auto =
                    Settings.System.getInt(resolver, Settings.System.SCREEN_BRIGHTNESS_MODE, 0) ==
                        Settings.System.SCREEN_BRIGHTNESS_MODE_AUTOMATIC,
                ring_percent = volume(AudioManager.STREAM_RING),
                alarm_percent = volume(AudioManager.STREAM_ALARM),
                ring_mode =
                    when (audio.ringerMode) {
                        AudioManager.RINGER_MODE_SILENT -> RingMode.RING_MODE_SILENT
                        AudioManager.RINGER_MODE_VIBRATE -> RingMode.RING_MODE_VIBRATE
                        else -> RingMode.RING_MODE_SOUND
                    },
                brightness_needs_permission = !access.brightness,
                silent_needs_permission = !access.silence,
            )
        }

        private fun volume(stream: Int): Int? {
            if (audio.isVolumeFixed) return null
            val min = audio.getStreamMinVolume(stream)
            return Levels.percentOf(audio.getStreamVolume(stream), min, audio.getStreamMaxVolume(stream))
        }

        private fun set(change: PhoneSettingsChange) {
            if (access.brightness) {
                change.brightness_auto?.let {
                    put(
                        Settings.System.SCREEN_BRIGHTNESS_MODE,
                        if (it) {
                            Settings.System.SCREEN_BRIGHTNESS_MODE_AUTOMATIC
                        } else {
                            Settings.System.SCREEN_BRIGHTNESS_MODE_MANUAL
                        },
                    )
                }
                change.brightness_percent?.let {
                    put(Settings.System.SCREEN_BRIGHTNESS, Levels.brightnessOf(it))
                }
            }
            allowed {
                when (change.ring_mode) {
                    RingMode.RING_MODE_SOUND -> audio.ringerMode = AudioManager.RINGER_MODE_NORMAL
                    RingMode.RING_MODE_VIBRATE -> audio.ringerMode = AudioManager.RINGER_MODE_VIBRATE
                    RingMode.RING_MODE_SILENT -> if (access.silence) audio.ringerMode = AudioManager.RINGER_MODE_SILENT
                    RingMode.RING_MODE_UNSPECIFIED -> Unit
                }
            }
            change.ring_percent?.let { setVolume(AudioManager.STREAM_RING, it) }
            change.alarm_percent?.let { setVolume(AudioManager.STREAM_ALARM, it) }
        }

        private fun put(
            name: String,
            value: Int,
        ) = allowed { Settings.System.putInt(context.contentResolver, name, value) }

        private fun setVolume(
            stream: Int,
            percent: Int,
        ) = allowed {
            val step = Levels.stepOf(percent, audio.getStreamMinVolume(stream), audio.getStreamMaxVolume(stream))
            audio.setStreamVolume(stream, step, 0)
        }

        /** Going in or out of silence is Do Not Disturb's, and Android throws where that is not allowed. */
        private fun allowed(action: () -> Unit) {
            try {
                action()
            } catch (e: SecurityException) {
                Log.i(TAG, "Android does not allow it: ${e.message}")
            }
        }

        private fun changes(): Flow<Unit> =
            callbackFlow {
                val observer =
                    object : ContentObserver(Handler(Looper.getMainLooper())) {
                        override fun onChange(selfChange: Boolean) {
                            trySend(Unit)
                        }
                    }
                val receiver =
                    object : BroadcastReceiver() {
                        override fun onReceive(
                            context: Context,
                            intent: Intent,
                        ) {
                            trySend(Unit)
                        }
                    }
                val filter =
                    IntentFilter(AudioManager.RINGER_MODE_CHANGED_ACTION).apply {
                        addAction(VOLUME_CHANGED)
                        addAction(NotificationManager.ACTION_NOTIFICATION_POLICY_ACCESS_GRANTED_CHANGED)
                    }
                val operations = context.getSystemService(AppOpsManager::class.java)
                val granted = AppOpsManager.OnOpChangedListener { _, _ -> trySend(Unit) }
                context.contentResolver.registerContentObserver(Settings.System.CONTENT_URI, true, observer)
                ContextCompat.registerReceiver(context, receiver, filter, ContextCompat.RECEIVER_NOT_EXPORTED)
                operations.startWatchingMode(AppOpsManager.OPSTR_WRITE_SETTINGS, context.packageName, granted)
                awaitClose {
                    context.contentResolver.unregisterContentObserver(observer)
                    context.unregisterReceiver(receiver)
                    operations.stopWatchingMode(granted)
                }
            }

        private companion object {
            const val TAG = "FenpoPhoneSettings"

            /** Not in the SDK, but sent since Android 1; some phones store the volume late. */
            const val VOLUME_CHANGED = "android.media.VOLUME_CHANGED_ACTION"
            val TOGETHER = 200.milliseconds
        }
    }

/** The two things Android lets an app do only after its user said so in the system's settings. */
class PhoneSettingsAccess(
    private val context: Context,
) {
    val brightness: Boolean get() = Settings.System.canWrite(context)
    val silence: Boolean
        get() = context.getSystemService(NotificationManager::class.java).isNotificationPolicyAccessGranted
}

@Module
@InstallIn(SingletonComponent::class)
internal abstract class PhoneSettingsModule {
    @Binds
    @IntoSet
    abstract fun feature(bridge: PhoneSettingsBridge): PcFeature
}
