package com.fenpo.android.feature.home

import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.size
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshots.Snapshot
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.test.assertIsSelected
import androidx.compose.ui.test.getUnclippedBoundsInRoot
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.onNodeWithText
import androidx.compose.ui.test.performClick
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.android.core.designsystem.component.BottomBarItem
import com.fenpo.android.core.designsystem.component.FenpoBottomBar
import com.fenpo.android.core.designsystem.component.StaggeredEntrance
import com.fenpo.android.core.designsystem.component.animatePlacement
import com.fenpo.android.core.designsystem.component.appear
import com.fenpo.android.core.designsystem.icon.FenpoIcons
import com.fenpo.android.core.designsystem.theme.FenpoTheme
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith

/** The movements of the design system, watched frame by frame. */
@RunWith(AndroidJUnit4::class)
class MotionTest {
    @get:Rule
    val compose = createComposeRule()

    private fun top(tag: String): Dp = compose.onNodeWithTag(tag).getUnclippedBoundsInRoot().top

    /** With the clock held, a change from the test has to be announced by hand. */
    private fun change(block: () -> Unit) =
        compose.runOnUiThread {
            block()
            Snapshot.sendApplyNotifications()
        }

    @Test
    fun partsOfAScreenComeInOneAfterTheOther() {
        compose.mainClock.autoAdvance = false
        compose.setContent {
            StaggeredEntrance {
                Box {
                    Box(Modifier.appear(0).size(10.dp).testTag("first"))
                    Box(Modifier.appear(4).size(10.dp).testTag("fifth"))
                }
            }
        }
        compose.mainClock.advanceTimeBy(150)
        assertTrue("the first is on its way: ${top("first")}", top("first") > 0.dp && top("first") < 12.dp)
        assertTrue("the fifth still waits: ${top("fifth")}", top("fifth") > 17.dp)
        compose.mainClock.advanceTimeBy(1_000)
        assertEquals(0f, top("first").value, 0.5f)
        assertEquals(0f, top("fifth").value, 0.5f)
    }

    @Test
    fun aPartThatComesLateDoesNotPlayASecondEntrance() {
        var late by mutableStateOf(false)
        compose.mainClock.autoAdvance = false
        compose.setContent {
            StaggeredEntrance {
                Box {
                    Box(Modifier.appear(0).size(10.dp).testTag("first"))
                    if (late) Box(Modifier.appear(1).size(10.dp).testTag("late"))
                }
            }
        }
        compose.mainClock.advanceTimeBy(600)
        change { late = true }
        compose.mainClock.advanceTimeBy(100)
        assertEquals(0f, top("late").value, 0.1f)
    }

    @Test
    fun theEntranceWaitsForTheFirstPart() {
        var ready by mutableStateOf(false)
        compose.mainClock.autoAdvance = false
        compose.setContent {
            StaggeredEntrance { Box { if (ready) Box(Modifier.appear(4).size(10.dp).testTag("part")) } }
        }
        compose.mainClock.advanceTimeBy(3_000)
        change { ready = true }
        compose.mainClock.advanceTimeBy(100)
        assertTrue("it comes in with the content: ${top("part")}", top("part") > 10.dp)
    }

    @Test
    fun aScreenLeftInTheMiddleDoesNotStartAgain() {
        var shown by mutableStateOf(true)
        var played by mutableStateOf(false)
        compose.mainClock.autoAdvance = false
        compose.setContent {
            if (shown) {
                StaggeredEntrance(played, { played = true }) { Box(Modifier.appear(4).size(10.dp).testTag("part")) }
            }
        }
        compose.mainClock.advanceTimeBy(150)
        assertTrue(top("part") > 10.dp)
        change { shown = false }
        compose.mainClock.advanceTimeBy(50)
        change { shown = true }
        compose.mainClock.advanceTimeBy(50)
        assertEquals(0f, top("part").value, 0.1f)
    }

    @Test
    fun rowsKeepStillWhileTheScreenComesIn() {
        var order by mutableStateOf(listOf("a", "b"))
        compose.mainClock.autoAdvance = false
        compose.setContent {
            StaggeredEntrance {
                Column(Modifier.appear(0)) {
                    order.forEach { key(it) { Box(Modifier.animatePlacement().size(100.dp).testTag(it)) } }
                }
            }
        }
        compose.mainClock.advanceTimeBy(500)
        change { order = listOf("b", "a") }
        compose.mainClock.advanceTimeBy(50)
        assertEquals(0f, top("b").value, 0.5f)
    }

    @Test
    fun withoutAnEntranceEverythingIsInItsPlaceAtOnce() {
        compose.mainClock.autoAdvance = false
        compose.setContent { Box(Modifier.appear(3).size(10.dp).testTag("part")) }
        assertEquals(0f, top("part").value, 0.1f)
    }

    @Test
    fun aMovedRowGlidesToItsNewPlace() {
        var order by mutableStateOf(listOf("a", "b"))
        compose.setContent {
            Column { order.forEach { key(it) { Box(Modifier.animatePlacement().size(100.dp).testTag(it)) } } }
        }
        assertEquals(100f, top("b").value, 0.5f)
        compose.mainClock.autoAdvance = false
        order = listOf("b", "a")
        compose.mainClock.advanceTimeByFrame()
        compose.mainClock.advanceTimeByFrame()
        assertTrue("b starts from where it was: ${top("b")}", top("b") > 60.dp)
        compose.mainClock.advanceTimeBy(2_000)
        assertEquals(0f, top("b").value, 0.5f)
        assertEquals(100f, top("a").value, 0.5f)
    }

    @Test
    fun theBarSelectsATab() {
        var selected by mutableIntStateOf(0)
        compose.setContent {
            FenpoTheme {
                FenpoBottomBar(
                    items = listOf(BottomBarItem(FenpoIcons.House, "Home"), BottomBarItem(FenpoIcons.Pc, "PC")),
                    selected = selected,
                    onSelect = { selected = it },
                )
            }
        }
        compose.onNodeWithText("PC").performClick()
        assertEquals(1, selected)
        compose.onNodeWithText("PC").assertIsSelected()
    }
}
