package com.fenpo.android.core.designsystem.component

import androidx.annotation.DrawableRes
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.spring
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.TextAutoSize
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.fenpo.android.core.designsystem.theme.FenpoTheme

/** One tab of [FenpoBottomBar]. */
data class BottomBarItem(
    @param:DrawableRes val icon: Int,
    val label: String,
)

/** The height the floating bar covers at the bottom of a tab, zero where there is no bar. */
val LocalBottomBarSpace = staticCompositionLocalOf { 0.dp }

/** The end of a tab's scrolling content, high enough to bring the last row above the floating bar. */
@Composable
fun BottomBarSpacer(modifier: Modifier = Modifier) {
    val space: Dp = LocalBottomBarSpace.current
    Spacer(modifier.height(16.dp + space))
}

/**
 * The tabs in a rounded bar that floats over the content; the highlight glides to the chosen one.
 *
 * @param selected Index of the current tab in [items].
 */
@Composable
fun FenpoBottomBar(
    items: List<BottomBarItem>,
    selected: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = FenpoTheme.extendedColors
    val highlight = MaterialTheme.colorScheme.primary.copy(alpha = 0.14f)
    val place by animateFloatAsState(
        targetValue = selected.toFloat(),
        animationSpec = spring(HIGHLIGHT_DAMPING, Spring.StiffnessMediumLow),
        label = "tab",
    )
    Surface(
        modifier = modifier.widthIn(max = 480.dp).fillMaxWidth(),
        shape = RoundedCornerShape(BAR_CORNER),
        color = colors.card,
        contentColor = MaterialTheme.colorScheme.onSurface,
        border = BorderStroke(1.dp, colors.cardBorder),
        shadowElevation = 10.dp,
    ) {
        Row(
            modifier =
                Modifier
                    .selectableGroup()
                    .padding(6.dp)
                    .drawBehind {
                        val width = size.width / items.size
                        drawRoundRect(
                            color = highlight,
                            topLeft = Offset(place * width, 0f),
                            size = Size(width, size.height),
                            cornerRadius = CornerRadius((BAR_CORNER - 6.dp).toPx()),
                        )
                    },
        ) {
            items.forEachIndexed { index, item ->
                Tab(item, index == selected, onClick = { onSelect(index) }, Modifier.weight(1f))
            }
        }
    }
}

/** The tabs of [FenpoBottomBar] below each other, for the side of a wide window. */
@Composable
fun FenpoRail(
    items: List<BottomBarItem>,
    selected: Int,
    onSelect: (Int) -> Unit,
    modifier: Modifier = Modifier,
) {
    val colors = FenpoTheme.extendedColors
    val highlight = MaterialTheme.colorScheme.primary.copy(alpha = 0.14f)
    val place by animateFloatAsState(
        targetValue = selected.toFloat(),
        animationSpec = spring(HIGHLIGHT_DAMPING, Spring.StiffnessMediumLow),
        label = "tab",
    )
    Surface(
        modifier = modifier.width(RAIL_WIDTH),
        shape = RoundedCornerShape(BAR_CORNER),
        color = colors.card,
        contentColor = MaterialTheme.colorScheme.onSurface,
        border = BorderStroke(1.dp, colors.cardBorder),
        shadowElevation = 10.dp,
    ) {
        Column(
            modifier =
                Modifier
                    .selectableGroup()
                    .padding(6.dp)
                    .drawBehind {
                        val height = size.height / items.size
                        drawRoundRect(
                            color = highlight,
                            topLeft = Offset(0f, place * height),
                            size = Size(size.width, height),
                            cornerRadius = CornerRadius((BAR_CORNER - 6.dp).toPx()),
                        )
                    },
        ) {
            items.forEachIndexed { index, item ->
                Tab(item, index == selected, onClick = { onSelect(index) }, Modifier.fillMaxWidth().height(68.dp))
            }
        }
    }
}

/** What [FenpoRail] and the space around it take from the side of a window. */
val RailSpace = 104.dp

private val RAIL_WIDTH = 88.dp

@Composable
private fun Tab(
    item: BottomBarItem,
    selected: Boolean,
    onClick: () -> Unit,
    modifier: Modifier = Modifier,
) {
    val interactions = remember { MutableInteractionSource() }
    val scale by pressScale(interactions)
    val color by animateColorAsState(
        if (selected) MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant,
        label = "tab colour",
    )
    Column(
        modifier =
            modifier
                // The gliding highlight is the answer to a touch, so there is no ripple.
                .selectable(
                    selected = selected,
                    interactionSource = interactions,
                    indication = null,
                    role = Role.Tab,
                    onClick = onClick,
                ).heightIn(min = 52.dp)
                .padding(horizontal = 4.dp, vertical = 6.dp)
                .graphicsLayer {
                    scaleX = scale
                    scaleY = scale
                },
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(2.dp, Alignment.CenterVertically),
    ) {
        Icon(painterResource(item.icon), contentDescription = null, modifier = Modifier.size(22.dp), tint = color)
        Text(
            text = item.label,
            style = MaterialTheme.typography.labelMedium,
            color = color,
            // Four tabs leave little room for words like "Transferencias": those get smaller instead of cut.
            autoSize =
                TextAutoSize.StepBased(
                    minFontSize = 9.sp,
                    maxFontSize = MaterialTheme.typography.labelMedium.fontSize,
                ),
            maxLines = 1,
            overflow = TextOverflow.Ellipsis,
        )
    }
}

private val BAR_CORNER = 30.dp
private const val HIGHLIGHT_DAMPING = 0.78f
