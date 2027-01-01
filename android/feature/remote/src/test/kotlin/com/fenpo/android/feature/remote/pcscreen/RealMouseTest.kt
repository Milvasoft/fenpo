package com.fenpo.android.feature.remote.pcscreen

import android.os.SystemClock
import android.view.InputDevice
import android.view.MotionEvent
import android.view.View
import androidx.compose.foundation.layout.Box
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.platform.testTag
import androidx.compose.ui.test.ExperimentalTestApi
import androidx.compose.ui.test.MouseButton
import androidx.compose.ui.test.click
import androidx.compose.ui.test.junit4.v2.createComposeRule
import androidx.compose.ui.test.onNodeWithTag
import androidx.compose.ui.test.performMouseInput
import androidx.compose.ui.test.performTouchInput
import androidx.compose.ui.test.performTrackpadInput
import androidx.test.ext.junit.runners.AndroidJUnit4
import com.fenpo.protocol.v1.PcButton
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.Config
import kotlin.math.abs
import kotlin.test.assertEquals
import kotlin.test.assertTrue

@OptIn(ExperimentalTestApi::class)
@RunWith(AndroidJUnit4::class)
@Config(qualifiers = "w960dp-h540dp-land-mdpi")
class RealMouseTest {
    @get:Rule val compose = createComposeRule()

    private val did = mutableListOf<String>()
    private val scrolled = mutableListOf<Pair<Float, Float>>()
    private var mouse: Boolean? = null
    private lateinit var view: View
    private var fingerY = 0f
    private val places = mutableListOf<Pair<Float, Float>>()

    private val picture get() = compose.onNodeWithTag("picture")

    @Before
    fun show() {
        val actions =
            PcScreenActions(
                point = { places += it },
                click = { did += "click" },
                rightClick = { did += "right click" },
                press = { did += "press" },
                button = { button, down -> did += "$button ${if (down) "down" else "up"}" },
                scroll = { dx, dy -> scrolled += dx to dy },
                mouse = { mouse = it },
                wheel = { dx, dy -> did += "wheel $dx $dy" },
            )
        compose.setContent {
            view = LocalView.current
            PcScreenView(
                state = PcScreenUiState(PcScreenPhase.SHOWING, width = 1920, height = 1080),
                actions = actions,
                onClose = {},
                onMonitor = {},
                onRetry = {},
            ) { Box(it.testTag("picture")) }
        }
    }

    @Test
    fun thePointerIsWhereTheMouseIs() {
        picture.performMouseInput { moveTo(Offset(width * 0.25f, height * 0.75f)) }
        val (x, y) = places.last()
        assertEquals(0.25f, x, 0.01f)
        assertEquals(0.75f, y, 0.01f)
        assertTrue(did.isEmpty())
    }

    @Test
    fun aButtonIsDownUntilItIsLetGo() {
        picture.performMouseInput {
            moveTo(Offset(width * 0.3f, height * 0.5f))
            press()
            moveTo(Offset(width * 0.6f, height * 0.5f))
        }
        assertEquals(listOf("${PcButton.PC_BUTTON_LEFT} down"), did)
        assertEquals(0.6f, places.last().first, 0.01f)
        picture.performMouseInput { release() }
        assertEquals("${PcButton.PC_BUTTON_LEFT} up", did.last())
        assertEquals(2, did.size, "No gesture of a finger beside it: $did")
    }

    @Test
    fun theOtherButtonsAndTheWheelAreThePcsOwn() {
        picture.performMouseInput {
            moveTo(Offset(width * 0.5f, height * 0.5f))
            click(button = MouseButton.Secondary)
            click(button = MouseButton.Tertiary)
            scroll(1f)
        }
        val (right, middle) = PcButton.PC_BUTTON_RIGHT to PcButton.PC_BUTTON_MIDDLE
        assertEquals(listOf("$right down", "$right up", "$middle down", "$middle up", "wheel 0.0 1.0"), did)
    }

    @Test
    fun theDeviceKnowsWhoseThePointerIs() {
        picture.performMouseInput { moveTo(Offset(width * 0.5f, height * 0.5f)) }
        assertEquals(true, mouse)
        picture.performTouchInput { click(Offset(width * 0.5f, height * 0.5f)) }
        assertEquals(false, mouse)
    }

    @Test
    fun oneFingerScrollsAsFarAsItGoesAndRunsOnWhenFlicked() {
        var atLift = 0f
        picture.performTouchInput {
            down(Offset(width * 0.5f, height * 0.8f))
            repeat(10) { moveBy(Offset(0f, -height * 0.05f), delayMillis = 10) }
        }
        atLift = scrolled.map { it.second }.sum()
        assertEquals(-0.5f, atLift, 0.03f)
        picture.performTouchInput { up() }
        compose.waitForIdle()
        assertTrue(scrolled.map { it.second }.sum() < atLift - 0.05f, "It runs on")
        assertTrue(did.isEmpty(), "$did")
    }

    /** Two fingers on the touchpad, lifted [after] so long; how far it went until then and in the end. */
    private fun swipe(
        after: Long,
        by: Offset,
    ): Pair<Offset, Offset> {
        fun gone() = Offset(scrolled.map { it.first }.sum(), scrolled.map { it.second }.sum())
        picture.performTrackpadInput {
            moveTo(Offset(width * 0.5f, height * 0.5f))
            panStart()
            repeat(10) {
                advanceEventTime(10)
                panMoveBy(by)
            }
        }
        val atLift = gone()
        picture.performTrackpadInput {
            advanceEventTime(after)
            panEnd()
        }
        compose.waitForIdle()
        return atLift to gone()
    }

    @Test
    fun twoFingersOnTheTouchpadRunOnWhenFlicked() {
        val (atLift, end) = swipe(after = 60, by = Offset(0f, 20f))
        assertTrue(abs(atLift.y) > 0.1f, "$atLift")
        assertTrue(abs(end.y) > abs(atLift.y) + 0.05f && end.y * atLift.y > 0, "It runs on: $atLift to $end")
    }

    @Test
    fun aFlickOnTheTouchpadRunsOnSidewaysToo() {
        val (atLift, end) = swipe(after = 20, by = Offset(20f, 0f))
        assertTrue(abs(end.x) > abs(atLift.x) + 0.05f && end.x * atLift.x > 0, "It runs on: $atLift to $end")
    }

    /** As Android 14 and later send it: [steps] moves of 20 pixels in one event. */
    private fun touchpad(
        action: Int,
        atMs: Long,
        steps: Int = 0,
    ) {
        val finger =
            MotionEvent.PointerProperties().apply {
                id = 0
                toolType = MotionEvent.TOOL_TYPE_FINGER
            }

        fun step() =
            MotionEvent.PointerCoords().apply {
                x = view.width / 2f
                // Compose leaves out moves that stay where they were.
                fingerY += if (steps > 0) 1f else 0f
                y = view.height / 2f + fingerY
                if (steps > 0) setAxisValue(MotionEvent.AXIS_GESTURE_SCROLL_Y_DISTANCE, 20f)
            }
        val start = SystemClock.uptimeMillis()
        val (int, long, float) = Triple(Int::class.java, Long::class.java, Float::class.java)
        val event =
            MotionEvent::class.java
                .getMethod(
                    "obtain",
                    long,
                    long,
                    int,
                    int,
                    Array<MotionEvent.PointerProperties>::class.java,
                    Array<MotionEvent.PointerCoords>::class.java,
                    int,
                    int,
                    float,
                    float,
                    int,
                    int,
                    int,
                    int,
                    int,
                    int,
                ).invoke(
                    null,
                    start,
                    start + atMs,
                    action,
                    1,
                    arrayOf(finger),
                    arrayOf(step()),
                    0,
                    0,
                    1f,
                    1f,
                    0,
                    0,
                    InputDevice.SOURCE_MOUSE,
                    0,
                    0,
                    MotionEvent.CLASSIFICATION_TWO_FINGER_SWIPE,
                ) as MotionEvent
        repeat(steps - 1) { event.addBatch(start + atMs + 2L * (it + 1), arrayOf(step()), 0) }
        compose.runOnUiThread { view.dispatchTouchEvent(event) }
        event.recycle()
    }

    @Test
    fun everyMoveOfTheTouchpadCountsAlsoThoseThatCameTogether() {
        touchpad(MotionEvent.ACTION_DOWN, 0)
        touchpad(MotionEvent.ACTION_MOVE, 10, steps = 1)
        val one = scrolled.map { it.second }.sum()
        scrolled.clear()
        touchpad(MotionEvent.ACTION_MOVE, 20, steps = 4)
        assertTrue(one != 0f)
        assertEquals(4 * one, scrolled.map { it.second }.sum(), 0.001f)
        assertEquals(1, scrolled.size, "Sent at once")
    }

    @Test
    fun fingersThatRestedOnTheTouchpadLeaveItWhereItIs() {
        val (atLift, end) = swipe(after = 300, by = Offset(0f, 20f))
        assertEquals(atLift, end)
    }

    @Test
    fun aFingerThatRestedLeavesItWhereItIs() {
        picture.performTouchInput {
            down(Offset(width * 0.5f, height * 0.8f))
            repeat(10) { moveBy(Offset(0f, -height * 0.05f), delayMillis = 10) }
            advanceEventTime(200)
            up()
        }
        compose.waitForIdle()
        assertEquals(-0.5f, scrolled.map { it.second }.sum(), 0.03f)
    }

    @Test
    fun aFingerStillTaps() {
        picture.performTouchInput { click(Offset(width * 0.5f, height * 0.5f)) }
        assertEquals(listOf("click"), did)
    }
}
