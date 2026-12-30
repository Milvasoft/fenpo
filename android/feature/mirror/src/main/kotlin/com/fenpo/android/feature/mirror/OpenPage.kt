package com.fenpo.android.feature.mirror

import android.content.Context
import android.util.Log
import com.fenpo.android.core.connection.PcFeature
import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.media.MediaBridge
import com.fenpo.android.core.connection.notifications.NotificationMirror
import com.fenpo.android.core.connection.openitem.PageAddress
import com.fenpo.android.core.data.settings.SettingsRepository
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.OpenItem
import com.fenpo.protocol.v1.OpenItemState
import dagger.Binds
import dagger.Module
import dagger.hilt.InstallIn
import dagger.hilt.android.qualifiers.ApplicationContext
import dagger.hilt.components.SingletonComponent
import dagger.multibindings.IntoSet
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.withContext
import javax.inject.Inject
import javax.inject.Singleton

/**
 * "Going on with a page" from the phone to the PC (protocol/README): answers which page the browser on the
 * screen shows. Works through [FenpoAccessibilityService] and only while the user allows it in Settings. The
 * address goes to the PC that asked and nowhere else, also not into the log.
 */
@Singleton
class OpenPage
    @Inject
    constructor(
        @param:ApplicationContext private val context: Context,
        private val messenger: PcMessenger,
        private val settings: SettingsRepository,
        private val media: MediaBridge,
        private val notifications: NotificationMirror,
    ) : PcFeature {
        override suspend fun run() =
            messenger.incoming.collect { envelope ->
                if (envelope.body !is Envelope.Body.OpenItemRequest) return@collect
                val item = look()
                Log.i(TAG, "The PC asked for the open page: ${item.state.name.removePrefix("OPEN_ITEM_STATE_")}")
                messenger.answer(envelope, Envelope.Body.OpenItem(item))
            }

        private suspend fun look(): OpenItem {
            val service = FenpoAccessibilityService.running
            if (service == null || !settings.settings.first().openPage) {
                return OpenItem(state = OpenItemState.OPEN_ITEM_STATE_NOT_ALLOWED)
            }
            // Every step into the browser's window asks another process.
            return withContext(Dispatchers.Default) {
                val screen = runCatching { service.browserScreen() }.getOrNull()
                screen?.let(::item) ?: OpenItem(state = OpenItemState.OPEN_ITEM_STATE_NOTHING)
            }
        }

        private fun item(screen: BrowserScreen): OpenItem =
            when (val page = screen.page(privateTabs = notifications.hasPrivateTabs(screen.app))) {
                PhonePage.Nothing -> {
                    OpenItem(state = OpenItemState.OPEN_ITEM_STATE_NOTHING)
                }

                PhonePage.Private -> {
                    OpenItem(state = OpenItemState.OPEN_ITEM_STATE_PRIVATE)
                }

                is PhonePage.Found -> {
                    val position = media.positionOn(page.title, screen.app)
                    OpenItem(
                        state = OpenItemState.OPEN_ITEM_STATE_FOUND,
                        url = position?.let { PageAddress.at(page.url, it) } ?: page.url,
                        title = page.title,
                        app = name(screen.app),
                        position_ms = position,
                    )
                }
            }

        private fun name(app: String): String =
            runCatching {
                context.packageManager.let { it.getApplicationLabel(it.getApplicationInfo(app, 0)).toString() }
            }.getOrDefault("")

        private companion object {
            const val TAG = "FenpoOpenPage"
        }
    }

@Module
@InstallIn(SingletonComponent::class)
internal abstract class OpenPageModule {
    @Binds
    @IntoSet
    abstract fun feature(openPage: OpenPage): PcFeature
}
