package com.fenpo.android.core.data.settings

/** A part of the home screen the user can move. The PC card and what waits for the user always come first. */
enum class HomeSection { QUICK_ACTIONS, NOTIFICATIONS, RECENT_TRANSFERS }

/** The quick actions on the home screen. */
enum class QuickAction { SEND_CLIPBOARD, PASTE_FROM_PC, SEND_PHOTOS, CAMERA }

/** One item of a list the user arranged; a hidden one keeps its place. */
data class Arranged<T>(
    val item: T,
    val shown: Boolean = true,
)

/** The user's order of the home screen, and what they hid. Both lists always hold every item once. */
data class HomeLayout(
    val sections: List<Arranged<HomeSection>> = HomeSection.entries.map { Arranged(it) },
    val actions: List<Arranged<QuickAction>> = QuickAction.entries.map { Arranged(it) },
) {
    /** The sections to draw. Without a single action there is nothing to draw for the quick actions. */
    val shownSections: List<HomeSection>
        get() = sections.shown().filter { it != HomeSection.QUICK_ACTIONS || shownActions.isNotEmpty() }

    val shownActions: List<QuickAction> get() = actions.shown()
}

private fun <T> List<Arranged<T>>.shown(): List<T> = filter { it.shown }.map { it.item }

/** Moves [item] one place up or down; the same list when there is no place to go. */
fun <T> List<Arranged<T>>.move(
    item: T,
    up: Boolean,
): List<Arranged<T>> {
    val from = indexOfFirst { it.item == item }
    val to = if (up) from - 1 else from + 1
    if (from < 0 || to !in indices) return this
    return toMutableList().apply { add(to, removeAt(from)) }
}

/** Shows or hides [item] where it is. */
fun <T> List<Arranged<T>>.show(
    item: T,
    shown: Boolean,
): List<Arranged<T>> = map { if (it.item == item) it.copy(shown = shown) else it }

/** Stored form: names in the user's order, a hidden one with a minus in front. */
internal fun <T : Enum<T>> List<Arranged<T>>.stored(): String =
    joinToString(",") { (if (it.shown) "" else HIDDEN) + it.item.name }

/**
 * Reads what [stored] wrote. What this version does not know and what is there twice is left out;
 * one of [known] that is missing comes after the one it follows by default, shown.
 */
internal fun <T : Enum<T>> arranged(
    known: List<T>,
    stored: String?,
): List<Arranged<T>> {
    val list =
        stored
            .orEmpty()
            .split(',')
            .mapNotNull { text ->
                known
                    .firstOrNull { it.name == text.removePrefix(HIDDEN) }
                    ?.let { Arranged(it, shown = !text.startsWith(HIDDEN)) }
            }.distinctBy { it.item }
            .toMutableList()
    known.forEachIndexed { index, item ->
        if (list.none { it.item == item }) {
            val before = known.getOrNull(index - 1)
            list.add(list.indexOfFirst { it.item == before } + 1, Arranged(item))
        }
    }
    return list
}

private const val HIDDEN = "-"
