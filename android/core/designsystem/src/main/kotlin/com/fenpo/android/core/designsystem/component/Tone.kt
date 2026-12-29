package com.fenpo.android.core.designsystem.component

import androidx.annotation.DrawableRes
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.icon.FenpoIcons

/**
 * Colours of the icon tiles, the same as on the PC. They do not change with the theme: the white
 * glyph has its contrast from the tile, not from the card behind it.
 */
enum class IconTone(
    internal val start: Color,
    internal val end: Color,
) {
    BLOOM(Color(0xFFF0799A), Color(0xFFC93A63)),
    LEAF(Color(0xFF4DB389), Color(0xFF24795A)),
    DUSK(Color(0xFF7A80EA), Color(0xFF4E54C8)),
    INK(Color(0xFF666D9C), Color(0xFF3A4070)),
    SKY(Color(0xFF55A8EC), Color(0xFF2673BE)),
    AMBER(Color(0xFFF0A548), Color(0xFFC76C12)),
    PLUM(Color(0xFFB27AE2), Color(0xFF8445BC)),
    SLATE(Color(0xFF939AB6), Color(0xFF646B8E)),
    ;

    companion object {
        /** The tone [icon] has everywhere, so a subject keeps its colour from screen to screen. */
        fun of(
            @DrawableRes icon: Int,
        ): IconTone =
            when (icon) {
                FenpoIcons.Bell, FenpoIcons.Lock, FenpoIcons.Battery, FenpoIcons.Note -> AMBER
                FenpoIcons.Message, FenpoIcons.Photo, FenpoIcons.Hotspot, FenpoIcons.Plus, FenpoIcons.Gauge -> LEAF
                FenpoIcons.Bluetooth, FenpoIcons.Wifi, FenpoIcons.Globe, FenpoIcons.Pc -> SKY
                FenpoIcons.Folder, FenpoIcons.DoNotDisturb, FenpoIcons.Sun, FenpoIcons.Paste, FenpoIcons.Next -> DUSK
                FenpoIcons.Clipboard, FenpoIcons.Palette, FenpoIcons.Screenshot -> PLUM
                FenpoIcons.Camera, FenpoIcons.Pause -> INK
                FenpoIcons.Info, FenpoIcons.Gear, FenpoIcons.Keyboard -> SLATE
                else -> BLOOM
            }
    }
}

/** A white icon on a coloured tile, used as leading content of rows, cards and quick actions. */
@Composable
fun IconTile(
    @DrawableRes icon: Int,
    modifier: Modifier = Modifier,
    tone: IconTone = IconTone.of(icon),
) {
    Box(
        modifier =
            modifier
                .size(36.dp)
                .clip(RoundedCornerShape(11.dp))
                .background(Brush.linearGradient(listOf(tone.start, tone.end))),
        contentAlignment = Alignment.Center,
    ) {
        Icon(painterResource(icon), contentDescription = null, modifier = Modifier.size(20.dp), tint = Color.White)
    }
}
