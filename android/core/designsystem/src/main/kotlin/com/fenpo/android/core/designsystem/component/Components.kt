package com.fenpo.android.core.designsystem.component

import androidx.annotation.DrawableRes
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.defaultMinSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.HorizontalDivider
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Surface
import androidx.compose.material3.Text
import androidx.compose.material3.ripple
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import com.fenpo.android.core.designsystem.theme.FenpoTheme

/**
 * Rounded card used for grouped content (24 dp corners, card colour, a hairline around it).
 *
 * @param onClick Makes the whole card a button that gives way a little under the finger.
 */
@Composable
fun FenpoCard(
    modifier: Modifier = Modifier,
    onClick: (() -> Unit)? = null,
    content: @Composable ColumnScope.() -> Unit,
) {
    val shape = RoundedCornerShape(24.dp)
    val interactions = remember { MutableInteractionSource() }
    val scale by pressScale(interactions)
    Surface(
        modifier =
            if (onClick == null) {
                modifier
            } else {
                modifier
                    .graphicsLayer {
                        scaleX = scale
                        scaleY = scale
                    }.clip(shape)
                    .clickable(interactionSource = interactions, indication = ripple(), onClick = onClick)
            },
        shape = shape,
        color = FenpoTheme.extendedColors.card,
        contentColor = MaterialTheme.colorScheme.onSurface,
        border = BorderStroke(1.dp, FenpoTheme.extendedColors.cardBorder),
    ) {
        Column(content = content)
    }
}

/**
 * Section heading above a group of rows, in the primary colour.
 *
 * @param first At the top of a column, where it needs no distance to something above.
 */
@Composable
fun SectionLabel(
    text: String,
    modifier: Modifier = Modifier,
    first: Boolean = false,
) {
    Text(
        text = text,
        modifier = modifier.padding(start = 16.dp, end = 16.dp, top = if (first) 0.dp else 22.dp, bottom = 6.dp),
        style = MaterialTheme.typography.titleSmall,
        color = MaterialTheme.colorScheme.primary,
    )
}

/**
 * One list or settings row: optional leading content, a title, optional supporting text and an
 * optional trailing slot (switch, button, status).
 *
 * @param selected What the row opens is shown beside the list.
 */
@Composable
fun FenpoListRow(
    title: String,
    modifier: Modifier = Modifier,
    titleLines: Int = 2,
    supporting: String? = null,
    leading: (@Composable () -> Unit)? = null,
    trailing: (@Composable RowScope.() -> Unit)? = null,
    selected: Boolean = false,
) {
    val highlight = MaterialTheme.colorScheme.primary
    val mark by animateFloatAsState(if (selected) SELECTED_ALPHA else 0f, label = "selected")
    Row(
        modifier =
            modifier
                .drawBehind { if (mark > 0f) drawRect(highlight, alpha = mark) }
                .then(if (selected) Modifier.semantics { this.selected = true } else Modifier)
                .fillMaxWidth()
                .defaultMinSize(minHeight = if (supporting == null) 56.dp else 72.dp)
                .padding(horizontal = 16.dp, vertical = 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = Arrangement.spacedBy(16.dp),
    ) {
        leading?.invoke()
        Column(modifier = Modifier.weight(1f)) {
            Text(
                text = title,
                style = MaterialTheme.typography.bodyLarge,
                maxLines = titleLines,
                overflow = TextOverflow.Ellipsis,
            )
            if (supporting != null) {
                Text(
                    text = supporting,
                    style = MaterialTheme.typography.bodyMedium,
                    color = MaterialTheme.colorScheme.onSurfaceVariant,
                )
            }
        }
        trailing?.invoke(this)
    }
}

/** Divider between rows inside a card. */
@Composable
fun RowDivider(modifier: Modifier = Modifier) {
    HorizontalDivider(
        modifier = modifier.padding(horizontal = 16.dp),
        color = MaterialTheme.colorScheme.outlineVariant,
    )
}

/** File type badge ("PDF", "JPG") shown in transfer lists. */
@Composable
fun FileTypeBadge(
    label: String,
    containerColor: Color,
    contentColor: Color,
    modifier: Modifier = Modifier,
) {
    Box(
        modifier =
            modifier
                .size(40.dp)
                .clip(RoundedCornerShape(12.dp))
                .background(containerColor),
        contentAlignment = Alignment.Center,
    ) {
        Text(text = label, color = contentColor, fontSize = 10.sp, fontWeight = FontWeight.Bold)
    }
}

/**
 * Connection path chip ("Bluetooth", "Wi‑Fi"). Active paths use the success container colours,
 * inactive ones an outline.
 */
@Composable
fun LinkChip(
    label: String,
    @DrawableRes icon: Int,
    active: Boolean,
    modifier: Modifier = Modifier,
) {
    val colors = FenpoTheme.extendedColors
    val container by animateColorAsState(
        if (active) colors.successContainer else colors.successContainer.copy(alpha = 0f),
        label = "chip",
    )
    val content by animateColorAsState(
        if (active) colors.onSuccessContainer else MaterialTheme.colorScheme.onSurfaceVariant,
        label = "chip text",
    )
    Surface(
        modifier = modifier.height(32.dp),
        shape = CircleShape,
        color = container,
        contentColor = content,
        border = if (active) null else BorderStroke(1.dp, MaterialTheme.colorScheme.outlineVariant),
    ) {
        Row(
            modifier = Modifier.padding(start = 10.dp, end = 14.dp),
            verticalAlignment = Alignment.CenterVertically,
            horizontalArrangement = Arrangement.spacedBy(8.dp),
        ) {
            Icon(painterResource(icon), contentDescription = null, modifier = Modifier.size(18.dp))
            Text(text = label, style = MaterialTheme.typography.labelLarge)
        }
    }
}

/** Highlighted note with an info icon; used for permission hints and platform limits. */
@Composable
fun NoteBox(
    text: String,
    @DrawableRes icon: Int,
    modifier: Modifier = Modifier,
    emphasized: Boolean = true,
) {
    val colors = MaterialTheme.colorScheme
    val container = if (emphasized) colors.primaryContainer else colors.surfaceContainerHigh
    val content = if (emphasized) colors.onPrimaryContainer else colors.onSurface
    Row(
        modifier =
            modifier
                .fillMaxWidth()
                .clip(RoundedCornerShape(16.dp))
                .background(container)
                .padding(horizontal = 16.dp, vertical = 14.dp),
        horizontalArrangement = Arrangement.spacedBy(12.dp),
    ) {
        Icon(
            painter = painterResource(icon),
            contentDescription = null,
            modifier = Modifier.size(20.dp),
            tint = if (emphasized) content else colors.onSurfaceVariant,
        )
        Text(text = text, style = MaterialTheme.typography.bodyMedium, color = content)
    }
}

private const val SELECTED_ALPHA = 0.12f
