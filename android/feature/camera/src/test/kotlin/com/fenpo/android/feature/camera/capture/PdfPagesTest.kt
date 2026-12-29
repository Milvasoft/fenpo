package com.fenpo.android.feature.camera.capture

import org.junit.Test
import java.io.ByteArrayOutputStream
import java.util.Locale
import kotlin.test.assertEquals
import kotlin.test.assertTrue

class PdfPagesTest {
    private fun pdf(vararg pictures: Triple<ByteArray, Int, Int>): String {
        val output = ByteArrayOutputStream()
        PdfPages(output).use { pdf -> pictures.forEach { (jpeg, width, height) -> pdf.add(jpeg, width, height) } }
        // One character per byte, so places in the text are places in the file.
        return output.toString(Charsets.ISO_8859_1)
    }

    @Test
    fun everyObjectIsWhereTheTableSays() {
        val jpeg = ByteArray(256) { it.toByte() }
        val text = pdf(Triple(jpeg, 2480, 3508), Triple(jpeg, 3000, 1000))
        val table = text.substringAfterLast("startxref\n").substringBefore("\n").toInt()
        assertTrue(text.startsWith("xref\n0 9\n", table))
        val places =
            text
                .substring(table)
                .lines()
                .drop(3)
                .take(8)
        places.forEachIndexed { index, line ->
            assertEquals(19, line.length, "Lines of 20 bytes with the line feed")
            assertTrue(text.startsWith("${index + 1} 0 obj", line.take(10).toInt()), "Object ${index + 1}")
        }
        assertTrue("/Kids[3 0 R 6 0 R]" in text && "/Count 2" in text)
        assertTrue(text.contains("/Length 256>>stream\n" + jpeg.toString(Charsets.ISO_8859_1) + "\nendstream"))
        Regex("""<</Length (\d+)>>stream\n(q .*? Q)\nendstream""")
            .findAll(text)
            .toList()
            .also {
                assertEquals(2, it.size)
            }.forEach {
                assertEquals(it.groupValues[1].toInt(), it.groupValues[2].length)
            }
    }

    @Test
    fun numbersDoNotFollowTheLanguage() {
        val before = Locale.getDefault()
        try {
            Locale.setDefault(Locale.forLanguageTag("ar-EG-u-nu-arab"))
            assertTrue("/MediaBox[0 0 595.28 841.89]" in pdf(Triple(ByteArray(1), 2480, 3508)))
        } finally {
            Locale.setDefault(before)
        }
    }

    @Test
    fun pagesAreAsLongAsA4() {
        assertEquals(595.28f to 841.89f, PdfPages.pageSize(2400, 3508), "About A4")
        assertEquals(841.89f to 595.28f, PdfPages.pageSize(3508, 2480))
        val (width, height) = PdfPages.pageSize(1000, 3000)
        assertEquals(841.89f, height)
        assertEquals(280.63f, width, 0.01f)
    }
}
