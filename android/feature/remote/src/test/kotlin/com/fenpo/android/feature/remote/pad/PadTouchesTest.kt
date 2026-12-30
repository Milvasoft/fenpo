package com.fenpo.android.feature.remote.pad

import com.fenpo.protocol.v1.PadButton
import org.junit.Test
import kotlin.math.abs
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertTrue

class PadTouchesTest {
    private val layout = PadLayout(width = 640f, height = 360f, dp = 1f)
    private val touches = PadTouches(layout)

    private fun spot(button: PadButton) = layout.buttons.first { it.hold.buttons == button.value }

    private fun down(
        id: Long,
        spot: PadSpot,
    ) = touches.down(id, spot.x, spot.y, 0)

    private fun buttons() = touches.now().reading.buttons

    @Test
    fun severalFingersHoldSeveralThings() {
        down(1, spot(PadButton.PAD_BUTTON_A))
        down(2, spot(PadButton.PAD_BUTTON_LEFT_SHOULDER))
        val trigger = layout.buttons.first { it.hold.rightTrigger > 0 }
        down(3, trigger)
        touches.down(4, 60f, 150f, 0)
        touches.move(4, 60f + layout.stickRadius, 150f)

        val now = touches.now()
        assertEquals(
            PadReading(
                buttons = PadButton.PAD_BUTTON_A.value or PadButton.PAD_BUTTON_LEFT_SHOULDER.value,
                leftX = 1f,
                rightTrigger = 1f,
            ),
            now.reading.copy(leftY = now.reading.leftY + 0f),
        )
        touches.up(1, 10)
        assertEquals(PadButton.PAD_BUTTON_LEFT_SHOULDER.value, buttons())
        touches.clear()
        assertTrue(touches.now().reading.resting)
    }

    @Test
    fun aStickBeginsWhereTheFingerLands() {
        touches.down(1, 40f, 120f, 0)
        assertEquals(HeldStick(40f, 120f, 40f, 120f), touches.now().left)
        assertTrue(touches.now().reading.resting)

        // Far up: the knob stays on its ring.
        touches.move(1, 40f, -500f)
        val now = touches.now()
        assertEquals(1f, now.reading.leftY, 0.001f)
        assertEquals(120f - layout.stickRadius, assertNotNull(now.left).knobY, 0.01f)
        assertNull(now.right)
    }

    @Test
    fun aStickGoesOnOverTheButtons() {
        touches.down(1, 330f, 200f, 0)
        val a = spot(PadButton.PAD_BUTTON_A)
        touches.move(1, a.x, a.y)
        assertEquals(0, buttons())
        assertTrue(touches.now().reading.rightX > 0.9f)
    }

    @Test
    fun aTapAndASecondTouchPressTheStickIn() {
        touches.down(1, 60f, 160f, 0)
        touches.up(1, 100)
        touches.down(2, 64f, 158f, 250)
        touches.move(2, 64f, 158f + layout.stickRadius)
        assertEquals(PadButton.PAD_BUTTON_LEFT_STICK.value, buttons())
        assertEquals(-1f, touches.now().reading.leftY, 0.001f)
        touches.up(2, 400)
        // The next touch is an ordinary one again.
        touches.down(3, 60f, 160f, 450)
        assertEquals(0, buttons())
    }

    @Test
    fun aStickGrabbedAgainIsNotPressedIn() {
        touches.down(1, 60f, 160f, 0)
        touches.move(1, 100f, 160f)
        touches.up(1, 100)
        touches.down(2, 60f, 160f, 200)
        assertEquals(0, buttons(), "It was moved, not tapped")
        touches.up(2, 250)
        touches.down(3, 60f, 160f, 700)
        assertEquals(0, buttons(), "Too late")
    }

    @Test
    fun theCrossHasEightDirections() {
        val cross = layout.cross
        touches.down(1, cross.x, cross.y, 0)
        assertEquals(0, buttons())
        val far = cross.width / 3
        val up = PadButton.PAD_BUTTON_UP.value
        val right = PadButton.PAD_BUTTON_RIGHT.value
        touches.move(1, cross.x, cross.y - far)
        assertEquals(up, buttons())
        touches.move(1, cross.x + far, cross.y - far)
        assertEquals(up or right, buttons())
        touches.move(1, cross.x + far, cross.y - far / 4)
        assertEquals(right, buttons())
        touches.move(1, cross.x - far, cross.y + far)
        assertEquals(PadButton.PAD_BUTTON_LEFT.value or PadButton.PAD_BUTTON_DOWN.value, buttons())
    }

    @Test
    fun aThumbSlidesFromButtonToButtonAndHoldsTwo() {
        val a = spot(PadButton.PAD_BUTTON_A)
        val b = spot(PadButton.PAD_BUTTON_B)
        down(1, a)
        assertEquals(PadButton.PAD_BUTTON_A.value, buttons())
        touches.move(1, (a.x + b.x) / 2, (a.y + b.y) / 2)
        assertEquals(PadButton.PAD_BUTTON_A.value or PadButton.PAD_BUTTON_B.value, buttons())
        touches.move(1, b.x, b.y)
        assertEquals(PadButton.PAD_BUTTON_B.value, buttons())
    }

    @Test
    fun nothingLiesOverAnythingElseOnAnyScreen() {
        val sizes = listOf(640f to 360f, 610f to 330f, 892f to 412f, 1280f to 800f, 800f to 1280f, 1000f to 500f)
        for ((width, height) in sizes) {
            val layout = PadLayout(width, height, dp = 1f)
            val spots = layout.buttons + layout.cross
            for (spot in spots) {
                assertTrue(spot.x - spot.width / 2 >= 0 && spot.x + spot.width / 2 <= width, "$width x $height: $spot")
                assertTrue(
                    spot.y - spot.height / 2 >= 0 && spot.y + spot.height / 2 <= height,
                    "$width x $height: $spot",
                )
                assertEquals(spot.part, layout.partAt(spot.x, spot.y))
                for (other in spots) {
                    if (other === spot) continue
                    val apart =
                        abs(spot.x - other.x) >= (spot.width + other.width) / 2 - 1 ||
                            abs(spot.y - other.y) >= (spot.height + other.height) / 2 - 1 ||
                            (spot.part == PadPart.FACE && other.part == PadPart.FACE)
                    assertTrue(apart, "$width x $height: $spot over $other")
                }
            }
        }
    }

    @Test
    fun onATabletItStaysUnderTheThumbs() {
        val tablet = PadLayout(1280f, 800f, dp = 1f)
        assertTrue(tablet.cross.x < 340f, "${tablet.cross}")
        assertTrue(tablet.leftStick.second > 400f, "${tablet.leftStick}")
    }
}
