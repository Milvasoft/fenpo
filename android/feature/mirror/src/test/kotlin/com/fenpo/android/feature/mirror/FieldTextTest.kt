package com.fenpo.android.feature.mirror

import org.junit.Test
import kotlin.test.assertEquals

class FieldTextTest {
    private fun field(marked: String): FieldText {
        val start = marked.indexOf('[')
        val end = marked.indexOf(']') - 1
        return FieldText(marked.replace("[", "").replace("]", ""), start, end)
    }

    @Test
    fun typesAtTheCursorAndOverASelection() {
        assertEquals(field("ab x[]c"), field("ab[]c").insert(" x"))
        assertEquals(field("ax[]d"), field("a[bc]d").insert("x"))
    }

    @Test
    fun deletesWholeCharacters() {
        assertEquals(field("a[]b"), field("aç[]b").backspace())
        assertEquals(field("a[]"), field("a\uD83D\uDE00[]").backspace())
        assertEquals(field("[]"), field("[]").backspace())
        assertEquals(field("a[]c"), field("a[]bc").delete())
        assertEquals(field("a[]"), field("a[]").delete())
        assertEquals(field("a[]d"), field("a[bc]d").delete())
    }

    @Test
    fun movesTheCursor() {
        assertEquals(field("a[]bc"), field("a[b]c").left())
        assertEquals(field("ab[]c"), field("a[b]c").right())
        assertEquals(field("[]ab"), field("[]ab").left())
        assertEquals(field("a\n[]bc\nd"), field("a\nb[]c\nd").home())
        assertEquals(field("a\nbc[]\nd"), field("a\nb[]c\nd").end())
        assertEquals(field("[]ab"), field("a[]b").home())
        assertEquals(field("[ab]"), field("a[]b").all())
    }

    @Test
    fun anUnknownSelectionLiesAtTheEnd() {
        assertEquals(field("ab[]"), FieldText.of("ab", -1, -1))
        assertEquals(field("ab[]"), FieldText.of("ab", 0, 7))
        assertEquals(field("[ab]"), FieldText.of("ab", 2, 0))
    }
}
