package com.nexonic.downloadmanager.convert

import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.util.zip.CRC32
import java.util.zip.Deflater
import java.util.zip.DeflaterOutputStream
import java.util.zip.Inflater
import java.util.zip.ZipEntry
import java.util.zip.ZipInputStream
import java.util.zip.ZipOutputStream

// "Make smaller" for PDFs and Office files (Word, Excel, PowerPoint and OpenDocument). The pictures inside are saved again
// as smaller JPEGs (PNGs stay PNGs, only smaller in size); everything else (text, fonts, links, bookmarks, forms, tables)
// is copied byte for byte, so it stays exactly as it was. The same steps as the desktop apps (windows/Core/Shrink.cs).
// Plain Kotlin: the pictures are made by a function given to it (ImageEngine.shrinkPicture on the phone).

/** How much smaller: light keeps the most quality, strong makes the smallest file. */
enum class ShrinkLevel { LIGHT, MEDIUM, STRONG }

/** A picture inside a PDF or an Office file: JPEG or PNG bytes, or 8-bit grey or RGB pixels. */
enum class PictureKind { JPEG, PNG, GRAY, RGB }

class ShrinkPicture(val data: ByteArray, val kind: PictureKind, val width: Int, val height: Int)

class PdfFormatException(message: String) : Exception(message)

object Shrink {
    fun levelOf(q: ConvertQuality) = when (q) { ConvertQuality.BEST -> ShrinkLevel.LIGHT; ConvertQuality.SMALL -> ShrinkLevel.STRONG; else -> ShrinkLevel.MEDIUM }

    /** Longest side of a picture inside a document, in pixels. */
    fun maxSide(l: ShrinkLevel) = when (l) { ShrinkLevel.LIGHT -> 2400; ShrinkLevel.STRONG -> 1200; else -> 1700 }

    /** JPEG quality, 0-100. */
    fun jpegQuality(l: ShrinkLevel) = when (l) { ShrinkLevel.LIGHT -> 80; ShrinkLevel.STRONG -> 45; else -> 65 }

    /** Office files "Make smaller" can open: their pictures are in a ZIP. */
    val documents = setOf("docx", "xlsx", "pptx", "odt", "ods", "odp")

    // ---- Office files

    private val mediaFolders = listOf("word/media/", "ppt/media/", "xl/media/", "Pictures/")

    /**
     * The most one part of a file may unpack to. A small file can hold a "zip bomb" that unpacks to gigabytes and
     * would end the app for lack of memory; such a part is left as it is (PDF) or the file is refused (Office).
     */
    const val MAX_INFLATED = 96 * 1024 * 1024

    /** The biggest PDF or Office file that is made smaller (it is worked on in memory). */
    const val MAX_INPUT = 256L * 1024 * 1024

    /** All of a stream, or null when it holds more than [max] bytes. */
    internal fun readAtMost(input: java.io.InputStream, max: Int): ByteArray? {
        val o = ByteArrayOutputStream()
        val buf = ByteArray(64 * 1024)
        while (true) {
            val n = input.read(buf)
            if (n < 0) break
            if (o.size() + n > max) return null
            o.write(buf, 0, n)
        }
        return o.toByteArray()
    }

    /** A Word, Excel, PowerPoint or OpenDocument file with its pictures made smaller. */
    fun office(data: ByteArray, level: ShrinkLevel, pictures: ((ShrinkPicture, ShrinkLevel) -> ByteArray?)?,
               progress: (Float) -> Unit = {}, cancelled: () -> Boolean = { false }): ByteArray {
        val entries = mutableListOf<Triple<String, ByteArray, Long>>()
        ZipInputStream(ByteArrayInputStream(data)).use { zip ->
            while (true) {
                val e = zip.nextEntry ?: break
                entries += Triple(e.name, readAtMost(zip, MAX_INFLATED)
                    ?: throw ConvertException("This file can't be made smaller: a part of it unpacks to more than 96 MB"), e.time)
            }
        }
        if (entries.isEmpty()) throw ConvertException("This file can't be read: it isn't a complete Office file")
        // OpenDocument: "mimetype" first and stored, as the format asks.
        entries.sortBy { if (it.first == "mimetype") 0 else 1 }
        val out = ByteArrayOutputStream()
        ZipOutputStream(out).use { zip ->
            entries.forEachIndexed { i, (name, bytes0, time) ->
                if (cancelled()) throw kotlinx.coroutines.CancellationException()
                progress(i.toFloat() / entries.size)
                var bytes = bytes0
                val mimetype = name == "mimetype"
                if (!mimetype && pictures != null && mediaFolders.any { name.startsWith(it) }) bytes = smallerPicture(name, bytes, level, pictures) ?: bytes
                val entry = ZipEntry(name)
                entry.time = time
                if (mimetype) {
                    entry.method = ZipEntry.STORED
                    entry.size = bytes.size.toLong()
                    entry.compressedSize = bytes.size.toLong()
                    entry.crc = CRC32().apply { update(bytes) }.value
                }
                zip.putNextEntry(entry)
                zip.write(bytes)
                zip.closeEntry()
            }
        }
        progress(1f)
        return out.toByteArray()
    }

    private fun smallerPicture(name: String, bytes: ByteArray, level: ShrinkLevel, pictures: (ShrinkPicture, ShrinkLevel) -> ByteArray?): ByteArray? {
        val ext = name.substringAfterLast('.', "").lowercase()
        val made = when {
            (ext == "jpg" || ext == "jpeg") && bytes.size > 20_000 && jpegComponents(bytes) in setOf(1, 3) ->
                jpegSize(bytes)?.let { pictures(ShrinkPicture(bytes, PictureKind.JPEG, it.first, it.second), level) }
            ext == "png" && bytes.size > 20_000 -> pngSize(bytes)?.takeIf { maxOf(it.first, it.second) > maxSide(level) }
                ?.let { pictures(ShrinkPicture(bytes, PictureKind.PNG, it.first, it.second), level) }
            else -> null
        }
        return made?.takeIf { it.size < bytes.size * 0.9 }
    }

    private fun u(b: ByteArray, i: Int) = b[i].toInt() and 0xFF
    private fun bigEndian(b: ByteArray, at: Int, n: Int): Long { var v = 0L; for (i in 0 until n) v = v shl 8 or u(b, at + i).toLong(); return v }

    fun pngSize(d: ByteArray): Pair<Int, Int>? =
        if (d.size > 24 && u(d, 0) == 0x89 && d[1] == 'P'.code.toByte() && d[12] == 'I'.code.toByte() && d[13] == 'H'.code.toByte())
            bigEndian(d, 16, 4).toInt() to bigEndian(d, 20, 4).toInt() else null

    /** The number of colour components of a JPEG (from its frame header), or 0. */
    fun jpegComponents(d: ByteArray): Int = jpegFrame(d)?.takeIf { it + 9 < d.size }?.let { u(d, it + 9) } ?: 0

    fun jpegSize(d: ByteArray): Pair<Int, Int>? = jpegFrame(d)?.takeIf { it + 9 <= d.size }?.let { bigEndian(d, it + 7, 2).toInt() to bigEndian(d, it + 5, 2).toInt() }

    private fun jpegFrame(d: ByteArray): Int? {
        if (d.size < 4 || u(d, 0) != 0xFF || u(d, 1) != 0xD8) return null
        var i = 2
        while (i + 4 <= d.size) {
            if (u(d, i) != 0xFF) return null
            val m = u(d, i + 1)
            if (m == 0xFF) { i++; continue }
            if (m == 0xD8 || m == 0x01 || m in 0xD0..0xD7) { i += 2; continue }
            if (m in 0xC0..0xCF && m != 0xC4 && m != 0xC8 && m != 0xCC) return i
            i += 2 + bigEndian(d, i + 2, 2).toInt()
        }
        return null
    }

    // ---- PDFs

    /** The PDF written again: pictures as smaller JPEGs, uncompressed streams compressed, a new cross-reference stream. */
    fun pdf(data: ByteArray, level: ShrinkLevel, pictures: ((ShrinkPicture, ShrinkLevel) -> ByteArray?)?,
            progress: (Float) -> Unit = {}, cancelled: () -> Boolean = { false }): ByteArray {
        val pdf = PdfFile(data)
        val objects = sortedMapOf<Int, PdfObject>()
        val masks = HashSet<Int>()
        for ((n, e) in pdf.offsets) {
            if (e == null) continue
            val obj = try { pdf.objectAt(e.first) } catch (x: PdfFormatException) { continue }
            if (obj.number != n) continue
            objects[n] = obj
            if (obj.value.kind == Kind.DICT) for (key in listOf("SMask", "Mask")) obj.value.get(key)?.takeIf { it.kind == Kind.REF }?.let { masks += it.refNumber }
        }
        val out = ByteArrayOutputStream(data.size / 2)
        fun put(s: String) = out.write(s.toByteArray(Charsets.ISO_8859_1))
        val head = String(data, 0, minOf(8, data.size), Charsets.ISO_8859_1)
        put(if (head.startsWith("%PDF-2.") || (head.startsWith("%PDF-1.") && head.length == 8 && head[7] in '5'..'7')) head else "%PDF-1.5")
        put("\n%")
        out.write(byteArrayOf(0xE2.toByte(), 0xE3.toByte(), 0xCF.toByte(), 0xD3.toByte(), '\n'.code.toByte()))
        val written = HashMap<Int, Pair<Int, Int>>()
        var done = 0
        for ((n, obj) in objects) {
            if (cancelled()) throw kotlinx.coroutines.CancellationException()
            progress(done++.toFloat() / objects.size)
            val v = obj.value
            if (v.kind == Kind.DICT && (v.get("Type")?.isName("XRef") == true || v.get("Linearized") != null)) continue
            written[n] = out.size() to obj.generation
            put("$n ${obj.generation} obj\n")
            val span = obj.stream
            if (span != null) {
                var payload = data.copyOfRange(span.first, span.second)
                val changed = shrinkStream(pdf, n, v, payload, masks, level, pictures)
                when {
                    changed != null -> { out.write(changed.first); payload = changed.second }
                    pdf.intValue(v.get("Length")) == payload.size -> out.write(data, v.start, v.end - v.start)
                    else -> out.write(setKeys(v, mapOf("Length" to payload.size.toString().toByteArray())))
                }
                put("\nstream\n"); out.write(payload); put("\nendstream\nendobj\n")
            } else {
                out.write(data, obj.bodyStart, obj.bodyEnd - obj.bodyStart)
                put("\nendobj\n")
            }
        }
        val xref = ((written.keys + pdf.packed.keys).maxOrNull() ?: 0) + 1
        // The table has seven bytes per object number up to the highest: a hostile number would need more memory than a phone has.
        if (xref > 8_000_000 || xref < 1) throw PdfFormatException("This PDF numbers its parts past 8 million")
        val size = xref + 1
        val xrefOffset = out.size()
        val rows = ByteArray(size * 7)
        fun row(at: Int, type: Int, a: Int, g: Int) {
            rows[at] = type.toByte()
            for (k in 0 until 4) rows[at + 1 + k] = (a ushr (8 * (3 - k))).toByte()
            rows[at + 5] = (g shr 8).toByte(); rows[at + 6] = g.toByte()
        }
        for (n in 0 until size) {
            val w = written[n]
            val p = pdf.packed[n]
            when {
                n == xref -> row(n * 7, 1, xrefOffset, 0)
                w != null -> row(n * 7, 1, w.first, minOf(w.second, 65535))
                p != null && written.containsKey(p.first) -> row(n * 7, 2, p.first, p.second)
                else -> row(n * 7, 0, 0, if (n == 0) 65535 else 0)
            }
        }
        val z = deflate(rows)
        put("$xref 0 obj\n<< /Type /XRef /Size $size /W [1 4 2] /Filter /FlateDecode /Length ${z.size}")
        for (key in listOf("Root", "Info", "ID")) pdf.trailer.get(key)?.let { put(" /$key "); out.write(it.raw) }
        put(" >>\nstream\n"); out.write(z); put("\nendstream\nendobj\nstartxref\n$xrefOffset\n%%EOF\n")
        progress(1f)
        return out.toByteArray()
    }

    fun deflate(data: ByteArray): ByteArray {
        val o = ByteArrayOutputStream()
        DeflaterOutputStream(o, Deflater(Deflater.BEST_COMPRESSION)).use { it.write(data) }
        return o.toByteArray()
    }

    private fun shrinkStream(pdf: PdfFile, n: Int, d: PdfValue, payload: ByteArray, masks: Set<Int>, level: ShrinkLevel,
                             pictures: ((ShrinkPicture, ShrinkLevel) -> ByteArray?)?): Pair<ByteArray, ByteArray>? {
        if (d.kind != Kind.DICT) return null
        val filters = pdf.filters(d)
        if (d.get("Subtype")?.isName("Image") == true) {
            if (pictures == null || n in masks) return null
            if (d.get("ImageMask") != null || d.get("Decode") != null || d.get("SMaskInData") != null) return null
            if (d.get("Mask")?.kind == Kind.ARRAY) return null  // colour-key masks need the exact colours
            val w = pdf.intValue(d.get("Width")) ?: 0
            val h = pdf.intValue(d.get("Height")) ?: 0
            val bpc = pdf.intValue(d.get("BitsPerComponent"))
            if (w <= 0 || h <= 0 || w.toLong() * h < 64 * 64 || payload.size < 20_000 || filters == null) return null
            val colours = pdf.colourCount(d.get("ColorSpace"))
            val (rest, bytes) = PdfFile.unwrap(filters, payload) ?: return null
            val made: ByteArray?
            val expected: Int
            if (rest.size == 1 && (rest[0] == "DCTDecode" || rest[0] == "DCT")) {
                val comps = jpegComponents(bytes)
                if ((comps != 1 && comps != 3) || (colours != null && colours != comps)) return null
                made = pictures(ShrinkPicture(bytes, PictureKind.JPEG, w, h), level)
                expected = comps
            } else if ((rest.isEmpty() || (rest.size == 1 && (rest[0] == "FlateDecode" || rest[0] == "Fl"))) && bpc == 8 && (colours == 1 || colours == 3)) {
                var raw = pdf.decode(d, payload) ?: return null
                val need = w.toLong() * h * colours
                if (raw.size < need || need > Int.MAX_VALUE) return null
                if (raw.size > need) raw = raw.copyOf(need.toInt())
                made = pictures(ShrinkPicture(raw, if (colours == 1) PictureKind.GRAY else PictureKind.RGB, w, h), level)
                expected = colours
            } else return null
            if (made == null || made.size > payload.size * 0.9) return null
            val size = jpegSize(made) ?: return null
            val changes = LinkedHashMap<String, ByteArray>()
            if (jpegComponents(made) != expected) {
                // A grey picture saved as a colour JPEG (Android writes colour JPEGs): fine for plain grey, which becomes plain RGB.
                val cs = pdf.resolve(d.get("ColorSpace"))
                if (expected != 1 || cs?.kind != Kind.NAME || cs.text !in setOf("DeviceGray", "G", "CalGray")) return null
                changes["ColorSpace"] = "/DeviceRGB".toByteArray()
            }
            changes["Filter"] = "/DCTDecode".toByteArray()
            changes["Width"] = size.first.toString().toByteArray()
            changes["Height"] = size.second.toString().toByteArray()
            changes["BitsPerComponent"] = "8".toByteArray()
            changes["Length"] = made.size.toString().toByteArray()
            return setKeys(d, changes, setOf("DecodeParms")) to made
        }
        // Without loss: streams stored without any compression.
        if (filters == null || filters.isNotEmpty() || payload.size < 1024) return null
        val type = d.get("Type")
        if (type?.kind == Kind.NAME && type.text in setOf("Metadata", "XRef", "ObjStm")) return null
        val packed = deflate(payload)
        if (packed.size > payload.size * 0.9) return null
        return setKeys(d, mapOf("Filter" to "/FlateDecode".toByteArray(), "Length" to packed.size.toString().toByteArray())) to packed
    }

    /** A dictionary written again with some values changed (or added) and some keys removed. */
    private fun setKeys(d: PdfValue, changes: Map<String, ByteArray>, remove: Set<String> = emptySet()): ByteArray {
        val o = ByteArrayOutputStream()
        o.write("<<".toByteArray())
        val seen = HashSet<String>()
        for (item in d.items) {
            if (item.key in remove) continue
            if (changes.containsKey(item.key) && !seen.add(item.key)) continue
            o.write('\n'.code); o.write(item.keyRaw); o.write(' '.code)
            o.write(changes[item.key] ?: item.value.raw)
        }
        for ((key, raw) in changes) if (key !in seen) { o.write("\n/$key ".toByteArray()); o.write(raw) }
        o.write("\n>>".toByteArray())
        return o.toByteArray()
    }
}

internal enum class Kind { DICT, ARRAY, STRING, NAME, NUMBER, REF, KEYWORD, JUNK }

internal class Item(val key: String, val keyRaw: ByteArray, val value: PdfValue)

/** A PDF value, with where it is in its buffer (so values that don't change are written back exactly). */
internal class PdfValue(val kind: Kind, val buffer: ByteArray, val start: Int, var end: Int) {
    var text = ""
    var number = 0.0
    var refNumber = 0
    val items = mutableListOf<Item>()
    val elements = mutableListOf<PdfValue>()
    val raw: ByteArray get() = buffer.copyOfRange(start, end)
    fun get(key: String): PdfValue? = items.firstOrNull { it.key == key }?.value
    fun isName(n: String) = kind == Kind.NAME && text == n
    val isInt: Boolean get() = kind == Kind.NUMBER && number == Math.floor(number) && Math.abs(number) < Int.MAX_VALUE
}

internal class PdfObject(val number: Int, val generation: Int, val value: PdfValue, val bodyStart: Int, val bodyEnd: Int, val stream: Pair<Int, Int>?)

/** Just enough of a PDF reader for Shrink: values, objects, cross-reference data and Flate/ASCII filters. */
internal class PdfFile(private val b: ByteArray) {
    /** Object number → (offset, generation), or null for a free one. */
    val offsets = HashMap<Int, Pair<Int, Int>?>()
    /** Object number → (object stream, index). */
    val packed = HashMap<Int, Pair<Int, Int>>()
    lateinit var trailer: PdfValue
    private val objectStreams = HashMap<Int, Pair<List<Pair<Int, Int>>, ByteArray>>()

    init {
        var t: PdfValue? = try { readXref() } catch (e: RuntimeException) { offsets.clear(); packed.clear(); null } catch (e: PdfFormatException) { offsets.clear(); packed.clear(); null }
        if (t?.get("Root") == null || offsets.isEmpty()) t = rebuild()
        trailer = t
        if (trailer.get("Encrypt") != null) throw PdfFormatException("This PDF is protected with a password")
    }

    companion object {
        fun white(c: Int) = c == 0 || c == 9 || c == 10 || c == 12 || c == 13 || c == 32
        fun delim(c: Int) = c == '('.code || c == ')'.code || c == '<'.code || c == '>'.code || c == '['.code || c == ']'.code ||
            c == '{'.code || c == '}'.code || c == '/'.code || c == '%'.code

        private fun at(b: ByteArray, i: Int) = b[i].toInt() and 0xFF

        fun skip(b: ByteArray, p0: Int): Int {
            var p = p0
            while (p < b.size) {
                val c = at(b, p)
                if (white(c)) p++
                else if (c == '%'.code) { while (p < b.size && at(b, p) != 10 && at(b, p) != 13) p++ }
                else break
            }
            return p
        }

        fun regular(b: ByteArray, p0: Int): Int {
            var p = p0
            while (p < b.size && !white(at(b, p)) && !delim(at(b, p))) p++
            return p
        }

        fun starts(b: ByteArray, p: Int, s: String): Boolean {
            if (p < 0 || p + s.length > b.size) return false
            for (i in s.indices) if (b[p + i] != s[i].code.toByte()) return false
            return true
        }

        private fun isDigit(c: Int) = c in '0'.code..'9'.code

        /** One value at p ("n g R" becomes a reference); its end is where the next one starts. */
        fun parse(b: ByteArray, at0: Int, depth: Int = 0): PdfValue {
            if (depth > 200) throw PdfFormatException("This PDF can't be read: values nested too deeply")
            var p = skip(b, at0)
            if (p >= b.size) throw PdfFormatException("This PDF can't be read: it ends too early")
            val s = p
            val c = at(b, p)
            if (starts(b, p, "<<")) {
                p += 2
                val v = PdfValue(Kind.DICT, b, s, s)
                while (true) {
                    p = skip(b, p)
                    if (p >= b.size) throw PdfFormatException("This PDF can't be read: a dictionary has no end")
                    if (starts(b, p, ">>")) { p += 2; break }
                    if (at(b, p) != '/'.code) { p = parse(b, p, depth + 1).end; continue }
                    val key = parse(b, p, depth + 1)
                    p = skip(b, key.end)
                    if (starts(b, p, ">>")) { p += 2; break }
                    val value = parse(b, p, depth + 1)
                    p = value.end
                    v.items += Item(key.text, key.raw, value)
                }
                v.end = p
                return v
            }
            if (c == '['.code) {
                p++
                val v = PdfValue(Kind.ARRAY, b, s, s)
                while (true) {
                    p = skip(b, p)
                    if (p >= b.size) throw PdfFormatException("This PDF can't be read: an array has no end")
                    if (at(b, p) == ']'.code) { p++; break }
                    val e = parse(b, p, depth + 1)
                    p = e.end
                    v.elements += e
                }
                v.end = p
                return v
            }
            if (c == '('.code) {
                var level = 0
                while (p < b.size) {
                    val x = at(b, p)
                    if (x == '\\'.code) { p += 2; continue }
                    if (x == '('.code) level++ else if (x == ')'.code) { level--; if (level == 0) break }
                    p++
                }
                return PdfValue(Kind.STRING, b, s, minOf(p + 1, b.size))
            }
            if (c == '<'.code) {
                var e = p
                while (e < b.size && at(b, e) != '>'.code) e++
                if (e >= b.size) throw PdfFormatException("This PDF can't be read: a string has no end")
                return PdfValue(Kind.STRING, b, s, e + 1)
            }
            if (c == '/'.code) {
                p = regular(b, p + 1)
                val v = PdfValue(Kind.NAME, b, s, p)
                val raw = String(b, s + 1, p - s - 1, Charsets.ISO_8859_1)
                v.text = if ('#' in raw) Regex("#([0-9A-Fa-f]{2})").replace(raw) { it.groupValues[1].toInt(16).toChar().toString() } else raw
                return v
            }
            val e = regular(b, p)
            if (e == p) return PdfValue(Kind.JUNK, b, s, p + 1)
            val token = String(b, p, e - p, Charsets.ISO_8859_1)
            p = e
            val number = if (token.any { it.isDigit() } && token.all { it.isDigit() || it == '.' || it == '-' || it == '+' }) token.toDoubleOrNull() else null
            if (number != null) {
                if ('.' !in token && number >= 0 && number < Int.MAX_VALUE) {
                    val q = skip(b, p)
                    val e2 = regular(b, q)
                    if (e2 > q && (q until e2).all { isDigit(at(b, it)) }) {
                        val r = skip(b, e2)
                        if (r < b.size && at(b, r) == 'R'.code && (r + 1 >= b.size || white(at(b, r + 1)) || delim(at(b, r + 1)))) {
                            return PdfValue(Kind.REF, b, s, r + 1).also { it.refNumber = number.toInt() }
                        }
                    }
                }
                return PdfValue(Kind.NUMBER, b, s, p).also { it.number = number }
            }
            return PdfValue(Kind.KEYWORD, b, s, p).also { it.text = token }
        }

        fun unwrap(names: List<String>, data: ByteArray): Pair<List<String>, ByteArray>? {
            var i = 0
            var d = data
            while (i < names.size && names[i] in setOf("ASCII85Decode", "A85", "ASCIIHexDecode", "AHx")) {
                d = (if (names[i] == "ASCII85Decode" || names[i] == "A85") ascii85(d) else asciiHex(d)) ?: return null
                i++
            }
            return names.drop(i) to d
        }

        private fun ascii85(data: ByteArray): ByteArray? {
            val o = ByteArrayOutputStream()
            var group = 0L
            var n = 0
            var end = data.size
            for (i in 0 until data.size - 1) if (data[i] == '~'.code.toByte() && data[i + 1] == '>'.code.toByte()) { end = i; break }
            for (i in 0 until end) {
                val c = data[i].toInt() and 0xFF
                if (white(c)) continue
                if (c == 'z'.code && n == 0) { o.write(ByteArray(4)); continue }
                if (c < 33 || c > 117) return null
                group = group * 85 + (c - 33)
                if (++n == 5) {
                    if (group > 0xFFFFFFFFL) return null
                    o.write(byteArrayOf((group shr 24).toByte(), (group shr 16).toByte(), (group shr 8).toByte(), group.toByte()))
                    group = 0; n = 0
                }
            }
            if (n == 1) return null
            if (n > 0) {
                for (k in n until 5) group = group * 85 + 84
                o.write(byteArrayOf((group shr 24).toByte(), (group shr 16).toByte(), (group shr 8).toByte(), group.toByte()), 0, n - 1)
            }
            return o.toByteArray()
        }

        private fun asciiHex(data: ByteArray): ByteArray? {
            val o = ByteArrayOutputStream()
            var high = -1
            for (x in data) {
                val c = x.toInt() and 0xFF
                if (c == '>'.code) break
                if (white(c)) continue
                val v = Character.digit(c, 16)
                if (v < 0) return null
                if (high >= 0) { o.write(high shl 4 or v); high = -1 } else high = v
            }
            if (high >= 0) o.write(high shl 4)
            return o.toByteArray()
        }

        private fun inflate(data: ByteArray): ByteArray? {
            val inf = Inflater()
            val o = ByteArrayOutputStream()
            val buf = ByteArray(64 * 1024)
            try {
                inf.setInput(data)
                while (!inf.finished()) {
                    val n = inf.inflate(buf)
                    if (n == 0 && (inf.needsInput() || inf.needsDictionary())) break  // a cut-off stream keeps what it had
                    if (o.size() + n > Shrink.MAX_INFLATED) return null  // a "zip bomb": the stream is left as it is
                    o.write(buf, 0, n)
                }
            } catch (e: java.util.zip.DataFormatException) {
                if (o.size() == 0) return null
            } finally { inf.end() }
            return o.toByteArray()
        }

        /** Undoes PNG predictors (10-15). Null for TIFF predictors or bad data. */
        private fun unpredict(data: ByteArray, parms: PdfValue?): ByteArray? {
            fun p(key: String, fallback: Int) = parms?.get(key)?.takeIf { it.isInt }?.number?.toInt() ?: fallback
            val predictor = p("Predictor", 1)
            if (predictor == 1) return data
            if (predictor < 10) return null
            val colours = p("Colors", 1)
            val bpc = p("BitsPerComponent", 8)
            val columns = p("Columns", 1)
            val bpp = maxOf(1, colours * bpc / 8)
            val row = (colours * bpc * columns + 7) / 8
            if (row <= 0) return null
            val rows = data.size / (row + 1)
            val o = ByteArray(rows * row)
            var prev = ByteArray(row)
            var line = ByteArray(row)
            for (r in 0 until rows) {
                val i = r * (row + 1)
                val f = data[i].toInt()
                System.arraycopy(data, i + 1, line, 0, row)
                for (x in 0 until row) {
                    val a = if (x >= bpp) line[x - bpp].toInt() and 0xFF else 0
                    val up = prev[x].toInt() and 0xFF
                    val c = if (x >= bpp) prev[x - bpp].toInt() and 0xFF else 0
                    val add = when (f) {
                        0 -> 0
                        1 -> a
                        2 -> up
                        3 -> (a + up) shr 1
                        4 -> { val pa = Math.abs(up - c); val pb = Math.abs(a - c); val pc = Math.abs(a + up - 2 * c); if (pa <= pb && pa <= pc) a else if (pb <= pc) up else c }
                        else -> return null
                    }
                    line[x] = (line[x] + add).toByte()
                }
                System.arraycopy(line, 0, o, r * row, row)
                val t = prev; prev = line; line = t
            }
            return o
        }
    }

    private fun at(i: Int) = b[i].toInt() and 0xFF

    // ---- objects

    fun objectAt(offset: Int): PdfObject {
        if (offset < 0 || offset >= b.size) throw PdfFormatException("an object is outside the file")
        val n = parse(b, offset)
        val g = parse(b, n.end)
        val kw = parse(b, g.end)
        if (!n.isInt || !g.isInt || kw.kind != Kind.KEYWORD || kw.text != "obj") throw PdfFormatException("no object at $offset")
        val bodyStart = skip(b, kw.end)
        val value = parse(b, bodyStart)
        var bodyEnd = value.end
        val p = skip(b, value.end)
        var stream: Pair<Int, Int>? = null
        if (value.kind == Kind.DICT && starts(b, p, "stream")) {
            var start = p + 6
            if (start < b.size && at(start) == 13) start++
            if (start < b.size && at(start) == 10) start++
            val length = intValue(value.get("Length"))
            val end: Int
            if (length != null && length >= 0 && start.toLong() + length <= b.size && endstreamAt(start + length)) end = start + length
            else {
                val e = indexOf("endstream", start)
                if (e < 0) throw PdfFormatException("a stream has no end")
                var last = e
                while (last > start && (at(last - 1) == 10 || at(last - 1) == 13)) last--
                end = last
            }
            stream = start to end
            bodyEnd = end
        }
        return PdfObject(n.number.toInt(), g.number.toInt(), value, bodyStart, bodyEnd, stream)
    }

    private fun endstreamAt(p0: Int): Boolean {
        var p = p0
        while (p < b.size && white(at(p))) p++
        return starts(b, p, "endstream")
    }

    private fun indexOf(s: String, from: Int): Int {
        var i = from
        while (i + s.length <= b.size) { if (b[i] == s[0].code.toByte() && starts(b, i, s)) return i; i++ }
        return -1
    }

    fun get(number: Int): PdfValue? = try {
        if (offsets.containsKey(number)) offsets[number]?.let { objectAt(it.first).value }
        else packed[number]?.let { (stm, index) ->
            val (list, data) = objectStream(stm)
            if (index < list.size) parse(data, list[index].second) else null
        }
    } catch (e: PdfFormatException) { null } catch (e: RuntimeException) { null }

    fun resolve(v: PdfValue?): PdfValue? = if (v?.kind == Kind.REF) get(v.refNumber) else v

    fun intValue(v: PdfValue?): Int? = resolve(v)?.takeIf { it.isInt }?.number?.toInt()

    private fun objectStream(number: Int): Pair<List<Pair<Int, Int>>, ByteArray> {
        objectStreams[number]?.let { return it }
        val none = emptyList<Pair<Int, Int>>() to ByteArray(0)
        objectStreams[number] = none  // a stream that names itself ends here
        val at = offsets[number] ?: return none
        val obj = objectAt(at.first)
        val span = obj.stream ?: return none
        val data = decode(obj.value, b.copyOfRange(span.first, span.second)) ?: ByteArray(0)
        val count = intValue(obj.value.get("N")) ?: 0
        val first = intValue(obj.value.get("First")) ?: 0
        val index = mutableListOf<Pair<Int, Int>>()
        var p = 0
        for (i in 0 until count) {
            val a = try { parse(data, p) } catch (e: PdfFormatException) { break }
            val o = try { parse(data, a.end) } catch (e: PdfFormatException) { break }
            index += a.number.toInt() to first + o.number.toInt()
            p = o.end
        }
        return (index to data).also { objectStreams[number] = it }
    }

    // ---- cross-reference data

    private fun readXref(): PdfValue? {
        var at = b.size - 9
        while (at >= 0 && !starts(b, at, "startxref")) at--
        if (at < 0) throw PdfFormatException("no startxref")
        val offset = parse(b, at + 9)
        if (!offset.isInt) throw PdfFormatException("bad startxref")
        var first: PdfValue? = null
        val seen = HashSet<Int>()
        var next: Int? = offset.number.toInt()
        while (next != null && next >= 0 && next < b.size && seen.add(next)) {
            val t = readSection(next, true)
            if (first == null) first = t
            next = intValue(t.get("Prev"))
        }
        return first
    }

    private fun add(n: Int, at: Pair<Int, Int>?) { if (!offsets.containsKey(n) && !packed.containsKey(n)) offsets[n] = at }

    private fun readSection(pos: Int, hybrid: Boolean, fillFree: Boolean = false): PdfValue {
        var p = skip(b, pos)
        if (starts(b, p, "xref")) {
            p += 4
            while (true) {
                p = skip(b, p)
                if (starts(b, p, "trailer")) { p += 7; break }
                val first = parse(b, p)
                val count = parse(b, first.end)
                if (!first.isInt || !count.isInt) throw PdfFormatException("bad cross-reference table")
                p = skip(b, count.end)
                for (i in 0 until count.number.toInt()) {
                    if (p + 18 > b.size) throw PdfFormatException("bad cross-reference entry")
                    val off = String(b, p, 10, Charsets.ISO_8859_1).toIntOrNull() ?: throw PdfFormatException("bad cross-reference entry")
                    val gen = String(b, p + 11, 5, Charsets.ISO_8859_1).toIntOrNull() ?: throw PdfFormatException("bad cross-reference entry")
                    add(first.number.toInt() + i, if (at(p + 17) == 'n'.code) off to gen else null)
                    p += 20
                    if (p - 1 < b.size && at(p - 1) != 10 && at(p - 1) != 13 && at(p - 1) != 32) p--
                }
            }
            val t = parse(b, p)
            // A hybrid file: objects packed in object streams are "free" in the table and listed in this stream.
            if (hybrid) intValue(t.get("XRefStm"))?.let { try { readSection(it, false, true) } catch (e: PdfFormatException) { } catch (e: RuntimeException) { } }
            return t
        }
        val obj = objectAt(pos)
        val span = obj.stream
        if (obj.value.get("Type")?.isName("XRef") != true || span == null) throw PdfFormatException("not a cross-reference stream")
        val d = obj.value
        val data = decode(d, b.copyOfRange(span.first, span.second)) ?: throw PdfFormatException("bad cross-reference stream")
        val w = resolve(d.get("W"))?.elements?.map { it.number.toInt() } ?: emptyList()
        if (w.size != 3 || w.any { it < 0 || it > 8 }) throw PdfFormatException("bad /W")
        val size = intValue(d.get("Size")) ?: 0
        val idx = resolve(d.get("Index"))?.elements?.map { it.number.toInt() } ?: listOf(0, size)
        val step = w.sum()
        var r = 0
        fun field(at: Int, len: Int): Long { var v = 0L; for (k in 0 until len) v = v shl 8 or (data[at + k].toLong() and 0xFF); return v }
        var k = 0
        while (k + 1 < idx.size) {
            var n = idx[k]
            while (n < idx[k] + idx[k + 1] && r + step <= data.size) {
                val type = if (w[0] == 0) 1L else field(r, w[0])
                val f1 = field(r + w[0], w[1])
                val f2 = field(r + w[0] + w[1], w[2])
                val skipIt = packed.containsKey(n) || (offsets.containsKey(n) && (offsets[n] != null || !fillFree || type == 0L))
                if (!skipIt) when (type) {
                    1L -> offsets[n] = f1.toInt() to f2.toInt()
                    2L -> { offsets.remove(n); packed[n] = f1.toInt() to f2.toInt() }
                    else -> offsets[n] = null
                }
                n++; r += step
            }
            k += 2
        }
        return d
    }

    /** Damaged cross-reference data: every "n g obj" in the file (the last of each number wins). */
    private fun rebuild(): PdfValue {
        offsets.clear(); packed.clear(); objectStreams.clear()
        var t: PdfValue? = null
        val text = String(b, Charsets.ISO_8859_1)
        for (m in Regex("""(?<![0-9])(\d+)[ \t\r\n]+(\d+)[ \t\r\n]+obj\b""").findAll(text)) {
            val n = m.groupValues[1].toIntOrNull() ?: continue
            val g = m.groupValues[2].toIntOrNull() ?: continue
            offsets[n] = m.range.first to g
        }
        var i = text.indexOf("trailer")
        while (i >= 0) {
            try { val v = parse(b, i + 7); if (v.kind == Kind.DICT && v.get("Root") != null) t = v } catch (e: PdfFormatException) { }
            i = text.indexOf("trailer", i + 7)
        }
        for ((n, e) in offsets.toList()) {
            if (e == null) continue
            val obj = try { objectAt(e.first) } catch (x: PdfFormatException) { continue }
            val type = obj.value.get("Type")
            if (type?.isName("XRef") == true && obj.value.get("Root") != null) t = obj.value
            if (type?.isName("ObjStm") == true) {
                val (list, _) = try { objectStream(n) } catch (x: PdfFormatException) { continue }
                list.forEachIndexed { k, item -> packed.putIfAbsent(item.first, n to k) }
            }
        }
        if (t == null) {
            for (n in offsets.keys.sorted()) {
                val v = get(n)
                if (v?.kind == Kind.DICT && v.get("Type")?.isName("Catalog") == true) { t = parse("<< /Root $n 0 R >>".toByteArray(), 0); break }
            }
        }
        return t ?: throw PdfFormatException("This PDF can't be read: it has no document catalogue")
    }

    // ---- filters

    /** The stream's filter names (empty when none), or null when they can't be read. */
    fun filters(d: PdfValue): List<String>? {
        val f = resolve(d.get("Filter")) ?: return emptyList()
        if (f.kind == Kind.NAME) return listOf(f.text)
        if (f.kind == Kind.ARRAY && f.elements.all { it.kind == Kind.NAME }) return f.elements.map { it.text }
        return null
    }

    /** The stream's data with its filters undone (only Flate, PNG predictors and the ASCII ones), or null. */
    fun decode(d: PdfValue, data: ByteArray): ByteArray? {
        val names = filters(d) ?: return null
        val (rest, bytes) = unwrap(names, data) ?: return null
        if (rest.isEmpty()) return bytes
        if (rest.size != 1 || (rest[0] != "FlateDecode" && rest[0] != "Fl")) return null
        var parms = resolve(d.get("DecodeParms"))
        if (parms?.kind == Kind.ARRAY) parms = parms.elements.lastOrNull()?.let { resolve(it) }
        val raw = inflate(bytes) ?: return null
        return unpredict(raw, parms)
    }

    /** How many colour components a colour space has, when it's plain grey or RGB (directly or as ICC). */
    fun colourCount(v: PdfValue?): Int? {
        val cs = resolve(v) ?: return null
        if (cs.kind == Kind.NAME) return when (cs.text) { "DeviceRGB", "RGB", "CalRGB" -> 3; "DeviceGray", "G", "CalGray" -> 1; else -> null }
        if (cs.kind == Kind.ARRAY && cs.elements.firstOrNull()?.kind == Kind.NAME) {
            return when (cs.elements[0].text) {
                "CalRGB" -> 3
                "CalGray" -> 1
                "ICCBased" -> {
                    val ref = cs.elements.getOrNull(1)?.takeIf { it.kind == Kind.REF } ?: return null
                    val at = offsets[ref.refNumber] ?: return null
                    try { intValue(objectAt(at.first).value.get("N"))?.takeIf { it == 1 || it == 3 } } catch (e: PdfFormatException) { null }
                }
                else -> null
            }
        }
        return null
    }
}
