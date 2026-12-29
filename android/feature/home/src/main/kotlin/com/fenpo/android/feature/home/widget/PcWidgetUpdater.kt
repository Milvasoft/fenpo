package com.fenpo.android.feature.home.widget

import android.appwidget.AppWidgetManager
import android.content.ComponentName
import android.content.Context
import android.util.Log
import com.fenpo.android.core.connection.ConnectionStatus
import com.fenpo.android.core.data.pc.PairedPcRepository
import com.fenpo.android.core.data.settings.SettingsRepository
import dagger.hilt.android.qualifiers.ApplicationContext
import kotlinx.coroutines.CoroutineExceptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import javax.inject.Inject
import javax.inject.Singleton

/** Keeps the home screen widgets on the PC's name and connection while the app's process lives. */
@Singleton
class PcWidgetUpdater
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        pairedPcRepository: PairedPcRepository,
        connectionStatus: ConnectionStatus,
        settingsRepository: SettingsRepository,
    ) {
        private val scope =
            CoroutineScope(
                SupervisorJob() + Dispatchers.Default +
                    CoroutineExceptionHandler { _, e -> Log.w(TAG, "Widget not updated: ${e.message}") },
            )

        private val states: Flow<PcWidgetState> =
            combine(
                pairedPcRepository.pairedPc,
                connectionStatus.snapshot,
                settingsRepository.settings,
            ) { pc, connection, settings ->
                PcWidgetState(pc?.name, connection.connected, settings.connectionPaused)
            }.distinctUntilChanged()

        /** Call once when the process starts. */
        fun watch() {
            scope.launch { states.collect(::show) }
        }

        /** Draws the widgets as things are now, e.g. a new one. */
        internal suspend fun update() = show(states.first())

        private fun show(state: PcWidgetState) {
            val manager = AppWidgetManager.getInstance(context) ?: return
            val ids = manager.getAppWidgetIds(ComponentName(context, PcWidgetProvider::class.java))
            if (ids.isNotEmpty()) manager.updateAppWidget(ids, PcWidgetViews.responsive(context, state))
        }

        private companion object {
            const val TAG = "FenpoWidget"
        }
    }
