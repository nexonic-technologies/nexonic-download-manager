package com.nexonic.downloadmanager.core

import java.net.URI
import java.net.URL
import java.net.URLDecoder
import java.util.Locale

/** One byte range of a download. `end` is inclusive; -1 means "to the end of an unknown size". */
data class Segment(val id: Int, val start: Long, var end: Long, var written: Long = 0) {
    val length: Long get() = if (end < 0) -1 else end - start + 1
    val remaining: Long get() = if (end < 0) Long.MAX_VALUE else length - written
    val isComplete: Boolean get() = end >= 0 && written >= length
}

/** Same rules as the desktop apps (mac/Sources/NexonicCore/SegmentPlanner.swift). */
object SegmentPlanner {
    const val MIN_SEGMENT: Long = 512 * 1024
    const val MIN_SPLIT: Long = 1L shl 20
    const val MAX_CONNECTIONS = 256

    /** Equal segments of at least 512 KB, between 1 and 256 of them. */
    fun plan(size: Long?, connections: Int): List<Segment> {
        if (size == null || size <= 0) return listOf(Segment(0, 0, -1))
        val byMin = maxOf(1L, size / MIN_SEGMENT).coerceAtMost(Int.MAX_VALUE.toLong()).toInt()
        val n = maxOf(1, minOf(connections, MAX_CONNECTIONS, byMin))
        val base = size / n
        var start = 0L
        return (0 until n).map { i ->
            val end = if (i == n - 1) size - 1 else start + base - 1
            Segment(i, start, end).also { start = end + 1 }
        }
    }

    /** The unfinished segment with the most bytes left, split in half: (index, its new end, the new segment). */
    fun splitLargest(segments: List<Segment>, nextId: Int): Triple<Int, Long, Segment>? {
        var best = -1
        var bestLeft = 0L
        segments.forEachIndexed { i, s ->
            if (s.end >= 0 && !s.isComplete && s.remaining > bestLeft) { best = i; bestLeft = s.remaining }
        }
        if (best < 0 || bestLeft < MIN_SPLIT) return null
        val s = segments[best]
        val mid = s.start + s.written + bestLeft / 2
        return Triple(best, mid - 1, Segment(nextId, mid, s.end))
    }
}

object FileNames {
    /** `filename*=UTF-8''…` wins over `filename="…"`. */
    fun fromContentDisposition(header: String?): String? {
        if (header.isNullOrBlank()) return null
        val parts = dispositionParts(header)
        // filename*=charset'language'percent-encoded (RFC 5987)
        for ((name, value) in parts) if (name.lowercase(Locale.ROOT) == "filename*") {
            val pieces = value.split("'", limit = 3)
            val charset = if (pieces.size == 3) pieces[0].trim() else "UTF-8"
            val encoded = if (pieces.size == 3) pieces[2] else value
            val decoded = unescape(encoded, latin1 = charset.equals("ISO-8859-1", ignoreCase = true))
            if (decoded.isNotEmpty()) return sanitize(decoded)
        }
        for ((name, value) in parts) if (name.lowercase(Locale.ROOT) == "filename") {
            val v = value.trim()
            if (v.isNotEmpty()) return sanitize(repair(v))
        }
        return null
    }

    private val encodedWord = Regex("""=\?([^?\s]+)\?([BbQq])\?([^?\s]*)\?=""")
    private val percent = Regex("%[0-9A-Fa-f]{2}")

    /** Bytes as UTF-8, or null when they are not valid UTF-8. */
    private fun strictUtf8(bytes: ByteArray): String? = runCatching {
        Charsets.UTF_8.newDecoder()
            .onMalformedInput(java.nio.charset.CodingErrorAction.REPORT)
            .onUnmappableCharacter(java.nio.charset.CodingErrorAction.REPORT)
            .decode(java.nio.ByteBuffer.wrap(bytes)).toString()
    }.getOrNull()

    /**
     * A plain filename="…" as servers really send it: MIME encoded words ("=?UTF-8?B?…?="), UTF-8 bytes that arrived
     * read as Latin-1 ("Ã©" for "é"), or %-escapes ("%D8%A7"). Each is undone only when the result is valid text.
     */
    internal fun repair(value: String): String {
        var v = encodedWord.replace(value) { m ->
            runCatching {
                val cs = java.nio.charset.Charset.forName(m.groupValues[1])
                val text = m.groupValues[3]
                if (m.groupValues[2].equals("B", ignoreCase = true)) String(java.util.Base64.getDecoder().decode(text), cs)
                else String(unescape(text.replace('_', ' ').replace('=', '%'), latin1 = true).toByteArray(Charsets.ISO_8859_1), cs)
            }.getOrDefault(m.value)
        }
        if (v.any { it.code >= 0x80 } && v.all { it.code <= 0xFF }) strictUtf8(v.toByteArray(Charsets.ISO_8859_1))?.let { v = it }
        if (percent.containsMatchIn(v)) strictUtf8(unescape(v, latin1 = true).toByteArray(Charsets.ISO_8859_1))?.let { v = it }
        return v
    }

    /** The header's name=value parameters, split at ';' outside quoted text (a quoted name may hold ';'). */
    internal fun dispositionParts(header: String): List<Pair<String, String>> {
        val list = mutableListOf<Pair<String, String>>()
        var i = 0
        while (i < header.length) {
            val eq = header.indexOf('=', i)
            if (eq < 0) break
            val semi = header.indexOf(';', i)
            if (semi in 0 until eq) { i = semi + 1; continue } // "attachment" and the like
            val name = header.substring(i, eq).trim()
            i = eq + 1
            while (i < header.length && header[i] == ' ') i++
            val value = StringBuilder()
            if (i < header.length && header[i] == '"') {
                i++
                while (i < header.length && header[i] != '"') {
                    if (header[i] == '\\' && i + 1 < header.length) i++
                    value.append(header[i])
                    i++
                }
                val next = header.indexOf(';', i)
                i = if (next < 0) header.length else next + 1
            } else {
                val next = header.indexOf(';', i)
                value.append(header.substring(i, if (next < 0) header.length else next).trim())
                i = if (next < 0) header.length else next + 1
            }
            list += name to value.toString()
        }
        return list
    }

    /** %-decoding as UTF-8 (or ISO-8859-1); a broken %-escape stays as it is ("+" stays "+"). */
    internal fun unescape(s: String, latin1: Boolean): String {
        val out = java.io.ByteArrayOutputStream()
        val bytes = s.toByteArray(Charsets.UTF_8)
        var i = 0
        while (i < bytes.size) {
            val hi = if (bytes[i] == '%'.code.toByte() && i + 2 < bytes.size) Character.digit(bytes[i + 1].toInt(), 16) else -1
            val lo = if (hi >= 0) Character.digit(bytes[i + 2].toInt(), 16) else -1
            if (hi >= 0 && lo >= 0) {
                out.write(hi * 16 + lo)
                i += 3
            } else {
                out.write(bytes[i].toInt())
                i++
            }
        }
        return String(out.toByteArray(), if (latin1) Charsets.ISO_8859_1 else Charsets.UTF_8)
    }

    fun fromUrl(url: String): String {
        val uri = runCatching { URI(url) }.getOrNull()
        val path = uri?.rawPath.orEmpty()
        val last = path.substringAfterLast('/')
        val decoded = runCatching { URLDecoder.decode(last.replace("+", "%2B"), "UTF-8") }.getOrDefault(last)
        return sanitize(if (decoded.isEmpty()) uri?.host ?: "download" else decoded)
    }

    /**
     * Characters that reverse how the rest of a name is shown: "invoice\u202Efdp.exe" looks like "invoiceexe.pdf".
     * Browsers remove them from downloaded names for that reason.
     */
    fun isDirectionMark(ch: Char): Boolean =
        ch == '\u061C' || ch == '\u200E' || ch == '\u200F' || ch in '\u202A'..'\u202E' || ch in '\u2066'..'\u2069'

    /** No path separators, control or direction characters, or leading dots; at most 200 characters. */
    fun sanitize(name: String): String {
        val sb = StringBuilder()
        for (ch in name) sb.append(if (ch == '/' || ch == '\\' || ch == ':' || ch.isISOControl() || isDirectionMark(ch) || ch in "<>|?*\"") '_' else ch)
        var cleaned = sb.toString().trim()
        while (cleaned.startsWith(".")) cleaned = cleaned.substring(1)
        if (cleaned.isEmpty()) cleaned = "download"
        return shorten(cleaned, MAX_NAME_BYTES)
    }

    /** File systems allow 255 bytes per name (UTF-8); room is left for " (12)" and ".part". */
    const val MAX_NAME_BYTES = 200

    /** Cuts a name to at most [maxBytes] UTF-8 bytes, keeping a short extension and whole characters. */
    fun shorten(name: String, maxBytes: Int): String {
        if (name.toByteArray(Charsets.UTF_8).size <= maxBytes) return name
        val dot = name.lastIndexOf('.')
        var ext = if (dot > 0 && dot < name.length - 1) name.substring(dot + 1) else ""
        if (ext.length > 15 || ext.toByteArray(Charsets.UTF_8).size > maxBytes / 2) ext = ""
        val stem = if (ext.isEmpty()) name else name.substring(0, name.length - ext.length - 1)
        val room = maxBytes - (if (ext.isEmpty()) 0 else ext.toByteArray(Charsets.UTF_8).size + 1)
        val sb = StringBuilder()
        var used = 0
        var i = 0
        while (i < stem.length) {
            val cp = stem.codePointAt(i)
            val bytes = String(Character.toChars(cp)).toByteArray(Charsets.UTF_8).size
            if (used + bytes > room) break
            sb.appendCodePoint(cp)
            used += bytes
            i += Character.charCount(cp)
        }
        val cut = sb.toString().trimEnd('.', ' ').ifEmpty { "download" }
        return if (ext.isEmpty()) cut else "$cut.$ext"
    }

    fun extensionOf(name: String): String {
        val base = name.substringBefore('?').substringBefore('#').substringAfterLast('/').substringAfterLast('\\')
        val dot = base.lastIndexOf('.')
        return if (dot > 0 && dot < base.length - 1) base.substring(dot + 1).lowercase(Locale.ROOT) else ""
    }

    /** "file.zip" → "file (1).zip" … until `exists` says the name is free. */
    fun unique(name: String, exists: (String) -> Boolean): String {
        if (!exists(name)) return name
        val ext = extensionOf(name)
        val stem = if (ext.isEmpty()) name else name.dropLast(ext.length + 1)
        var n = 1
        while (true) {
            val candidate = if (ext.isEmpty()) "$stem ($n)" else "$stem ($n).$ext"
            if (!exists(candidate)) return candidate
            n++
        }
    }
}

enum class FileCategory(val label: String) {
    COMPRESSED("Compressed"), DOCUMENTS("Documents"), MUSIC("Music"), VIDEO("Video"),
    PROGRAMS("Programs"), IMAGES("Images"), OTHER("General"), MODELS("Models");

    /** Subfolder for the type; files of no particular type stay in the main folder. */
    val folder: String? get() = if (this == OTHER) null else label

    companion object {
        private val map = mapOf(
            COMPRESSED to setOf("zip", "rar", "7z", "gz", "tgz", "bz2", "xz", "tar", "zst", "zipx", "lz", "lzma", "lz4", "z", "cab", "arj", "tbz", "tbz2", "txz", "tzst", "br", "cpio", "sit", "sitx", "ace"),
            DOCUMENTS to setOf("pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "rtf", "epub", "csv", "odt", "ods", "odp", "md", "xps", "djvu", "mobi", "azw3", "cbz", "cbr", "pages", "key", "numbers", "dwg", "dxf", "dwf", "step", "stp", "iges", "igs", "stl", "3mf", "obj", "fbx", "blend", "skp", "f3d", "ifc", "sldprt", "sldasm", "ipt", "iam", "3ds", "dae", "glb", "gltf"),
            MUSIC to setOf("mp3", "m4a", "aac", "flac", "wav", "ogg", "opus", "aiff", "alac", "wma", "mka", "ape", "dsf"),
            VIDEO to setOf("mp4", "mkv", "mov", "avi", "webm", "m4v", "wmv", "flv", "ts", "3gp", "mts", "m2ts", "mpg", "mpeg", "vob", "ogv"),
            PROGRAMS to setOf("exe", "msi", "dmg", "pkg", "deb", "rpm", "apk", "iso", "img", "appx", "msix", "msixbundle", "appimage", "snap", "flatpak", "xapk", "apks", "app"),
            IMAGES to setOf("jpg", "jpeg", "png", "gif", "webp", "heic", "heif", "avif", "jxl", "svg", "tiff", "tif", "bmp", "psd", "raw", "cr2", "cr3", "nef", "nrw", "arw", "srf", "sr2", "dng", "orf", "rw2", "raf", "pef", "srw", "x3f", "3fr", "erf", "kdc", "mrw", "iiq"),
            MODELS to setOf("safetensors", "gguf", "ggml", "onnx", "ckpt", "pt", "pth", "tflite", "mlmodel", "h5", "keras"),
        )

        fun of(fileName: String): FileCategory {
            val ext = FileNames.extensionOf(fileName)
            return map.entries.firstOrNull { ext in it.value }?.key ?: OTHER
        }
    }
}

object Links {
    private val commaBeforeLink = Regex(",\\s*(?=https?://)", RegexOption.IGNORE_CASE)

    /** Links pasted together: one per line, or separated by spaces or commas. Only web links are kept. */
    fun split(text: String): List<String> =
        text.replace(commaBeforeLink, "\n").split(Regex("\\s+"))
            .map { it.trim(',', ';', '"', '\'', '(', ')', '<', '>') }
            .filter { isWebLink(it) }
            .map { unwrap(it) }
            .distinct()

    /**
     * The download links in a nexonic:// link (what the desktop app's QR codes hold):
     * nexonic://add?url=https%3A%2F%2F…&url=… . Only web links are kept; nothing else in it is used.
     */
    fun fromNexonicLink(link: String): List<String> {
        val u = runCatching { URI(link.trim()) }.getOrNull() ?: return emptyList()
        if (!u.scheme.equals("nexonic", true)) return emptyList()
        val query = u.rawQuery ?: return emptyList()
        return query.split("&").mapNotNull {
            if (it.substringBefore('=') != "url") null
            else runCatching { URLDecoder.decode(it.substringAfter('=', ""), "UTF-8") }.getOrNull()
        }.filter { isWebLink(it) }.distinct().take(200)
    }

    fun isWebLink(url: String): Boolean {
        val u = runCatching { URI(url) }.getOrNull() ?: return false
        val s = u.scheme?.lowercase(Locale.ROOT)
        return (s == "http" || s == "https") && !u.host.isNullOrEmpty()
    }

    /** The real address behind Google Images/results, Facebook and Reddit redirect links, then the file behind a share link. */
    fun unwrap(url: String): String = direct(redirect(url))

    private val driveId = Regex("^[A-Za-z0-9_-]{10,}$")

    /**
     * The file itself behind a share page: Google Drive files (and Docs, Sheets and Slides as Office files), Dropbox
     * share links and GitHub file pages. Other links are returned unchanged.
     */
    fun direct(url: String): String {
        val u = runCatching { URI(url.trim()) }.getOrNull() ?: return url
        val host = u.host?.lowercase(Locale.ROOT) ?: return url
        if (u.scheme?.lowercase(Locale.ROOT) !in setOf("http", "https")) return url
        val path = (u.rawPath ?: "").split('/').filter { it.isNotEmpty() }
        val params = (u.rawQuery ?: "").split("&").filter { it.isNotEmpty() }.map {
            it.substringBefore('=') to runCatching { URLDecoder.decode(it.substringAfter('=', ""), "UTF-8") }.getOrDefault("")
        }
        fun q(name: String) = params.firstOrNull { it.first == name }?.second
        fun id(v: String?) = v?.takeIf { driveId.matches(it) }
        if (host == "drive.google.com" || host == "docs.google.com" || host == "drive.usercontent.google.com") {
            if (host == "docs.google.com" && path.size >= 3 && path[1] == "d" && id(path[2]) != null) {
                val format = mapOf("document" to "docx", "spreadsheets" to "xlsx", "presentation" to "pptx")[path[0]]
                if (format != null) return "https://docs.google.com/${path[0]}/d/${path[2]}/export?format=$format"
            }
            val file = when {
                path.size >= 3 && path[0] == "file" && path[1] == "d" -> id(path[2])
                path.isNotEmpty() && path[0] in setOf("open", "uc", "download") -> id(q("id"))
                else -> null
            } ?: return url
            val key = q("resourcekey")
            return "https://drive.usercontent.google.com/download?id=$file&export=download&confirm=t" +
                (if (!key.isNullOrEmpty()) "&resourcekey=" + java.net.URLEncoder.encode(key, "UTF-8") else "")
        }
        if ((host == "dropbox.com" || host == "www.dropbox.com") && path.size >= 2 && path[0] in setOf("s", "scl", "sh")) {
            val rest = (u.rawQuery ?: "").split("&").filter { it.isNotEmpty() && it.substringBefore('=') != "dl" } + "dl=1"
            return "https://www.dropbox.com${u.rawPath}?" + rest.joinToString("&")
        }
        if (host == "github.com" && path.size >= 5 && path[2] == "blob")
            return "https://raw.githubusercontent.com/" + (path.take(2) + path.drop(3)).joinToString("/")
        return url
    }

    private fun redirect(url: String): String {
        val u = runCatching { URI(url) }.getOrNull() ?: return url
        val host = u.host?.lowercase(Locale.ROOT) ?: return url
        val query = u.rawQuery ?: return url
        val params = query.split("&").mapNotNull {
            val k = it.substringBefore('=')
            val v = it.substringAfter('=', "")
            if (k.isEmpty()) null else k to runCatching { URLDecoder.decode(v, "UTF-8") }.getOrDefault(v)
        }
        fun param(vararg names: String): String? = names.firstNotNullOfOrNull { n ->
            params.firstOrNull { it.first == n }?.second?.takeIf { isWebLink(it) }
        }
        val google = host.startsWith("google.") || host.startsWith("www.google.") || host.startsWith("images.google.")
        return when {
            google && u.path == "/imgres" -> param("imgurl")
            google && u.path == "/url" -> param("q", "url")
            (host == "l.facebook.com" || host == "lm.facebook.com") && u.path == "/l.php" -> param("u")
            host == "out.reddit.com" -> param("url")
            else -> null
        } ?: url
    }
}

object Net {
    /** Opens connections on a chosen network (VPN only); null = the default network. Set by the app. */
    @Volatile var opener: ((URL) -> java.net.URLConnection)? = null

    private fun port(u: URI): Int = if (u.port != -1) u.port else if (u.scheme.equals("https", true)) 443 else 80

    /** Same server and no step down from https: cookies and logins may be sent there. */
    fun sameSite(url: String, origin: String): Boolean {
        val a = runCatching { URI(url) }.getOrNull() ?: return false
        val o = runCatching { URI(origin) }.getOrNull() ?: return false
        val downgrade = o.scheme.equals("https", true) && !a.scheme.equals("https", true)
        return a.host != null && a.host.equals(o.host, true) && port(a) == port(o) && !downgrade
    }

    /** A strong ETag, else Last-Modified. */
    fun validator(etag: String?, lastModified: String?): String? = when {
        !etag.isNullOrEmpty() && !etag.startsWith("W/") -> etag
        !lastModified.isNullOrEmpty() -> lastModified
        else -> null
    }

    fun sameVersion(saved: String?, now: String?): Boolean = !saved.isNullOrEmpty() && saved == now

    private val contentRange = Regex("bytes\\s+(\\d+)-(\\d+)/(\\d+|\\*)")

    /** A 206 answer must start where we asked and belong to a file of the expected size. */
    fun rangeMatches(header: String?, from: Long, size: Long?): Boolean {
        val m = header?.let { contentRange.find(it) } ?: return false
        if (m.groupValues[1].toLongOrNull() != from) return false
        val total = m.groupValues[3].toLongOrNull()
        return size == null || total == null || total == size
    }

    /** Total size from "bytes 0-0/12345". */
    fun totalFromContentRange(header: String?): Long? = header?.let { contentRange.find(it) }?.groupValues?.get(3)?.toLongOrNull()
}

object Media {
    val MEDIA_TYPES = setOf("mp4", "m4v", "webm", "mkv", "mov", "flv", "avi", "3gp", "mp3", "m4a", "aac", "ogg", "oga", "opus", "wav", "flac")
    val STREAM_TYPES = setOf("m3u8", "mpd", "ts", "m4s")
    val DOWNLOADABLE = MEDIA_TYPES + setOf(
        "zip", "rar", "7z", "gz", "tgz", "bz2", "xz", "tar", "apk", "exe", "msi", "dmg", "pkg", "iso", "img", "deb",
        "pdf", "epub", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "csv",
    )

    /** A whole audio/video file worth offering (streams and their small pieces are not). */
    fun isMedia(url: String, contentType: String?, length: Long): Boolean {
        if (!Links.isWebLink(url)) return false
        val ext = FileNames.extensionOf(url)
        val type = contentType.orEmpty().lowercase(Locale.ROOT)
        if (ext in STREAM_TYPES || Regex("mpegurl|dash\\+xml|mp2t").containsMatchIn(type)) return false
        if (length in 0 until 300 * 1024) return false
        return type.startsWith("video/") || type.startsWith("audio/") || ext in MEDIA_TYPES
    }

    /** A link that most likely is a file download rather than a page. */
    fun looksDownloadable(url: String): Boolean = Links.isWebLink(url) && FileNames.extensionOf(url) in DOWNLOADABLE

    fun isStream(url: String): Boolean = FileNames.extensionOf(url) in STREAM_TYPES
}

object Format {
    /** Chosen in Settings: "binary" (1 KB = 1024, the default), "iec" (KiB/MiB) or "decimal" (1 KB = 1000). */
    @Volatile var sizeStyle = "binary"
    /** "bytes" (MB/s, the default) or "bits" (Mbit/s). */
    @Volatile var speedStyle = "bytes"
    /** "absolute" (date and time, the default) or "relative" ("5 min ago"). */
    @Volatile var dateStyle = "absolute"

    fun size(bytes: Long, style: String = sizeStyle): String {
        if (bytes < 0) return "Unknown size"
        val step = if (style == "decimal") 1000.0 else 1024.0
        if (bytes < step) return "$bytes B"
        val units = if (style == "iec") listOf("KiB", "MiB", "GiB", "TiB") else listOf("KB", "MB", "GB", "TB")
        var v = bytes / step
        var i = 0
        while (v >= step && i < units.size - 1) { v /= step; i++ }
        return if (v >= 100) String.format(Locale.US, "%.0f %s", v, units[i]) else String.format(Locale.US, "%.1f %s", v, units[i])
    }

    fun speed(bytesPerSecond: Long, style: String = speedStyle, sizes: String = sizeStyle): String {
        if (bytesPerSecond <= 0) return ""
        if (style != "bits") return size(bytesPerSecond, sizes) + "/s"
        val units = listOf("bit/s", "kbit/s", "Mbit/s", "Gbit/s", "Tbit/s")
        var v = bytesPerSecond * 8.0
        var i = 0
        while (v >= 1000 && i < units.size - 1) { v /= 1000; i++ }
        return if (v >= 100) String.format(Locale.US, "%.0f %s", v, units[i]) else String.format(Locale.US, "%.1f %s", v, units[i])
    }

    /** Relative: "Just now", "5 min ago", "3 h ago", "Yesterday 14:05", "4 days ago", then the date (also for future times). */
    fun date(millis: Long, style: String = dateStyle, now: Long = System.currentTimeMillis(), zone: java.util.TimeZone = java.util.TimeZone.getDefault()): String {
        val absolute = java.text.DateFormat.getDateTimeInstance(java.text.DateFormat.MEDIUM, java.text.DateFormat.SHORT).apply { timeZone = zone }.format(java.util.Date(millis))
        if (style != "relative") return absolute
        val ago = now - millis
        if (ago < 0) return absolute
        if (ago < 60_000) return Translations.t("Just now")
        if (ago < 3_600_000) return Translations.t("%d min ago").format(ago / 60_000)
        fun day(t: Long): Long { val c = java.util.Calendar.getInstance(zone); c.timeInMillis = t
            return c.get(java.util.Calendar.YEAR) * 400L + c.get(java.util.Calendar.DAY_OF_YEAR) }
        val days = run { var n = 0; var t = now; while (day(t) != day(millis) && n < 8) { t -= 86_400_000; n++ }; n }
        if (days == 0) return Translations.t("%d h ago").format(ago / 3_600_000)
        if (days == 1) return Translations.t("Yesterday") + " " + java.text.DateFormat.getTimeInstance(java.text.DateFormat.SHORT).apply { timeZone = zone }.format(java.util.Date(millis))
        return if (days < 7) Translations.t("%d days ago").format(days) else absolute
    }

    fun eta(seconds: Long): String = when {
        seconds < 0 -> ""
        seconds > 99L * 86400 -> "more than 99 days"
        seconds >= 86400 -> "${seconds / 86400}d ${(seconds % 86400) / 3600}h"
        seconds >= 3600 -> "${seconds / 3600}h ${(seconds % 3600) / 60}m"
        seconds >= 60 -> "${seconds / 60}m ${seconds % 60}s"
        else -> "${seconds}s"
    }
}

/** Numbered series like `img[001-100].jpg` or `file[a-f].txt` (desktop BatchPattern). At most 10,000 links. */
object BatchPattern {
    private val pattern = Regex("\\[(\\d+)-(\\d+)]|\\[([a-zA-Z])-([a-zA-Z])]|\\{([^{}]*,[^{}]*)\\}")

    fun expand(template: String, limit: Int = 10_000): List<String> = expanded(template, limit).take(limit).toList()

    /**
     * Built one link at a time, so several ranges ([1-100] and [1-1000]) stop at the limit instead of making every
     * combination first. A number too long for a link (20+ digits) leaves the text as it is, never a crash while typing.
     */
    private fun expanded(template: String, limit: Int): Sequence<String> {
        val m = pattern.find(template) ?: return sequenceOf(template)
        val before = template.substring(0, m.range.first)
        val after = template.substring(m.range.last + 1)
        val items: List<String> = if (m.groupValues[5].isNotEmpty()) {
            m.groupValues[5].split(',').map { it.trim() }
        } else if (m.groupValues[1].isNotEmpty()) {
            val a = m.groupValues[1]; val b = m.groupValues[2]
            val width = if (a.length > 1 && a.startsWith("0")) a.length else 0
            val from = a.toLongOrNull(); val to = b.toLongOrNull()
            if (from == null || to == null) return sequenceOf(template)
            val range = if (from <= to) from..to else from downTo to
            range.asSequence().take(limit).map { if (width > 0) it.toString().padStart(width, '0') else it.toString() }.toList()
        } else {
            val from = m.groupValues[3][0]; val to = m.groupValues[4][0]
            (if (from <= to) (from..to) else (from downTo to)).take(limit).map { it.toString() }
        }
        return items.asSequence().flatMap { expanded(before + it + after, limit) }
    }
}

/** Search engines for the address bar of the built-in browser (Settings → Browser). */
object SearchEngines {
    data class Engine(val id: String, val name: String, val pattern: String)

    val all = listOf(
        Engine("duckduckgo", "DuckDuckGo", "https://duckduckgo.com/?q=%s"),
        Engine("google", "Google", "https://www.google.com/search?q=%s"),
        Engine("bing", "Bing", "https://www.bing.com/search?q=%s"),
        Engine("brave", "Brave Search", "https://search.brave.com/search?q=%s"),
        Engine("startpage", "Startpage", "https://www.startpage.com/do/search?q=%s"),
        Engine("ecosia", "Ecosia", "https://www.ecosia.org/search?q=%s"),
    )

    fun of(id: String?): Engine = all.firstOrNull { it.id == id } ?: all[0]

    fun url(id: String?, query: String): String = of(id).pattern.replace("%s", java.net.URLEncoder.encode(query.trim(), "UTF-8"))
}

/** Saved pages of the built-in browser, kept as lines of "address<TAB>title". Newest first, one entry per address. */
object Bookmarks {
    data class Bookmark(val url: String, val title: String)

    fun parse(text: String): List<Bookmark> = text.lines().mapNotNull { line ->
        val url = line.substringBefore('\t').trim()
        if (!Links.isWebLink(url)) null else Bookmark(url, line.substringAfter('\t', "").trim().ifEmpty { url })
    }.distinctBy { it.url }

    fun format(list: List<Bookmark>): String =
        list.joinToString("\n") { it.url + "\t" + it.title.replace('\t', ' ').replace('\n', ' ') } + if (list.isEmpty()) "" else "\n"

    fun add(list: List<Bookmark>, url: String, title: String): List<Bookmark> =
        if (!Links.isWebLink(url)) list else listOf(Bookmark(url, title.trim().ifEmpty { url })) + list.filter { it.url != url }

    fun remove(list: List<Bookmark>, url: String): List<Bookmark> = list.filter { it.url != url }
}


/** Filters links: words find links that contain them, * and ? are wildcards, a leading ! leaves links out ("*.jpg !*thumb*"). */
object LinkFilter {
    fun apply(links: List<String>, filter: String): List<String> {
        val terms = filter.split(' ').map { it.trim() }.filter { it.isNotEmpty() }
        val include = terms.filter { !it.startsWith("!") }
        val exclude = terms.filter { it.startsWith("!") && it.length > 1 }.map { it.substring(1) }
        return links.filter { l -> (include.isEmpty() || include.any { matches(l, it) }) && exclude.none { matches(l, it) } }
    }

    fun matches(link: String, term: String): Boolean {
        if ('*' !in term && '?' !in term) return link.contains(term, ignoreCase = true)
        val rx = Regex("^" + term.split('*').joinToString(".*") { part -> part.split('?').joinToString(".") { Regex.escape(it) } } + "$", RegexOption.IGNORE_CASE)
        val path = runCatching { java.net.URI(link).path }.getOrNull() ?: link
        return rx.matches(link) || rx.matches(path) || rx.matches(path.substringAfterLast('/'))
    }
}

/** Sound-only video downloads converted after downloading (needs FFmpeg); "original" keeps the site's format. */
object AudioConversion {
    val formats = listOf("original", "mp3", "opus", "flac")
    fun arguments(format: String): List<String> = when (format) {
        "mp3" -> listOf("-x", "--audio-format", "mp3", "--audio-quality", "0")
        "opus" -> listOf("-x", "--audio-format", "opus")
        "flac" -> listOf("-x", "--audio-format", "flac")
        else -> emptyList()
    }
}

/** No notification sounds during these hours ("22:00-07:00"); empty = none. */
object QuietHours {
    fun parse(text: String): Pair<Int, Int>? {
        val m = Regex("^\\s*(\\d{1,2}):(\\d{2})\\s*-\\s*(\\d{1,2}):(\\d{2})\\s*$").find(text) ?: return null
        val (h1, m1, h2, m2) = m.destructured.toList().map { it.toInt() }
        if (h1 > 23 || h2 > 23 || m1 > 59 || m2 > 59) return null
        return (h1 * 60 + m1) to (h2 * 60 + m2)
    }

    fun active(text: String, minuteOfDay: Int): Boolean {
        val (a, b) = parse(text) ?: return false
        return if (a <= b) minuteOfDay in a until b else minuteOfDay >= a || minuteOfDay < b
    }
}
