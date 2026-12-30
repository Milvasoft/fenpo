package com.fenpo.android.core.connection.openitem

import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.protocol.v1.OpenItem
import com.fenpo.protocol.v1.OpenItemState
import org.junit.Test
import org.junit.runner.RunWith
import kotlin.test.assertEquals

@RunWith(AndroidJUnit4::class)
class PcPagesTest {
    private fun found(
        url: String,
        title: String = "",
        position: Long? = null,
    ) = OpenItem(OpenItemState.OPEN_ITEM_STATE_FOUND, url, title, "Chrome", position).toAnswer()

    @Test
    fun takesAWebPage() {
        val page = PcPage("https://example.com/a", "A page", "Chrome", 61_000)
        assertEquals(PcPageAnswer.Found(page), found(" https://example.com/a ", " A page ", 61_000))
    }

    @Test
    fun aPageWithoutATitleIsCalledByItsAddress() {
        val page = PcPage("https://example.com/", "example.com", "Chrome")
        assertEquals(PcPageAnswer.Found(page), found("https://example.com/", position = 0))
    }

    /** `ACTION_VIEW` with something else could start any app. */
    @Test
    fun takesNothingButWebPages() {
        listOf("", "intent://x#Intent;end", "file:///sdcard/a", "tel:112", "https://", "example.com").forEach {
            assertEquals(PcPageAnswer.Nothing, found(it), it)
        }
    }

    @Test
    fun saysWhyThereIsNone() {
        fun answer(state: OpenItemState) = OpenItem(state).toAnswer()
        assertEquals(PcPageAnswer.Nothing, answer(OpenItemState.OPEN_ITEM_STATE_NOTHING))
        assertEquals(PcPageAnswer.Private, answer(OpenItemState.OPEN_ITEM_STATE_PRIVATE))
        assertEquals(PcPageAnswer.NotAsked, answer(OpenItemState.OPEN_ITEM_STATE_NOT_ALLOWED))
        assertEquals(PcPageAnswer.Nothing, answer(OpenItemState.OPEN_ITEM_STATE_UNSPECIFIED))
    }
}
