package com.fenpo.android.feature.home

import androidx.annotation.DrawableRes
import com.fenpo.android.core.designsystem.component.IconTone
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.protocol.v1.PcCommand

/** The icon the PC's user chose, by its name in protocol/README.md; a plain one for a name from later. */
@DrawableRes
internal fun PcCommand.iconRes(): Int =
    when (icon) {
        "terminal" -> FenpoIcons.Terminal
        "stop" -> FenpoIcons.Stop
        "folder" -> FenpoIcons.Folder
        "globe" -> FenpoIcons.Globe
        "music" -> FenpoIcons.Music
        "volume" -> FenpoIcons.VolumeUp
        "mic" -> FenpoIcons.Microphone
        "screen" -> FenpoIcons.Pc
        "lock" -> FenpoIcons.Lock
        "moon" -> FenpoIcons.Moon
        "power" -> FenpoIcons.Power
        "camera" -> FenpoIcons.Camera
        "game" -> FenpoIcons.Game
        "mail" -> FenpoIcons.Mail
        "chat" -> FenpoIcons.Message
        "code" -> FenpoIcons.Code
        "print" -> FenpoIcons.Print
        "star" -> FenpoIcons.Star
        "home" -> FenpoIcons.House
        "light" -> FenpoIcons.Lamp
        "keyboard" -> FenpoIcons.Keyboard
        else -> FenpoIcons.Play
    }

/** The colour the PC's user chose, or one of the phone's that a command keeps when the list changes. */
internal fun PcCommand.tone(): IconTone = TONES.getOrNull(color - 1) ?: TONES[id.hashCode().mod(TONES.size)]

/** In the order of protocol/README.md: pink, orange, green, blue, indigo, violet, slate, amber. */
private val TONES =
    listOf(
        IconTone.BLOOM,
        IconTone.CORAL,
        IconTone.LEAF,
        IconTone.SKY,
        IconTone.DUSK,
        IconTone.PLUM,
        IconTone.SLATE,
        IconTone.AMBER,
    )
