package com.fenpo.android.feature.mirror

import android.Manifest
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.pm.PackageManager
import android.util.Log
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.media.AudioCapture
import com.fenpo.protocol.v1.AudioCodec
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.PhoneSoundRequest
import com.fenpo.protocol.v1.PhoneSoundStatus
import com.fenpo.protocol.v1.ScreenState
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import javax.inject.Inject
import javax.inject.Provider
import javax.inject.Singleton
import com.fenpo.android.core.designsystem.R as DesignR

/**
 * The phone's sound on the PC without its screen (sound.proto). Android lets an app hear others only
 * through its screen capture consent, so the PC's request becomes a notification that leads there,
 * and [PhoneSoundService] sends what plays.
 */
@Singleton
class PhoneSound
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val mirror: Provider<MirrorCoordinator>,
    ) : PcFeature {
        /** What to send, once the user consents. */
        @Volatile internal var codec = AudioCodec.AUDIO_CODEC_PCM_S16LE
            private set

        @Volatile private var stop: (() -> Unit)? = null
        private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default)

        override suspend fun run() {
            messenger.incoming.collect { envelope ->
                val request = (envelope.body as? Envelope.Body.PhoneSoundRequest)?.value ?: return@collect
                if (request.on) onStart(request) else onStop()
            }
        }

        override suspend fun leavePc() {
            dismiss()
            stop?.invoke()
        }

        private suspend fun onStart(request: PhoneSoundRequest) {
            if (stop != null) return
            if (mirror.get().streaming) {
                // The screen brings its own sound.
                report(ScreenState.SCREEN_STATE_FAILED, reason = "Screen mirroring runs")
                return
            }
            val chosen = AudioCapture.choose(request.accepted?.audio.orEmpty())
            // A PC that lists nothing takes the plain format every PC takes.
            codec =
                chosen.takeIf { it != AudioCodec.AUDIO_CODEC_UNSPECIFIED } ?: AudioCodec.AUDIO_CODEC_PCM_S16LE
            report(ScreenState.SCREEN_STATE_WAITING_FOR_CONSENT)
            ask()
            Log.i(TAG, "The PC asked for the phone's sound")
        }

        private suspend fun onStop() {
            dismiss()
            stop?.invoke() ?: report(ScreenState.SCREEN_STATE_STOPPED)
        }

        /** Mirroring begins: it has its own sound, and Android gives the capture to one of them. */
        internal fun end() {
            stop?.invoke()
        }

        /** The user said no to Android's question. */
        internal fun declined(reason: String) {
            scope.launch { report(ScreenState.SCREEN_STATE_STOPPED, reason = reason) }
        }

        internal fun attach(stop: () -> Unit) {
            this.stop = stop
            dismiss()
        }

        internal fun detach(stop: () -> Unit) {
            if (this.stop === stop) this.stop = null
        }

        internal suspend fun report(
            state: ScreenState,
            streamId: String = "",
            reason: String = "",
        ) {
            messenger.send(
                Envelope.Body.PhoneSoundStatus(PhoneSoundStatus(state = state, stream_id = streamId, reason = reason)),
            )
        }

        private fun ask() {
            if (ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) !=
                PackageManager.PERMISSION_GRANTED
            ) {
                return
            }
            val manager = context.getSystemService(NotificationManager::class.java)
            manager.createNotificationChannel(
                NotificationChannel(
                    CHANNEL_ID,
                    context.getString(R.string.phone_sound_request_channel),
                    NotificationManager.IMPORTANCE_HIGH,
                ),
            )
            val share =
                PendingIntent.getActivity(
                    context,
                    REQUEST_CODE,
                    MirrorConsentActivity.soundIntent(context),
                    PendingIntent.FLAG_IMMUTABLE,
                )
            val text = context.getString(R.string.phone_sound_request_text)
            val notification =
                NotificationCompat
                    .Builder(context, CHANNEL_ID)
                    .setSmallIcon(DesignR.drawable.ic_notification)
                    .setContentTitle(context.getString(R.string.phone_sound_request_title))
                    .setContentText(text)
                    .setStyle(NotificationCompat.BigTextStyle().bigText(text))
                    .setPriority(NotificationCompat.PRIORITY_HIGH)
                    .setContentIntent(share)
                    .setAutoCancel(true)
                    .addAction(0, context.getString(R.string.phone_sound_share), share)
                    .build()
            manager.notify(NOTIFICATION_ID, notification)
        }

        private fun dismiss() {
            context.getSystemService(NotificationManager::class.java).cancel(NOTIFICATION_ID)
        }

        private companion object {
            const val TAG = "FenpoSound"
            const val CHANNEL_ID = "phone_sound"
            const val NOTIFICATION_ID = 14
            const val REQUEST_CODE = 2
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class PhoneSoundModule {
    @Binds
    @IntoSet
    abstract fun feature(sound: PhoneSound): PcFeature
}
