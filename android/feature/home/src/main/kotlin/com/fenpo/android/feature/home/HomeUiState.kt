package com.fenpo.android.feature.home

import com.fenpo.android.core.connection.ConnectionProblem
import com.fenpo.android.core.connection.LinkKind
import com.fenpo.android.core.connection.VersionGap
import com.fenpo.android.core.data.settings.HomeLayout
import com.fenpo.android.core.designsystem.component.PcChoice
import java.time.Instant

/**
 * Everything the home screen shows.
 *
 * @property ready `false` until everything here was read once; the screen waits for it, so it comes in
 *   whole instead of filling up piece by piece.
 * @property pc The paired PC, or `null` before pairing.
 * @property pcs All paired PCs, to change between.
 * @property transferring A transfer is running; going to another PC stops it.
 * @property phoneClipboardPreview Start of the text "Send clipboard" sent last. The current
 *   clipboard is not read for this: Android announces every read with a message.
 * @property pcClipboardPreview Start of the PC's latest clipboard item.
 * @property recentPhotoCount Photos taken since the last transfer, offered by "Send photos".
 * @property mirroring Notification mirroring summary, or `null` when mirroring is off.
 * @property transfers Most recent transfers, newest first.
 * @property missingPermissions Permissions to remind of: missing and not skipped by the user.
 * @property hasNews An update brought something the user has not seen yet.
 * @property layout The user's order of what is under the PC card, and what they hid.
 * @property now Reference time for relative times ("2 min ago"); injected so screenshots are stable.
 */
data class HomeUiState(
    val ready: Boolean = true,
    val pc: PcCardState? = null,
    val pcs: List<PcChoice> = emptyList(),
    val transferring: Boolean = false,
    val phoneClipboardPreview: String? = null,
    val pcClipboardPreview: String? = null,
    val recentPhotoCount: Int = 0,
    val mirroring: MirroringSummary? = null,
    val transfers: List<TransferItem> = emptyList(),
    val missingPermissions: Int = 0,
    val hasNews: Boolean = false,
    val layout: HomeLayout = HomeLayout(),
    val now: Instant = Instant.EPOCH,
)

/**
 * The PC card at the top of the home screen.
 *
 * @property osLabel Operating system as reported in `Hello`, e.g. "Windows 11"; `null` until known.
 * @property searching A path to the PC is being tried right now.
 * @property phoneOnWifi Whether the phone is on a Wi‑Fi or Ethernet network.
 * @property canWake The PC told how it can be woken, and the phone is on a network to do it.
 * @property paused The user disconnected; nothing looks for the PC.
 * @property versionGap Which side has to be updated for everything to work; only while connected.
 * @property wifiKind What the Wi-Fi path runs over now, so the chip names it.
 * @property phone It is another phone, not a computer.
 * @property problem What the user can do something about, if anything; also while one path works.
 */
data class PcCardState(
    val name: String,
    val osLabel: String?,
    val connected: Boolean,
    val bluetooth: Boolean,
    val wifi: Boolean,
    val wifiKind: LinkKind = LinkKind.WIFI,
    val problem: ConnectionProblem? = null,
    val searching: Boolean = false,
    val phoneOnWifi: Boolean = true,
    val canWake: Boolean = false,
    val paused: Boolean = false,
    val versionGap: VersionGap = VersionGap.NONE,
    val id: String = "",
    val pairingUnfinished: Boolean = false,
    val phone: Boolean = false,
)

/** "Notifications go to your PC" row. */
data class MirroringSummary(
    val appCount: Int,
    val lastSender: String?,
    val lastAt: Instant?,
)

/** One row in "Recent transfers". [folder] is the destination folder on the PC for outgoing files. */
data class TransferItem(
    val id: String,
    val fileName: String,
    val incoming: Boolean,
    val at: Instant,
    val folder: String? = null,
    val phone: String? = null,
)
