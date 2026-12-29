package com.fenpo.android.core.connection

import android.app.AlarmManager
import android.content.Context
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.settings.SettingsRepository
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.suspendCancellableCoroutine
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.coroutines.resume

/**
 * Tells that the PC is gone when it has been away for the time the user chose, once for every time
 * it goes; off by default. The notification leaves by itself when the PC is back.
 */
@Singleton
internal class DisconnectAlert
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val status: ConnectionStatus,
        private val settingsRepository: SettingsRepository,
        private val pairedPcRepository: PairedPcRepository,
    ) : PcFeature {
        /** Waits this many minutes; tests shorten it. */
        internal var wait: suspend (Int) -> Unit = ::sleep

        override suspend fun run() {
            var wasThere = false
            combine(
                status.snapshot.map { it.connected }.distinctUntilChanged(),
                settingsRepository.settings.map { it.disconnectAlertMinutes }.distinctUntilChanged(),
                ::Pair,
            ).collectLatest { (connected, minutes) ->
                if (connected) {
                    wasThere = true
                    ConnectionNotifications.cancelAway(context)
                } else if (wasThere && minutes > 0) {
                    wait(minutes)
                    wasThere = false
                    val name = pairedPcRepository.pairedPc.first()?.name ?: return@collectLatest
                    ConnectionNotifications.tellAway(context, name, minutes)
                }
            }
        }

        /** An alarm, because a plain delay stands still while the phone sleeps. */
        private suspend fun sleep(minutes: Int) =
            suspendCancellableCoroutine { waiting ->
                val alarms = context.getSystemService(AlarmManager::class.java)
                val listener = AlarmManager.OnAlarmListener { if (waiting.isActive) waiting.resume(Unit) }
                alarms.setWindow(
                    AlarmManager.ELAPSED_REALTIME_WAKEUP,
                    SystemClock.elapsedRealtime() + minutes * MINUTE_MS,
                    MINUTE_MS,
                    "fenpo:away",
                    listener,
                    Handler(Looper.getMainLooper()),
                )
                waiting.invokeOnCancellation { alarms.cancel(listener) }
            }

        private companion object {
            const val MINUTE_MS = 60_000L
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class DisconnectAlertModule {
    @Binds
    @IntoSet
    abstract fun feature(alert: DisconnectAlert): PcFeature
}
