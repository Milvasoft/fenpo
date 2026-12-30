package com.fenpo.android.navigation

import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.ui.unit.Dp
import androidx.navigation3.runtime.NavEntry
import androidx.navigation3.runtime.NavKey
import androidx.navigation3.scene.Scene
import androidx.navigation3.scene.SceneStrategy
import androidx.navigation3.scene.SceneStrategyScope
import com.fenpo.android.core.designsystem.component.FenpoPanes
import com.fenpo.android.core.designsystem.component.LocalDetailShown

/** Marks a list that has what it opens beside it in a wide window. */
internal val LIST_PANE = mapOf<String, Any>("com.fenpo.pane.list" to true)

/** Marks a screen that can be beside such a list. */
internal val DETAIL_PANE = mapOf<String, Any>("com.fenpo.pane.detail" to true)

private fun Map<String, Any>.has(mark: Map<String, Any>) = mark.keys.all { it in this }

/**
 * Shows a list and the screen opened from it side by side.
 *
 * @param listWidth Width of the list with the tabs left of it.
 */
internal class PanesStrategy(
    private val listWidth: Dp,
) : SceneStrategy<NavKey> {
    override fun SceneStrategyScope<NavKey>.calculateScene(entries: List<NavEntry<NavKey>>): Scene<NavKey>? {
        val at = entries.indexOfLast { it.metadata.has(LIST_PANE) }
        if (at < 0 || entries.size - at > 2) return null
        val detail = entries.getOrNull(at + 1)
        if (detail != null && !detail.metadata.has(DETAIL_PANE)) return null
        return PanesScene(entries[at], detail, entries.dropLast(1), listWidth)
    }
}

/** The key is the list's alone: another detail changes the right side, not the whole screen. */
private data class PanesScene(
    private val list: NavEntry<NavKey>,
    private val detail: NavEntry<NavKey>?,
    override val previousEntries: List<NavEntry<NavKey>>,
    private val listWidth: Dp,
) : Scene<NavKey> {
    override val key: Any = "panes" to list.contentKey
    override val entries: List<NavEntry<NavKey>> = listOfNotNull(list, detail)
    override val metadata: Map<String, Any> = list.metadata
    override val content: @Composable () -> Unit = {
        CompositionLocalProvider(LocalDetailShown provides (detail != null)) {
            FenpoPanes(listWidth, detail, list = { list.Content() }, content = { it.Content() })
        }
    }
}
