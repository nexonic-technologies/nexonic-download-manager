package com.nexonic.downloadmanager.convert

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipInputStream
import java.util.zip.ZipOutputStream

/** "Make smaller" for PDFs and Office files (the same cases as windows/Tests/ShrinkTests.cs). */
class ShrinkTest {
    private val w = 200
    private val h = 150

    private fun pixels() = ByteArray(w * h * 3).also { java.util.Random(1).nextBytes(it) }

    private fun fakeJpeg(w: Int, h: Int, components: Int = 3, padding: Int = 0): ByteArray {
        val b = mutableListOf(0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0, 0, 0xFF, 0xC0, 0x00, 8 + 3 * components, 8, h shr 8, h and 0xFF, w shr 8, w and 0xFF, components)
        repeat(components) { b += listOf(it + 1, 0x11, 0) }
        repeat(padding) { b += 0 }
        b += listOf(0xFF, 0xD9)
        return ByteArray(b.size) { b[it].toByte() }
    }

    /** A one-page PDF with text, a link and a picture (Flate with PNG predictors); classic table or packed objects. */
    private fun makePdf(packed: Boolean, encrypted: Boolean = false): ByteArray {
        val px = pixels()
        val predicted = ByteArrayOutputStream()
        for (y in 0 until h) {
            predicted.write(y % 2)  // None and Sub rows
            for (x in 0 until w * 3) {
                val v = px[y * w * 3 + x].toInt()
                predicted.write(if (y % 2 == 1 && x >= 3) v - px[y * w * 3 + x - 3].toInt() else v)
            }
        }
        val image = Shrink.deflate(predicted.toByteArray())
        val content = ("BT /F1 12 Tf 50 700 Td (Hello small) Tj ET\nq 200 0 0 150 50 400 cm /Im0 Do Q\n" + "% padding\n".repeat(200)).toByteArray()
        val plain = linkedMapOf(
            1 to "<< /Type /Catalog /Pages 2 0 R >>",
            2 to "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            3 to "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /XObject << /Im0 5 0 R >> /Font << /F1 6 0 R >> >> /Contents 4 0 R /Annots [7 0 R] >>",
            6 to "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            7 to "<< /Type /Annot /Subtype /Link /Rect [50 690 200 715] /A << /S /URI /URI (https://example.com) >> >>",
        )
        val o = ByteArrayOutputStream()
        fun put(s: String) = o.write(s.toByteArray(Charsets.ISO_8859_1))
        val offsets = HashMap<Int, Int>()
        put("%PDF-1.5\n")
        fun stream(n: Int, dict: String, data: ByteArray) {
            offsets[n] = o.size()
            put("$n 0 obj\n${dict.replace("LEN", data.size.toString())}\nstream\n"); o.write(data); put("\nendstream\nendobj\n")
        }
        stream(4, "<< /Length LEN >>", content)
        stream(5, "<< /Type /XObject /Subtype /Image /Width $w /Height $h /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors 3 /Columns $w >> /Length LEN >>", image)
        val encrypt = if (encrypted) " /Encrypt << /Filter /Standard /V 1 /R 2 /O <00> /U <00> /P -4 >>" else ""
        if (!packed) {
            for ((n, body) in plain) { offsets[n] = o.size(); put("$n 0 obj\n$body\nendobj\n") }
            val xref = o.size()
            put("xref\n0 8\n0000000000 65535 f\r\n")
            for (n in 1 until 8) put("%010d 00000 n\r\n".format(offsets[n]))
            put("trailer\n<< /Size 8 /Root 1 0 R$encrypt >>\nstartxref\n$xref\n%%EOF\n")
            return o.toByteArray()
        }
        val head = StringBuilder()
        val bodies = StringBuilder()
        for ((n, body) in plain) { head.append("$n ${bodies.length} "); bodies.append(body).append('\n') }
        stream(8, "<< /Type /ObjStm /N ${plain.size} /First ${head.length} /Filter /FlateDecode /Length LEN >>", Shrink.deflate((head.toString() + bodies).toByteArray()))
        val rows = ByteArrayOutputStream()
        fun row(t: Int, a: Int, b: Int) { rows.write(t); for (s in intArrayOf(24, 16, 8, 0)) rows.write(a ushr s); rows.write(b shr 8); rows.write(b) }
        val at = o.size()
        val keys = plain.keys.toList()
        row(0, 0, 65535)
        for (n in 1 until 10) when {
            n in keys -> row(2, 8, keys.indexOf(n))
            n == 9 -> row(1, at, 0)
            else -> row(1, offsets[n]!!, 0)
        }
        stream(9, "<< /Type /XRef /Size 10 /W [1 4 2] /Root 1 0 R$encrypt /Filter /FlateDecode /Length LEN >>", Shrink.deflate(rows.toByteArray()))
        put("startxref\n$at\n%%EOF\n")
        return o.toByteArray()
    }

    /** The result can be read again: the page, its text and its link are all there. */
    private fun assertReadable(pdf: ByteArray) {
        val f = PdfFile(pdf)
        val pages = f.resolve(f.resolve(f.trailer.get("Root"))!!.get("Pages"))!!
        val page = f.resolve(pages.get("Kids")!!.elements.single())!!
        assertTrue(page.get("Type")!!.isName("Page"))
        assertEquals(1, page.get("Annots")!!.elements.size)
        val contents = f.objectAt(f.offsets[page.get("Contents")!!.refNumber]!!.first)
        val text = String(f.decode(contents.value, pdf.copyOfRange(contents.stream!!.first, contents.stream!!.second))!!, Charsets.ISO_8859_1)
        assertTrue(text.contains("(Hello small)"))
    }

    @Test fun pdfPicturesBecomeSmallerJpegsAndTheRestStays() {
        for (packed in listOf(false, true)) {
            val source = makePdf(packed)
            assertReadable(source)
            val seen = mutableListOf<ShrinkPicture>()
            val result = Shrink.pdf(source, ShrinkLevel.STRONG, { p, _ -> seen += p; fakeJpeg(p.width / 2, p.height / 2) })
            assertEquals(1, seen.size)
            assertEquals(PictureKind.RGB, seen[0].kind)
            assertArrayEquals(pixels(), seen[0].data)  // the PNG predictors were undone
            assertTrue(result.size < source.size / 4)
            val text = String(result, Charsets.ISO_8859_1)
            assertTrue(text.contains("/DCTDecode"))
            assertTrue(text.contains("/Width ${w / 2}"))
            assertFalse(text.contains("/Predictor"))
            assertReadable(result)
        }
    }

    @Test fun withoutPictureToolsStillCompressedWithoutLoss() {
        val result = Shrink.pdf(makePdf(false), ShrinkLevel.MEDIUM, null)
        assertFalse(String(result, Charsets.ISO_8859_1).contains("(Hello small)"))
        assertReadable(result)
    }

    @Test fun brokenCrossReferencesAreRebuilt() {
        val broken = makePdf(false)
        val text = String(broken, Charsets.ISO_8859_1)
        val at = text.lastIndexOf("startxref\n") + 10
        for (i in at until at + 3) broken[i] = '9'.code.toByte()
        assertReadable(Shrink.pdf(broken, ShrinkLevel.LIGHT, { p, _ -> fakeJpeg(p.width, p.height) }))
    }

    @Test fun protectedPdfsAreRefused() {
        for (packed in listOf(false, true)) {
            try { Shrink.pdf(makePdf(packed, encrypted = true), ShrinkLevel.MEDIUM, null); fail() } catch (e: PdfFormatException) { }
        }
    }

    @Test fun officePicturesBecomeSmallerAndTheFileStaysValid() {
        val source = ByteArrayOutputStream()
        ZipOutputStream(source).use { zip ->
            fun add(name: String, data: ByteArray) { zip.putNextEntry(ZipEntry(name)); zip.write(data); zip.closeEntry() }
            add("content.xml", "<office:document-content/>".toByteArray())
            add("mimetype", "application/vnd.oasis.opendocument.text".toByteArray())
            add("Pictures/photo.jpg", fakeJpeg(4000, 3000, padding = 50_000))
            add("Pictures/small.jpg", fakeJpeg(40, 30, padding = 100))
            add("Pictures/cmyk.jpg", fakeJpeg(4000, 3000, components = 4, padding = 50_000))
        }
        val seen = mutableListOf<ShrinkPicture>()
        val result = Shrink.office(source.toByteArray(), ShrinkLevel.MEDIUM, { p, _ -> seen += p; fakeJpeg(p.width / 2, p.height / 2) })
        assertEquals(listOf(4000), seen.map { it.width })
        val back = mutableListOf<Pair<ZipEntry, ByteArray>>()
        ZipInputStream(ByteArrayInputStream(result)).use { z -> while (true) { val e = z.nextEntry ?: break; back += e to z.readBytes() } }
        assertEquals("mimetype", back[0].first.name)
        assertEquals(ZipEntry.STORED, back[0].first.method)
        assertEquals(5, back.size)
        assertTrue(back.first { it.first.name == "Pictures/photo.jpg" }.second.size < 100)
        assertTrue(back.first { it.first.name == "Pictures/cmyk.jpg" }.second.size > 50_000)
    }

    @Test fun levelsAndNames() {
        assertEquals(ShrinkLevel.LIGHT, Shrink.levelOf(ConvertQuality.BEST))
        assertEquals(ShrinkLevel.STRONG, Shrink.levelOf(ConvertQuality.SMALL))
        assertEquals(ConvertKind.DOCUMENT, Converter.kindOf("Report.DOCX"))
        assertEquals("a (small).pdf", Converter.resultName(ConvertAction.COMPRESS, "a.pdf", ""))
        assertEquals("deck (small).pptx", Converter.resultName(ConvertAction.COMPRESS, "deck.pptx", ""))
    }
}
