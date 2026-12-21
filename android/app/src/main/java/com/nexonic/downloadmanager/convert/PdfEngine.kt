package com.nexonic.downloadmanager.convert

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Color
import android.graphics.pdf.PdfRenderer
import android.os.Handler
import android.os.Looper
import android.os.ParcelFileDescriptor
import com.nexonic.downloadmanager.core.FileNames
import com.tom_roush.pdfbox.android.PDFBoxResourceLoader
import com.tom_roush.pdfbox.io.MemoryUsageSetting
import com.tom_roush.pdfbox.multipdf.PDFMergerUtility
import com.tom_roush.pdfbox.pdmodel.PDDocument
import com.tom_roush.pdfbox.pdmodel.PDPage
import com.tom_roush.pdfbox.pdmodel.PDPageContentStream
import com.tom_roush.pdfbox.pdmodel.common.PDRectangle
import com.tom_roush.pdfbox.pdmodel.font.PDFont
import com.tom_roush.pdfbox.pdmodel.font.PDType0Font
import com.tom_roush.pdfbox.pdmodel.font.PDType1Font
import com.tom_roush.pdfbox.text.PDFTextStripper
import com.tom_roush.pdfbox.text.TextPosition
import java.io.File
import java.io.FileOutputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/**
 * PDFs with PdfBox (Apache-2.0): merge, split, keep some pages, the text as plain text or a Word document, tables as an
 * Excel sheet; and each page as a picture with Android's own PDF renderer.
 */
object PdfEngine {
    private fun progress(job: ConverterJob, p: Float) = Handler(Looper.getMainLooper()).post { job.report(p) }

    private fun open(file: File, name: String): PDDocument =
        try { PDDocument.load(file) } catch (e: Exception) {
            throw ConvertException("$name can't be read as a PDF" + (if (e.message?.contains("password", true) == true) " (it is locked with a password)" else ""))
        }

    fun run(context: Context, action: ConvertAction, files: List<File>, o: ConvertOptions, work: File, name: String, job: ConverterJob): List<File> {
        PDFBoxResourceLoader.init(context.applicationContext)
        val names = job.inputs.map { it.name }
        val stem = FileNames.sanitize(names.first().substringBeforeLast('.'))
        return when (action) {
            ConvertAction.PDF_MERGE -> {
                if (files.size < 2) throw ConvertException("Choose at least two PDFs to merge")
                val out = File(work, "result.pdf")
                val m = PDFMergerUtility()
                files.forEach { m.addSource(it) }
                m.destinationFileName = out.absolutePath
                try { m.mergeDocuments(MemoryUsageSetting.setupTempFileOnly()) } catch (e: Exception) { throw ConvertException("The PDFs could not be merged: ${e.message}") }
                listOf(out)
            }
            ConvertAction.PDF_SPLIT -> open(files[0], names[0]).use { doc ->
                val groups = Converter.parseRanges(o.pages, o.splitEvery, doc.numberOfPages)
                if (doc.numberOfPages < 2 && groups.size < 2) throw ConvertException("This PDF has only one page")
                groups.mapIndexed { i, g ->
                    if (job.cancelled) throw kotlinx.coroutines.CancellationException()
                    val consecutive = g.zipWithNext().all { (a, b) -> b == a + 1 }
                    val f = File(work, when {
                        g.size == 1 -> "$stem - page ${g[0]}.pdf"
                        consecutive -> "$stem - pages ${g.first()}-${g.last()}.pdf"
                        else -> "$stem - part ${i + 1}.pdf"
                    })
                    PDDocument().use { one -> g.forEach { one.importPage(doc.getPage(it - 1)) }; one.save(f) }
                    progress(job, (i + 1f) / groups.size)
                    f
                }
            }
            ConvertAction.PDF_DELETE -> open(files[0], names[0]).use { doc ->
                if (o.pages.isNullOrBlank()) throw ConvertException("Type which pages to delete, like 2, 5-7")
                val gone = Converter.parsePages(o.pages, doc.numberOfPages).toSet()
                if (gone.size >= doc.numberOfPages) throw ConvertException("That would delete every page")
                val out = File(work, "result.pdf")
                PDDocument().use { kept -> (1..doc.numberOfPages).filter { it !in gone }.forEach { kept.importPage(doc.getPage(it - 1)) }; kept.save(out) }
                listOf(out)
            }
            ConvertAction.PDF_INSERT -> {
                if (files.size < 2) throw ConvertException("Add the PDF first, then the files to put into it")
                if (Converter.kindOf(names[0]) != ConvertKind.PDF) throw ConvertException("The first file must be the PDF the pages go into")
                val parts = files.drop(1).mapIndexed { i, f -> asPdf(context, f, names[i + 1], File(work, "part$i").apply { mkdirs() }, job) }
                val out = File(work, "result.pdf")
                val opened = mutableListOf<PDDocument>()
                try {
                    val main = open(files[0], names[0]).also { opened += it }
                    val count = main.numberOfPages
                    if (o.insertAfter !in 0..count) throw ConvertException("Page ${o.insertAfter}: this PDF has $count pages (0 puts them before the first page)")
                    PDDocument().use { result ->
                        for (n in 0 until o.insertAfter) result.importPage(main.getPage(n))
                        parts.forEachIndexed { i, f -> open(f, names[i + 1]).also { opened += it }.let { d -> for (n in 0 until d.numberOfPages) result.importPage(d.getPage(n)) } }
                        for (n in o.insertAfter until count) result.importPage(main.getPage(n))
                        result.save(out)
                    }
                } finally { opened.forEach { runCatching { it.close() } } }
                listOf(out)
            }
            ConvertAction.COMBINE -> {
                if (files.size < 2) throw ConvertException("Add at least two files to combine")
                val parts = files.mapIndexed { i, f ->
                    if (job.cancelled) throw kotlinx.coroutines.CancellationException()
                    asPdf(context, f, names[i], File(work, "part$i").apply { mkdirs() }, job).also { progress(job, (i + 1f) / files.size * 0.85f) }
                }
                val pdf = File(work, "combined.pdf")
                val m = PDFMergerUtility()
                parts.forEach { m.addSource(it) }
                m.destinationFileName = pdf.absolutePath
                try { m.mergeDocuments(MemoryUsageSetting.setupTempFileOnly()) } catch (e: Exception) { throw ConvertException("The files could not be combined: ${e.message}") }
                // Word: the text, page by page (phones have no Office engine to keep the layout).
                if (o.format == "docx") run(context, ConvertAction.PDF_TO_WORD, listOf(pdf), o, File(work, "word").apply { mkdirs() }, name, job)
                else listOf(pdf)
            }
            ConvertAction.TEXT_TO_PDF -> listOf(textToPdf(files[0], File(work, "result.pdf")))
            ConvertAction.PDF_PAGES -> open(files[0], names[0]).use { doc ->
                val wanted = Converter.parsePages(o.pages, doc.numberOfPages)
                val out = File(work, "result.pdf")
                PDDocument().use { picked -> wanted.forEach { picked.importPage(doc.getPage(it - 1)) }; picked.save(out) }
                listOf(out)
            }
            ConvertAction.PDF_TO_TEXT -> open(files[0], names[0]).use { doc ->
                val text = pages(doc, job).joinToString("\n\n")
                if (text.isBlank()) throw ConvertException("This PDF has no text (it may be scanned pictures)")
                listOf(File(work, "result.txt").apply { writeText(text) })
            }
            ConvertAction.PDF_TO_WORD -> open(files[0], names[0]).use { doc ->
                val pages = pages(doc, job)
                if (pages.all { it.isBlank() }) throw ConvertException("This PDF has no text (it may be scanned pictures)")
                val body = StringBuilder()
                pages.forEachIndexed { i, page ->
                    if (i > 0) body.append("<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>")
                    page.lines().forEach { line ->
                        val t = line.trim()
                        body.append(if (t.isEmpty()) "<w:p/>" else "<w:p><w:r><w:t xml:space=\"preserve\">${xml(t)}</w:t></w:r></w:p>")
                    }
                }
                val out = File(work, "result.docx")
                zip(out, listOf(
                    "[Content_Types].xml" to """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>""",
                    "_rels/.rels" to """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>""",
                    "word/document.xml" to """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body>$body<w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1134" w:right="1134" w:bottom="1134" w:left="1134" w:header="709" w:footer="709" w:gutter="0"/></w:sectPr></w:body></w:document>""",
                ))
                listOf(out)
            }
            ConvertAction.PDF_TO_EXCEL -> open(files[0], names[0]).use { doc ->
                var sheets = (1..doc.numberOfPages).map { n ->
                    if (job.cancelled) throw kotlinx.coroutines.CancellationException()
                    val words = mutableListOf<Word>()
                    val stripper = object : PDFTextStripper() {
                        override fun writeString(text: String, textPositions: MutableList<TextPosition>) {
                            // Each run of letters is a word with its box (y grows downwards here).
                            var current: Word? = null
                            for (p in textPositions) {
                                val ch = p.unicode ?: continue
                                if (ch.isBlank()) { current?.let { words += it }; current = null; continue }
                                val c = current
                                if (c == null) current = Word(ch, p.xDirAdj, p.xDirAdj + p.widthDirAdj, p.yDirAdj - p.heightDir, p.yDirAdj)
                                else { c.text += ch; c.right = maxOf(c.right, p.xDirAdj + p.widthDirAdj); c.top = minOf(c.top, p.yDirAdj - p.heightDir); c.bottom = maxOf(c.bottom, p.yDirAdj) }
                            }
                            current?.let { words += it }
                        }
                    }
                    stripper.sortByPosition = true
                    stripper.startPage = n; stripper.endPage = n
                    stripper.getText(doc)
                    progress(job, n.toFloat() / doc.numberOfPages)
                    rows(words)
                }
                if (sheets.all { it.isEmpty() }) throw ConvertException("This PDF has no text (it may be scanned pictures)")
                if (sheets.size > 200) sheets = listOf(sheets.flatMap { it + listOf(emptyList()) })
                val out = File(work, "result.xlsx")
                val entries = mutableListOf(
                    "[Content_Types].xml" to """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""" +
                        sheets.indices.joinToString("") { """<Override PartName="/xl/worksheets/sheet${it + 1}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""" } + "</Types>",
                    "_rels/.rels" to """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/></Relationships>""",
                    "xl/workbook.xml" to """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets>""" +
                        sheets.indices.joinToString("") { """<sheet name="${if (sheets.size == 1) "Pages" else "Page ${it + 1}"}" sheetId="${it + 1}" r:id="rId${it + 1}"/>""" } + "</sheets></workbook>",
                    "xl/_rels/workbook.xml.rels" to """<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""" +
                        sheets.indices.joinToString("") { """<Relationship Id="rId${it + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet${it + 1}.xml"/>""" } + "</Relationships>",
                )
                sheets.forEachIndexed { i, sheet ->
                    val x = StringBuilder("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?><worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""")
                    sheet.forEachIndexed { r, row ->
                        x.append("<row r=\"${r + 1}\">")
                        row.forEachIndexed { c, v ->
                            if (v.isEmpty()) return@forEachIndexed
                            val at = column(c) + (r + 1)
                            val d = v.toDoubleOrNull()
                            if (d != null && d.isFinite() && !(v.length > 1 && v[0] == '0' && v[1] != '.')) x.append("<c r=\"$at\"><v>$v</v></c>")
                            else x.append("<c r=\"$at\" t=\"inlineStr\"><is><t xml:space=\"preserve\">${xml(v)}</t></is></c>")
                        }
                        x.append("</row>")
                    }
                    entries += "xl/worksheets/sheet${i + 1}.xml" to x.append("</sheetData></worksheet>").toString()
                }
                zip(out, entries)
                listOf(out)
            }
            ConvertAction.PDF_PAGES_AS_PICTURES -> {
                val made = mutableListOf<File>()
                ParcelFileDescriptor.open(files[0], ParcelFileDescriptor.MODE_READ_ONLY).use { fd ->
                    PdfRenderer(fd).use { renderer ->
                        for (i in 0 until renderer.pageCount) {
                            if (job.cancelled) throw kotlinx.coroutines.CancellationException()
                            renderer.openPage(i).use { page ->
                                val scale = minOf(2f, 3000f / maxOf(page.width, page.height))  // up to 144 dots per inch
                                val b = Bitmap.createBitmap((page.width * scale).toInt().coerceAtLeast(1), (page.height * scale).toInt().coerceAtLeast(1), Bitmap.Config.ARGB_8888)
                                b.eraseColor(Color.WHITE)
                                page.render(b, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY)
                                val f = File(work, "$stem - page ${i + 1}.png")
                                FileOutputStream(f).use { b.compress(Bitmap.CompressFormat.PNG, 100, it) }
                                b.recycle()
                                made += f
                            }
                            progress(job, (i + 1f) / renderer.pageCount)
                        }
                    }
                }
                made
            }
            else -> throw ConvertException("Not a PDF task")
        }
    }

    /** A file as a PDF: a PDF as it is, a picture on its own page, text on A4 pages. */
    private fun asPdf(context: Context, file: File, name: String, work: File, job: ConverterJob): File = when (Converter.kindOf(name)) {
        ConvertKind.PDF -> file
        ConvertKind.IMAGE -> ImageEngine.toPdf(context, listOf(file), listOf(ConvertInput(android.net.Uri.fromFile(file), name)), work, name, ConverterJob(emptyList(), ConvertAction.IMAGES_TO_PDF, ConvertOptions())).single()
        ConvertKind.TEXT -> textToPdf(file, File(work, "text.pdf"))
        else -> throw ConvertException("$name can't be put into a PDF here (PDFs, pictures and text can; Word, Excel and PowerPoint need a computer)")
    }

    /** A text file on A4 pages in the phone's own font (most languages show), long lines wrapped. */
    fun textToPdf(input: File, out: File): File {
        val text = input.readText().replace("\r\n", "\n").replace('\r', '\n').replace("\t", "    ")
        PDDocument().use { doc ->
            val system = listOf("/system/fonts/NotoSans-Regular.ttf", "/system/fonts/Roboto-Regular.ttf", "/system/fonts/DroidSans.ttf").map(::File).firstOrNull { it.exists() }
            val font: PDFont = system?.let { runCatching { PDType0Font.load(doc, it) }.getOrNull() } ?: PDType1Font.HELVETICA
            val size = 11f; val leading = 15f; val margin = 56f
            val box = PDRectangle.A4
            val room = box.width - 2 * margin
            fun safe(s: String): String = try { font.getStringWidth(s); s } catch (e: Exception) { s.map { c -> if (runCatching { font.getStringWidth(c.toString()) }.isSuccess) c else '?' }.joinToString("") }
            fun width(s: String) = font.getStringWidth(s) / 1000f * size
            val lines = mutableListOf<String>()
            for (raw in text.split('\n')) {
                var line = safe(raw.trimEnd())
                while (line.isNotEmpty() && width(line) > room) {
                    var lo = 1; var hi = line.length
                    while (lo < hi) { val mid = (lo + hi + 1) / 2; if (width(line.substring(0, mid)) <= room) lo = mid else hi = mid - 1 }
                    var cut = line.lastIndexOf(' ', lo - 1)
                    if (cut <= 0) cut = lo
                    lines += line.substring(0, cut).trimEnd()
                    line = line.substring(cut).trimStart()
                }
                lines += line
            }
            val perPage = ((box.height - 2 * margin) / leading).toInt().coerceAtLeast(1)
            lines.chunked(perPage).ifEmpty { listOf(listOf("")) }.forEach { chunk ->
                val page = PDPage(box)
                doc.addPage(page)
                PDPageContentStream(doc, page).use { cs ->
                    cs.beginText()
                    cs.setFont(font, size)
                    cs.setLeading(leading)
                    cs.newLineAtOffset(margin, box.height - margin - size)
                    chunk.forEach { l -> if (l.isNotEmpty()) cs.showText(l); cs.newLine() }
                    cs.endText()
                }
            }
            doc.save(out)
        }
        return out
    }

    private fun pages(doc: PDDocument, job: ConverterJob): List<String> = (1..doc.numberOfPages).map { n ->
        if (job.cancelled) throw kotlinx.coroutines.CancellationException()
        val s = PDFTextStripper().apply { sortByPosition = true; startPage = n; endPage = n }
        progress(job, n.toFloat() / doc.numberOfPages)
        s.getText(doc).trimEnd()
    }

    class Word(var text: String, var left: Float, var right: Float, var top: Float, var bottom: Float)

    /** Words in rows and columns: one line is a row; a gap wider than about two letters starts a new cell. */
    fun rows(words: List<Word>): List<List<String>> {
        val lines = mutableListOf<MutableList<Word>>()
        for (w in words.sortedBy { (it.top + it.bottom) / 2 }) {
            val h = (w.bottom - w.top).coerceAtLeast(1f)
            val mid = (w.top + w.bottom) / 2
            val line = lines.lastOrNull()
            if (line != null && kotlin.math.abs(line.map { (it.top + it.bottom) / 2 }.average() - mid) < h * 0.5) line += w else lines += mutableListOf(w)
        }
        return lines.map { line ->
            val cells = mutableListOf<String>(); val cell = StringBuilder(); var right: Float? = null
            for (w in line.sortedBy { it.left }) {
                val letter = ((w.right - w.left) / w.text.length.coerceAtLeast(1)).coerceAtLeast(1f)
                val r = right
                if (r != null && w.left - r > letter * 2.2f) { cells += cell.toString(); cell.clear() }
                if (cell.isNotEmpty()) cell.append(' ')
                cell.append(w.text)
                right = w.right
            }
            cells += cell.toString()
            cells
        }
    }

    private fun column(i: Int): String { var n = i + 1; val s = StringBuilder(); while (n > 0) { s.insert(0, ('A' + (n - 1) % 26)); n = (n - 1) / 26 }; return s.toString() }

    private fun xml(s: String): String = buildString {
        for (c in s) when {
            c == '&' -> append("&amp;"); c == '<' -> append("&lt;"); c == '>' -> append("&gt;"); c == '"' -> append("&quot;"); c == '\'' -> append("&apos;")
            c == '\t' || c >= ' ' -> append(c)
        }
    }

    private fun zip(out: File, entries: List<Pair<String, String>>) {
        ZipOutputStream(FileOutputStream(out)).use { z ->
            for ((name, text) in entries) { z.putNextEntry(ZipEntry(name)); z.write(text.toByteArray(Charsets.UTF_8)); z.closeEntry() }
        }
    }
}
