package com.fenpo.android.feature.mirror

import java.text.BreakIterator

/**
 * A text field and its selection, for phones on which Fenpo can only set a field's whole text (before
 * Android 13).
 */
internal data class FieldText(
    val text: String,
    val start: Int,
    val end: Int,
) {
    fun insert(added: String): FieldText =
        FieldText(text.replaceRange(start, end, added), start + added.length, start + added.length)

    fun backspace(): FieldText =
        if (start < end) insert("") else FieldText(text.removeRange(before(start), start), before(start), before(start))

    fun delete(): FieldText =
        if (start < end) insert("") else FieldText(text.removeRange(start, after(start)), start, start)

    fun left(): FieldText = at(if (start < end) start else before(start))

    fun right(): FieldText = at(if (start < end) end else after(end))

    fun home(): FieldText = at(text.lastIndexOf('\n', start - 1) + 1)

    fun end(): FieldText = at(text.indexOf('\n', end).let { if (it < 0) text.length else it })

    fun all(): FieldText = copy(start = 0, end = text.length)

    private fun at(place: Int) = copy(start = place, end = place)

    private fun before(place: Int): Int =
        when {
            place == 0 -> {
                0
            }

            place < text.length -> {
                characters().preceding(place)
            }

            else -> {
                characters().run {
                    last()
                    previous()
                }
            }
        }

    private fun after(place: Int): Int = if (place == text.length) place else characters().following(place)

    /** Whole characters as people see them: an emoji of several parts goes at once. */
    private fun characters(): BreakIterator = BreakIterator.getCharacterInstance().also { it.setText(text) }

    companion object {
        /** From what a field says about itself; a selection it does not know lies at the end. */
        fun of(
            text: String,
            start: Int,
            end: Int,
        ): FieldText {
            if (start !in 0..text.length || end !in 0..text.length) return FieldText(text, text.length, text.length)
            return FieldText(text, minOf(start, end), maxOf(start, end))
        }
    }
}
