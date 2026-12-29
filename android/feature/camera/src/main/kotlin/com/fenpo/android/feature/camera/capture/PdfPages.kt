package com.fenpo.android.feature.camera.capture

import java.io.Closeable
import java.io.OutputStream
import java.util.Locale
import kotlin.math.abs
import kotlin.math.max

/**
 * Writes a PDF of full-page JPEG pictures. Android's own `PdfDocument` stores pictures without
 * JPEG, which makes a scanned page ten times larger.
 */
internal class PdfPages(
    private val output: OutputStream,
) : Closeable {
    private val offsets = sortedMapOf<Int, Long>()
    private val pages = mutableListOf<Int>()
    private var written = 0L
    private var nextObject = FIRST_FREE

    init {
        text("%PDF-1.4\n")
        // Says to programs that copy files that this one is not text.
        write(byteArrayOf('%'.code.toByte(), -30, -29, -49, -45, '\n'.code.toByte()))
    }

    /** @param jpeg A colour JPEG of [width] × [height] pixels. */
    fun add(
        jpeg: ByteArray,
        width: Int,
        height: Int,
    ) {
        val (pageWidth, pageHeight) = pageSize(width, height).toList().map { "%.2f".format(Locale.ROOT, it) }
        val page = nextObject++
        val content = nextObject++
        val picture = nextObject++
        pages += page
        obj(page) {
            text(
                "<</Type/Page/Parent $TREE 0 R/MediaBox[0 0 $pageWidth $pageHeight]" +
                    "/Resources<</XObject<</P $picture 0 R>>>>/Contents $content 0 R>>",
            )
        }
        val drawing = "q $pageWidth 0 0 $pageHeight 0 0 cm /P Do Q"
        obj(content) { text("<</Length ${drawing.length}>>stream\n$drawing\nendstream") }
        obj(picture) {
            text(
                "<</Type/XObject/Subtype/Image/Width $width/Height $height/ColorSpace/DeviceRGB" +
                    "/BitsPerComponent 8/Filter/DCTDecode/Length ${jpeg.size}>>stream\n",
            )
            write(jpeg)
            text("\nendstream")
        }
    }

    override fun close() {
        obj(CATALOG) { text("<</Type/Catalog/Pages $TREE 0 R>>") }
        obj(TREE) { text("<</Type/Pages/Count ${pages.size}/Kids[${pages.joinToString(" ") { "$it 0 R" }}]>>") }
        val table = written
        text("xref\n0 $nextObject\n0000000000 65535 f \n")
        offsets.values.forEach { text("%010d 00000 n \n".format(Locale.ROOT, it)) }
        text("trailer<</Size $nextObject/Root $CATALOG 0 R>>\nstartxref\n$table\n%%EOF\n")
        output.close()
    }

    private fun obj(
        number: Int,
        body: () -> Unit,
    ) {
        offsets[number] = written
        text("$number 0 obj")
        body()
        text("\nendobj\n")
    }

    private fun text(text: String) = write(text.toByteArray(Charsets.US_ASCII))

    private fun write(bytes: ByteArray) {
        output.write(bytes)
        written += bytes.size
    }

    companion object {
        private const val CATALOG = 1
        private const val TREE = 2
        private const val FIRST_FREE = 3
        private const val A4_SHORT = 595.28f
        private const val A4_LONG = 841.89f

        /** Corners set by hand make an A4 sheet a little too wide or too long. */
        private const val A4_TOLERANCE = 0.08f

        /** Size in points: A4 for a sheet of about that shape, else as long as A4. */
        fun pageSize(
            width: Int,
            height: Int,
        ): Pair<Float, Float> {
            val long = max(width, height).toFloat()
            val short = minOf(width, height).toFloat()
            val isA4 = abs(long / short / (A4_LONG / A4_SHORT) - 1) < A4_TOLERANCE
            val shortSide = if (isA4) A4_SHORT else A4_LONG * short / long
            return if (height >= width) shortSide to A4_LONG else A4_LONG to shortSide
        }
    }
}
