package com.fenpo.android.feature.camera.capture

import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Matrix
import android.graphics.Paint
import androidx.compose.ui.geometry.Offset
import kotlin.math.abs
import kotlin.math.hypot
import kotlin.math.max
import kotlin.math.min
import kotlin.math.roundToInt

/** The four corners of a sheet in a picture, each from 0 to 1, clockwise from the top left. */
data class Quad(
    val corners: List<Offset>,
) {
    init {
        require(corners.size == CORNERS)
    }

    /** Whether the corners still go round the sheet; crossed or folded ones cannot be straightened. */
    val convex: Boolean
        get() =
            corners.indices.all { i ->
                val a = corners[i]
                val b = corners[(i + 1) % CORNERS]
                val c = corners[(i + 2) % CORNERS]
                (b.x - a.x) * (c.y - b.y) - (b.y - a.y) * (c.x - b.x) > MIN_TURN
            }

    /** With corner [index] at [to], or unchanged where that would fold the sheet. */
    fun moved(
        index: Int,
        to: Offset,
    ): Quad {
        val inside = Offset(to.x.coerceIn(0f, 1f), to.y.coerceIn(0f, 1f))
        return Quad(corners.toMutableList().also { it[index] = inside }).takeIf { it.convex } ?: this
    }

    /** The part of the picture inside the corners. */
    val area: Float
        get() =
            abs(
                corners.indices
                    .sumOf { i ->
                        val a = corners[i]
                        val b = corners[(i + 1) % CORNERS]
                        (a.x * b.y - b.x * a.y).toDouble()
                    }.toFloat(),
            ) / 2

    companion object {
        const val CORNERS = 4
        private const val MIN_TURN = 0.0005f
        private const val INSET = 0.04f

        /** Almost the whole picture, for when no sheet was found. */
        val Whole = Quad(rectangle(INSET, INSET, 1 - INSET, 1 - INSET))

        fun rectangle(
            left: Float,
            top: Float,
            right: Float,
            bottom: Float,
        ) = listOf(Offset(left, top), Offset(right, top), Offset(right, bottom), Offset(left, bottom))
    }
}

/**
 * Looks for a light sheet on a darker table in a small grey copy of a picture: the largest light
 * area that has the shape of a sheet. The user sees the corners and can move them.
 */
internal object PaperFinder {
    /** Longest side of the grey copy. */
    const val SIDE = 200
    private const val LEVELS = 256
    private const val MIN_CONTRAST = 30
    private const val MIN_AREA = 0.12f
    private const val MAX_AREA = 0.97f

    /** Pictures and text on the sheet are dark, so the light area never fills it. */
    private const val MIN_FILL = 0.6f
    private const val MAX_FILL = 1.15f

    /** @param luma Brightness from 0 to 255, row by row. */
    fun find(
        luma: IntArray,
        width: Int,
        height: Int,
    ): Quad? {
        val threshold = threshold(luma) ?: return null
        val seen = BooleanArray(luma.size)
        val queue = IntArray(luma.size)
        var best: Area? = null
        for (start in luma.indices) {
            if (seen[start] || luma[start] <= threshold) continue
            val area = spread(start, luma, threshold, width, height, seen, queue)
            if (area.size > (best?.size ?: 0)) best = area
        }
        val quad = best?.quad(width, height)?.takeIf { it.convex } ?: return null
        val fill = best.size.toFloat() / (width * height) / quad.area
        return quad.takeIf { it.area in MIN_AREA..MAX_AREA && fill in MIN_FILL..MAX_FILL }
    }

    /** Between the light and the dark part (Otsu), or `null` when there are no two parts. */
    private fun threshold(luma: IntArray): Int? {
        val counts = IntArray(LEVELS)
        luma.forEach { counts[it.coerceIn(0, LEVELS - 1)]++ }
        val total = luma.sumOf { it.toLong() }
        var below = 0L
        var sumBelow = 0L
        var bestSpread = 0.0
        var result: Int? = null
        for (level in 0 until LEVELS - 1) {
            below += counts[level]
            sumBelow += level.toLong() * counts[level]
            val above = luma.size - below
            if (below == 0L || above == 0L) continue
            val contrast = (total - sumBelow).toDouble() / above - sumBelow.toDouble() / below
            val spread = below.toDouble() * above * contrast * contrast
            if (spread > bestSpread) {
                bestSpread = spread
                result = level.takeIf { contrast >= MIN_CONTRAST }
            }
        }
        return result
    }

    private class Area(
        first: Int,
    ) {
        var size = 0
        val corners = IntArray(Quad.CORNERS) { first }

        fun add(
            index: Int,
            width: Int,
        ) {
            size++
            if (sum(index, width) < sum(corners[0], width)) corners[0] = index
            if (difference(index, width) > difference(corners[1], width)) corners[1] = index
            if (sum(index, width) > sum(corners[2], width)) corners[2] = index
            if (difference(index, width) < difference(corners[3], width)) corners[3] = index
        }

        private fun sum(
            index: Int,
            width: Int,
        ) = index % width + index / width

        private fun difference(
            index: Int,
            width: Int,
        ) = index % width - index / width

        /** The corners are the outer edges of their pixels. */
        fun quad(
            width: Int,
            height: Int,
        ) = Quad(
            corners.mapIndexed { i, index ->
                val right = if (i == 1 || i == 2) 1 else 0
                val bottom = if (i >= 2) 1 else 0
                Offset((index % width + right).toFloat() / width, (index / width + bottom).toFloat() / height)
            },
        )
    }

    private fun spread(
        start: Int,
        luma: IntArray,
        threshold: Int,
        width: Int,
        height: Int,
        seen: BooleanArray,
        queue: IntArray,
    ): Area {
        val area = Area(start)
        var end = 1
        queue[0] = start
        seen[start] = true
        var next = 0
        while (next < end) {
            val index = queue[next++]
            area.add(index, width)
            val x = index % width
            val y = index / width
            for (side in 0 until Quad.CORNERS) {
                val near =
                    when (side) {
                        0 -> if (x > 0) index - 1 else continue
                        1 -> if (x < width - 1) index + 1 else continue
                        2 -> if (y > 0) index - width else continue
                        else -> if (y < height - 1) index + width else continue
                    }
                if (!seen[near] && luma[near] > threshold) {
                    seen[near] = true
                    queue[end++] = near
                }
            }
        }
        return area
    }
}

/** Turns the picture of a sheet into a page. */
internal object Paper {
    private const val CELL_COUNT = 24
    private const val WHITE = 248f

    /** Light part of a cell that is paper, not ink. */
    private const val PAPER_SHARE = 0.85f

    /** A darker area is a picture on the page, not a shadow on the paper. */
    private const val DARKEST_PAPER = 110f

    fun find(picture: Bitmap): Quad? {
        val scale = PaperFinder.SIDE.toFloat() / max(picture.width, picture.height)
        val width = (picture.width * scale).roundToInt().coerceAtLeast(1)
        val height = (picture.height * scale).roundToInt().coerceAtLeast(1)
        val small = Bitmap.createScaledBitmap(picture, width, height, true)
        val pixels = IntArray(width * height)
        small.getPixels(pixels, 0, width, 0, 0, width, height)
        return PaperFinder.find(IntArray(pixels.size) { luma(pixels[it]) }, width, height)
    }

    /** The sheet inside [quad], straightened. */
    fun flatten(
        picture: Bitmap,
        quad: Quad,
    ): Bitmap {
        val (a, b, c, d) = quad.corners.map { Offset(it.x * picture.width, it.y * picture.height) }
        val width = max(length(a, b), length(d, c)).roundToInt().coerceAtLeast(1)
        val height = max(length(a, d), length(b, c)).roundToInt().coerceAtLeast(1)
        val w = width.toFloat()
        val h = height.toFloat()
        val matrix = Matrix()
        val from = floatArrayOf(a.x, a.y, b.x, b.y, c.x, c.y, d.x, d.y)
        matrix.setPolyToPoly(from, 0, floatArrayOf(0f, 0f, w, 0f, w, h, 0f, h), 0, Quad.CORNERS)
        val page = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
        Canvas(page).drawBitmap(picture, matrix, Paint(Paint.FILTER_BITMAP_FLAG))
        return page
    }

    /** Takes shadows and the colour of the light off the paper; ink and pictures keep their colours. */
    fun whiten(page: Bitmap) {
        val width = page.width
        val height = page.height
        val cell = max(1, max(width, height) / CELL_COUNT)
        val columns = (width + cell - 1) / cell
        val rows = (height + cell - 1) / cell
        val pixels = IntArray(width * cell)
        // Red, green and blue of the paper in every cell.
        val paper = Array(COLOURS) { FloatArray(columns * rows) }
        for (row in 0 until rows) {
            val lines = min(cell, height - row * cell)
            page.getPixels(pixels, 0, width, 0, row * cell, width, lines)
            for (column in 0 until columns) {
                val colour = paperColour(pixels, width, column * cell, min(width, (column + 1) * cell), lines)
                for (i in 0 until COLOURS) paper[i][row * columns + column] = colour[i]
            }
        }
        val smooth = paper.map { smooth(it, columns, rows) }
        val line = IntArray(width)
        for (y in 0 until height) {
            page.getPixels(line, 0, width, 0, y, width, 1)
            for (x in 0 until width) {
                val pixel = line[x]
                var result = 0xFF
                for (i in 0 until COLOURS) {
                    val value = pixel shr (BYTE * (2 - i)) and 0xFF
                    val white = between(smooth[i], columns, rows, x.toFloat() / cell - HALF, y.toFloat() / cell - HALF)
                    result = result shl BYTE or min(0xFF, (value * WHITE / white).roundToInt())
                }
                line[x] = result
            }
            page.setPixels(line, 0, width, 0, y, width, 1)
        }
    }

    private fun paperColour(
        pixels: IntArray,
        width: Int,
        left: Int,
        right: Int,
        lines: Int,
    ): FloatArray {
        val colour = FloatArray(COLOURS)
        val counts = IntArray(LEVELS)
        for (i in 0 until COLOURS) {
            counts.fill(0)
            for (y in 0 until lines) {
                for (x in left until right) counts[pixels[y * width + x] shr (BYTE * (2 - i)) and 0xFF]++
            }
            var rest = ((right - left) * lines * PAPER_SHARE).toInt()
            var level = 0
            while (level < LEVELS - 1 && rest >= counts[level]) rest -= counts[level++]
            colour[i] = max(DARKEST_PAPER, level.toFloat())
        }
        return colour
    }

    /** A cell full of ink takes the paper of its neighbours; the edges between cells do not show. */
    private fun smooth(
        values: FloatArray,
        columns: Int,
        rows: Int,
    ): FloatArray {
        fun around(
            source: FloatArray,
            index: Int,
        ) = buildList {
            val x = index % columns
            val y = index / columns
            for (row in max(0, y - 1)..min(rows - 1, y + 1)) {
                for (column in max(0, x - 1)..min(columns - 1, x + 1)) add(source[row * columns + column])
            }
        }
        val lightest = FloatArray(values.size) { around(values, it).max() }
        return FloatArray(values.size) { around(lightest, it).average().toFloat() }
    }

    private fun between(
        values: FloatArray,
        columns: Int,
        rows: Int,
        x: Float,
        y: Float,
    ): Float {
        val column = x.coerceIn(0f, (columns - 1).toFloat())
        val row = y.coerceIn(0f, (rows - 1).toFloat())
        val left = min(column.toInt(), max(0, columns - 2))
        val top = min(row.toInt(), max(0, rows - 2))
        val right = min(left + 1, columns - 1)
        val bottom = min(top + 1, rows - 1)
        val dx = column - left
        val dy = row - top
        val above = values[top * columns + left] * (1 - dx) + values[top * columns + right] * dx
        val below = values[bottom * columns + left] * (1 - dx) + values[bottom * columns + right] * dx
        return above * (1 - dy) + below * dy
    }

    private fun length(
        a: Offset,
        b: Offset,
    ) = hypot(a.x - b.x, a.y - b.y)

    private fun luma(pixel: Int): Int {
        val red = pixel shr 16 and 0xFF
        val green = pixel shr 8 and 0xFF
        return (red * 77 + green * 150 + (pixel and 0xFF) * 29) shr 8
    }

    private const val COLOURS = 3
    private const val BYTE = 8
    private const val LEVELS = 256
    private const val HALF = 0.5f
}
