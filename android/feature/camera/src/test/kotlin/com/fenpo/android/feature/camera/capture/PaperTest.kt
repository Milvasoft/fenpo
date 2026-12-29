package com.fenpo.android.feature.camera.capture

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.LinearGradient
import android.graphics.Paint
import android.graphics.Path
import android.graphics.Shader
import androidx.compose.ui.geometry.Offset
import androidx.test.ext.junit.runners.AndroidJUnit4
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.annotation.GraphicsMode
import kotlin.math.abs
import kotlin.test.assertEquals
import kotlin.test.assertFalse
import kotlin.test.assertNotNull
import kotlin.test.assertNull
import kotlin.test.assertSame
import kotlin.test.assertTrue

@RunWith(AndroidJUnit4::class)
@GraphicsMode(GraphicsMode.Mode.NATIVE)
class PaperTest {
    private val sheet =
        Quad(listOf(Offset(0.2f, 0.12f), Offset(0.83f, 0.17f), Offset(0.9f, 0.88f), Offset(0.12f, 0.84f)))

    @Test
    fun findsASheetOnATable() {
        val quad = assertNotNull(Paper.find(Samples.table(sheet)))
        quad.corners.zip(sheet.corners).forEach { (found, real) ->
            assertTrue(abs(found.x - real.x) < 0.02f && abs(found.y - real.y) < 0.02f, "$found instead of $real")
        }
    }

    @Test
    fun findsNothingWhereThereIsNoSheet() {
        val plain = Bitmap.createBitmap(600, 800, Bitmap.Config.ARGB_8888).apply { eraseColor(Color.LTGRAY) }
        assertNull(Paper.find(plain), "One colour")
        val speck = Quad(Quad.rectangle(0.4f, 0.4f, 0.55f, 0.5f))
        assertNull(Paper.find(Samples.table(speck)), "Too small")

        val lamp = Bitmap.createBitmap(600, 800, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(lamp)
        canvas.drawColor(Color.DKGRAY)
        val ring =
            Paint().apply {
                color = Color.WHITE
                style = Paint.Style.STROKE
                strokeWidth = 20f
            }
        canvas.drawCircle(300f, 400f, 250f, ring)
        assertNull(Paper.find(lamp), "Light, but not filled")
    }

    @Test
    fun straightensTheSheet() {
        val picture = Samples.table(sheet)
        val page = Paper.flatten(picture, sheet)
        assertTrue(page.height > page.width)
        // The red mark is in the top left corner of the sheet, the blue one at the bottom right.
        val nearLeft = page.getPixel(page.width / 12, page.height / 20)
        val nearRight = page.getPixel(page.width - page.width / 12, page.height - page.height / 20)
        assertTrue(Color.red(nearLeft) > Color.blue(nearLeft) + 60, Integer.toHexString(nearLeft))
        assertTrue(Color.blue(nearRight) > Color.red(nearRight) + 60, Integer.toHexString(nearRight))
        listOf(1 to 1, page.width - 2 to 1, 1 to page.height - 2, page.width - 2 to page.height - 2).forEach { (x, y) ->
            val pixel = page.getPixel(x.coerceIn(3, page.width - 4), y.coerceIn(3, page.height - 4))
            assertTrue(
                Color.red(pixel) + Color.blue(pixel) > 250,
                "The table is outside: ${Integer.toHexString(pixel)}",
            )
        }
    }

    @Test
    fun takesShadowsOffThePaperAndKeepsTheInk() {
        val page = Bitmap.createBitmap(480, 680, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(page)
        val light = Paint()
        light.shader =
            LinearGradient(
                0f,
                0f,
                480f,
                680f,
                Color.rgb(235, 225, 200),
                Color.rgb(150, 140, 125),
                Shader.TileMode.CLAMP,
            )
        canvas.drawRect(0f, 0f, 480f, 680f, light)
        val ink = Paint().apply { color = Color.rgb(30, 30, 40) }
        for (line in 0 until 20) canvas.drawRect(40f, 40f + line * 30, 400f, 46f + line * 30, ink)
        Paper.whiten(page)
        listOf(10 to 10, 470 to 670, 240 to 330, 440 to 60).forEach { (x, y) ->
            val pixel = page.getPixel(x, y)
            assertTrue(Color.red(pixel) > 235 && Color.blue(pixel) > 235, "$x,$y is ${Integer.toHexString(pixel)}")
        }
        assertTrue(Color.red(page.getPixel(200, 43)) < 70)
        assertTrue(Color.red(page.getPixel(200, 583)) < 90)
        assertEquals(255, Color.alpha(page.getPixel(200, 43)))
    }

    @Test
    fun smallPagesDoNotBreakIt() {
        for ((width, height) in listOf(1 to 1, 3 to 200, 200 to 3)) {
            val page = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888).apply { eraseColor(Color.GRAY) }
            Paper.whiten(page)
            Paper.find(page)
        }
    }

    @Test
    fun aCornerCannotFoldTheSheet() {
        val quad = Quad.Whole
        assertEquals(Offset(0.2f, 0.3f), quad.moved(0, Offset(0.2f, 0.3f)).corners[0])
        assertSame(quad, quad.moved(0, Offset(0.99f, 0.99f)))
        assertEquals(Offset(0f, 0f), quad.moved(0, Offset(-3f, -1f)).corners[0], "Stays in the picture")
        assertFalse(Quad(quad.corners.reversed()).convex)
    }
}

/** Drawn pictures of a sheet with writing on a dark table. */
internal object Samples {
    fun table(
        sheet: Quad,
        width: Int = 900,
        height: Int = 1200,
    ): Bitmap {
        val picture = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(picture)
        canvas.drawColor(Color.rgb(92, 68, 52))
        val matrix = android.graphics.Matrix()
        val to = sheet.corners.flatMap { listOf(it.x * width, it.y * height) }.toFloatArray()
        matrix.setPolyToPoly(floatArrayOf(0f, 0f, 210f, 0f, 210f, 297f, 0f, 297f), 0, to, 0, 4)
        canvas.concat(matrix)
        val paint = Paint(Paint.ANTI_ALIAS_FLAG)
        paint.shader =
            LinearGradient(
                0f,
                0f,
                210f,
                297f,
                Color.rgb(238, 232, 218),
                Color.rgb(205, 196, 180),
                Shader.TileMode.CLAMP,
            )
        canvas.drawPath(Path().apply { addRect(0f, 0f, 210f, 297f, Path.Direction.CW) }, paint)
        paint.shader = null
        paint.color = Color.rgb(190, 40, 40)
        canvas.drawRect(8f, 8f, 40f, 24f, paint)
        paint.color = Color.rgb(40, 60, 190)
        canvas.drawRect(170f, 273f, 202f, 289f, paint)
        paint.color = Color.rgb(50, 48, 52)
        for (line in 0 until 22) {
            canvas.drawRect(
                20f,
                40f + line * 10,
                if (line % 5 ==
                    4
                ) {
                    110f
                } else {
                    190f
                },
                43f + line * 10,
                paint,
            )
        }
        return picture
    }
}
