package com.fenpo.android.core.connection.openitem

import com.fenpo.android.core.connection.PcMessenger
import com.fenpo.android.core.connection.remote.WebLink
import com.fenpo.protocol.v1.Capability
import com.fenpo.protocol.v1.Envelope
import com.fenpo.protocol.v1.OpenItem
import com.fenpo.protocol.v1.OpenItemRequest
import com.fenpo.protocol.v1.OpenItemState
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.combine
import kotlinx.coroutines.flow.distinctUntilChanged
import javax.inject.Inject
import javax.inject.Singleton
import kotlin.time.Duration.Companion.seconds

/**
 * A page that is open on the PC.
 *
 * @property title For the user; the address without its scheme when the page has none.
 * @property app The browser there, may be empty.
 * @property positionMs How far a video is, when known.
 */
data class PcPage(
    val url: String,
    val title: String,
    val app: String = "",
    val positionMs: Long? = null,
)

/** What came of asking the PC for its page. */
sealed interface PcPageAnswer {
    data class Found(
        val page: PcPage,
    ) : PcPageAnswer

    /** Nothing that could go on here. */
    data object Nothing : PcPageAnswer

    /** A private window is in front there. */
    data object Private : PcPageAnswer

    /** Its user turned this off, the PC is not on Wi-Fi, too old, or did not answer. */
    data object NotAsked : PcPageAnswer
}

/**
 * "Going on with a page" from the PC to the phone (protocol/README): asks which page the PC has open, only when
 * the user looks for it. The address is not kept and not logged.
 */
@Singleton
class PcPages
    @Inject
    constructor(
        private val messenger: PcMessenger,
    ) {
        /** Whether the PC can be asked now. */
        val offered: Flow<Boolean> =
            combine(messenger.capabilities, messenger.wifi) { offered, wifi ->
                wifi && Capability.CAPABILITY_OPEN_ITEM in offered
            }.distinctUntilChanged()

        suspend fun ask(): PcPageAnswer {
            val request = Envelope.Body.OpenItemRequest(OpenItemRequest())
            val answer = messenger.request(request, Capability.CAPABILITY_OPEN_ITEM, TIMEOUT)
            return (answer?.body as? Envelope.Body.OpenItem)?.value?.toAnswer() ?: PcPageAnswer.NotAsked
        }

        private companion object {
            val TIMEOUT = 5.seconds
        }
    }

internal fun OpenItem.toAnswer(): PcPageAnswer =
    when (state) {
        OpenItemState.OPEN_ITEM_STATE_FOUND -> {
            // Anything but a web address could start another app here.
            url.trim().takeIf(WebLink::isWebLink)?.let { address ->
                PcPageAnswer.Found(
                    PcPage(
                        url = address,
                        title = title.trim().ifEmpty { address.substringAfter("://").trimEnd('/') },
                        app = app.trim(),
                        positionMs = position_ms?.takeIf { it > 0 },
                    ),
                )
            } ?: PcPageAnswer.Nothing
        }

        OpenItemState.OPEN_ITEM_STATE_PRIVATE -> {
            PcPageAnswer.Private
        }

        OpenItemState.OPEN_ITEM_STATE_NOT_ALLOWED -> {
            PcPageAnswer.NotAsked
        }

        else -> {
            PcPageAnswer.Nothing
        }
    }
