package com.fenpo.android.core.designsystem.component

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.material3.Icon
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.res.stringResource
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import com.fenpo.android.core.designsystem.R
import com.fenpo.android.core.designsystem.icon.FenpoIcons

// Tablets, unfolded phones and phones held sideways. Everything here goes by the width there is, never by
// the kind of device: a tablet that shows two apps side by side gives each the room of a phone.

/** From this window width on the tabs are in a rail at the side ([FenpoRail]). */
val RailFrom = 600.dp

/** From this window width on a list and what is chosen in it are side by side ([FenpoPanes]). */
val PanesFrom = 840.dp

/** From this width on a page has two columns ([FenpoColumns]). */
val ColumnsFrom = 640.dp

/** Rows and text do not get wider: an eye would lose the line, a hand the switch at its end. */
val ReadableWidth = 640.dp

private val WIDEST = 1200.dp

/** Keeps [content] at a width that reads well, in the middle of what there is. */
@Composable
fun ReadableBox(
    modifier: Modifier = Modifier,
    max: Dp = ReadableWidth,
    content: @Composable () -> Unit,
) {
    Box(modifier.fillMaxSize(), contentAlignment = Alignment.TopCenter) {
        Box(Modifier.widthIn(max = max).fillMaxSize()) { content() }
    }
}

/**
 * The parts of a page in two columns where there is room, below each other otherwise.
 *
 * @param split Gives the parts of both columns; its parameter says whether there is room for two. Without a second one
 *   the first is in the middle.
 */
@Composable
fun FenpoColumns(
    modifier: Modifier = Modifier,
    split: (Boolean) -> Pair<@Composable () -> Unit, (@Composable () -> Unit)?>,
) {
    BoxWithConstraints(modifier.fillMaxWidth(), contentAlignment = Alignment.TopCenter) {
        val (first, second) = split(maxWidth >= ColumnsFrom)
        if (second == null) {
            Column(Modifier.widthIn(max = ReadableWidth).fillMaxWidth()) { first() }
        } else {
            Row(Modifier.widthIn(max = WIDEST).fillMaxWidth()) {
                Column(Modifier.weight(1f)) { first() }
                Column(Modifier.weight(1f)) { second() }
            }
        }
    }
}

/** Whether what a list opens is shown beside it, so that the row it came from stays marked. */
val LocalDetailShown = compositionLocalOf { false }

/** The row of a list whose content is beside it. */
class OpenRow internal constructor(
    private val shown: Boolean,
    private val row: String?,
    private val onRow: (String) -> Unit,
) {
    /** Whether [id] is the row to mark. */
    fun isOpen(id: String): Boolean = shown && row == id

    /** The user chose [id]. */
    fun choose(id: String) = onRow(id)
}

/** Remembers which row of a list was opened last. */
@Composable
fun rememberOpenRow(): OpenRow {
    var row by rememberSaveable { mutableStateOf<String?>(null) }
    return OpenRow(LocalDetailShown.current, row) { row = it }
}

/**
 * A list and beside it what is chosen in it.
 *
 * @param listWidth Width of the list with what is left of it.
 * @param detail What is chosen, `null` for nothing. A new one fades in; the list stays where it is.
 */
@Composable
fun <T : Any> FenpoPanes(
    listWidth: Dp,
    detail: T?,
    list: @Composable () -> Unit,
    modifier: Modifier = Modifier,
    content: @Composable (T) -> Unit,
) {
    Row(modifier.fillMaxSize()) {
        Box(Modifier.width(listWidth).fillMaxHeight()) { list() }
        AnimatedContent(
            targetState = detail,
            modifier = Modifier.weight(1f).fillMaxHeight(),
            transitionSpec = {
                (
                    fadeIn(tween(PANE_IN, delayMillis = PANE_OUT)) +
                        slideInHorizontally(tween(PANE_IN, PANE_OUT, FenpoEasing)) { it / PANE_PART }
                ).togetherWith(fadeOut(tween(PANE_OUT)))
            },
            label = "pane",
        ) { shown ->
            if (shown == null) NothingChosen() else content(shown)
        }
    }
}

/** How wide the list beside a detail is in a window of [window]. */
fun paneListWidth(window: Dp): Dp = (window * LIST_PART).coerceIn(340.dp, 440.dp)

@Composable
private fun NothingChosen() {
    Column(
        modifier = Modifier.fillMaxSize().padding(32.dp),
        horizontalAlignment = Alignment.CenterHorizontally,
        verticalArrangement = Arrangement.spacedBy(12.dp, Alignment.CenterVertically),
    ) {
        val color = MaterialTheme.colorScheme.onSurfaceVariant
        Icon(painterResource(FenpoIcons.Chevron), contentDescription = null, Modifier.size(28.dp), tint = color)
        Text(
            text = stringResource(R.string.pane_nothing_chosen),
            modifier = Modifier.widthIn(max = 320.dp),
            style = MaterialTheme.typography.bodyLarge,
            color = color,
            textAlign = TextAlign.Center,
        )
    }
}

private const val LIST_PART = 0.36f
private const val PANE_IN = 220
private const val PANE_OUT = 90
private const val PANE_PART = 24
