package com.nexonic.downloadmanager.convert

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Environment
import android.provider.MediaStore
import android.provider.OpenableColumns
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import com.nexonic.downloadmanager.core.FileNames
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.util.UUID

// The built-in, offline converter for Android: the same formats and options as the desktop apps where a phone can do
// them. Videos to MP4 use the phone's own encoders (Media3), sound conversions and GIFs the bundled ffmpeg, pictures
// Android's own image tools and PDFs PdfBox. "Make smaller" for PDFs and Office files is Shrink (as on the computers). Originals are never changed: results are new files in
// Download/Nexonic/Converted, written only when complete.

enum class ConvertKind { VIDEO, AUDIO, IMAGE, PDF, TEXT, DOCUMENT, OTHER }

enum class ConvertAction {
    CONVERT, COMPRESS, TRIM, JOIN, ADD_SOUND, FRAMES,
    PDF_MERGE, PDF_SPLIT, PDF_PAGES, PDF_TO_TEXT, PDF_TO_WORD, PDF_TO_EXCEL, IMAGES_TO_PDF, PDF_PAGES_AS_PICTURES,
    PDF_DELETE, PDF_INSERT, COMBINE, TEXT_TO_PDF, CUT, SPLIT_MEDIA,
}

/** A part of a video or sound, in milliseconds. */
data class MediaPart(val startMs: Long, val endMs: Long)

enum class ConvertQuality { BEST, BALANCED, SMALL }
enum class ConvertState { QUEUED, CONVERTING, DONE, FAILED, CANCELLED }
enum class Corner { BOTTOM_RIGHT, BOTTOM_LEFT, TOP_RIGHT, TOP_LEFT, CENTER }

data class ConvertTarget(val format: String, val label: String)

/** A file to convert: where it is and its name (for kinds, labels and the result's name). */
data class ConvertInput(val uri: Uri, val name: String)

data class ConvertOptions(
    val format: String = "",
    val quality: ConvertQuality = ConvertQuality.BALANCED,
    val startMs: Long? = null,
    val endMs: Long? = null,
    val maxWidth: Int? = null,
    val rotate: Int = 0,
    val flipHorizontal: Boolean = false,
    val flipVertical: Boolean = false,
    val cropLeft: Int = 0, val cropTop: Int = 0, val cropRight: Int = 0, val cropBottom: Int = 0,
    val grayscale: Boolean = false,
    val speed: Float = 1f,
    val frameRate: Int? = null,
    val fadeIn: Double = 0.0, val fadeOut: Double = 0.0,
    val volume: Int = 100,
    val normalize: Boolean = false,
    val mute: Boolean = false,
    val mono: Boolean = false,
    val targetSizeMB: Double? = null,
    val watermarkText: String? = null,
    val watermarkImage: Uri? = null,
    val corner: Corner = Corner.BOTTOM_RIGHT,
    val subtitles: Uri? = null,
    val frameEvery: Double = 1.0,
    val pages: String? = null,
    /** PDF_SPLIT: pages per file (0 = by pages, or one page per file). */
    val splitEvery: Int = 0,
    /** PDF_INSERT: the page after which the other files go in (0 = at the start). */
    val insertAfter: Int = 0,
    /** CUT: the parts to keep (or to take out, with removeParts). */
    val parts: List<MediaPart> = emptyList(),
    val removeParts: Boolean = false,
    /** SPLIT_MEDIA: a piece every this many minutes, or pieces starting at these times ("1:30, 5:00"). */
    val splitMinutes: Double = 0.0,
    val splitAt: String? = null,
)

class ConvertException(message: String) : Exception(message)

/** One conversion, observed by the Converter screen. */
class ConverterJob(val inputs: List<ConvertInput>, val action: ConvertAction, val options: ConvertOptions) {
    val id: String = UUID.randomUUID().toString()
    var state by mutableStateOf(ConvertState.QUEUED)
    var progress by mutableStateOf(0f)
    var output by mutableStateOf<Uri?>(null)
    var outputPath by mutableStateOf<String?>(null)
    var error by mutableStateOf<String?>(null)
    @Volatile var cancelled = false
    internal var running: Job? = null
    internal var stop: (() -> Unit)? = null

    val title: String get() = inputs.first().name + if (inputs.size > 1) " + ${inputs.size - 1}" else ""

    val task: String get() = when (Converter.route(action, inputs.first().name, options.format)) {
        ConvertAction.COMPRESS -> "Make smaller"
        ConvertAction.TRIM -> "Cut part"
        ConvertAction.JOIN -> "Join"
        ConvertAction.ADD_SOUND -> "Replace the sound"
        ConvertAction.FRAMES -> "Pictures from video"
        ConvertAction.PDF_MERGE -> "Merge PDFs"
        ConvertAction.PDF_SPLIT -> "Split PDF"
        ConvertAction.PDF_PAGES -> "Keep pages"
        ConvertAction.PDF_TO_TEXT -> "PDF to text"
        ConvertAction.PDF_TO_WORD -> "PDF to Word"
        ConvertAction.PDF_TO_EXCEL -> "PDF to Excel"
        ConvertAction.IMAGES_TO_PDF -> "Pictures to PDF"
        ConvertAction.PDF_PAGES_AS_PICTURES -> "Pages as pictures"
        ConvertAction.PDF_DELETE -> "Delete pages"
        ConvertAction.PDF_INSERT -> "Insert pages"
        ConvertAction.COMBINE -> if (options.format == "docx") "Combine into Word" else "Combine into PDF"
        ConvertAction.TEXT_TO_PDF -> "Text to PDF"
        ConvertAction.CUT -> "Cut"
        ConvertAction.SPLIT_MEDIA -> "Split into pieces"
        ConvertAction.CONVERT -> "→ " + Converter.extension(options.format).uppercase() + if (options.format == "mp4-hevc") " (H.265)" else ""
    }

    internal fun report(p: Float) {
        val v = p.coerceIn(0f, 1f)
        if (v - progress >= 0.01f || v >= 1f) progress = v
    }
}

object Converter {
    private val kinds: Map<String, ConvertKind> = buildMap {
        listOf("mp4", "m4v", "mkv", "webm", "mov", "avi", "wmv", "flv", "mpg", "mpeg", "ts", "m2ts", "mts", "3gp", "ogv").forEach { put(it, ConvertKind.VIDEO) }
        listOf("mp3", "m4a", "aac", "wav", "flac", "ogg", "oga", "opus", "wma", "aiff", "aif", "mka", "ac3", "m4r", "amr").forEach { put(it, ConvertKind.AUDIO) }
        listOf("jpg", "jpeg", "png", "webp", "bmp", "gif", "heic", "heif", "avif").forEach { put(it, ConvertKind.IMAGE) }
        put("pdf", ConvertKind.PDF)
        put("txt", ConvertKind.TEXT)
        // Office files: only "Make smaller" works on them on a phone.
        Shrink.documents.forEach { put(it, ConvertKind.DOCUMENT) }
    }

    /** A file's extension: letters and digits only (anything else, such as "/../x" from a crafted name, gives none). */
    fun extOf(name: String) = name.substringAfterLast('.', "").lowercase().takeIf { Regex("[a-z0-9]{1,10}").matches(it) } ?: ""
    fun kindOf(name: String): ConvertKind = kinds[extOf(name)] ?: ConvertKind.OTHER

    val videoTargets = listOf(
        ConvertTarget("mp4", "MP4 video"), ConvertTarget("mp4-hevc", "MP4 video, H.265 (smaller)"),
        ConvertTarget("mkv", "MKV video (no re-encoding)"), ConvertTarget("gif", "Animated GIF"),
    )
    val audioTargets = listOf(
        ConvertTarget("mp3", "MP3 sound"), ConvertTarget("m4a", "M4A sound (AAC)"), ConvertTarget("wav", "WAV sound"),
        ConvertTarget("flac", "FLAC sound (lossless)"), ConvertTarget("ogg", "OGG sound"), ConvertTarget("opus", "Opus sound"),
        ConvertTarget("wma", "WMA sound"), ConvertTarget("aiff", "AIFF sound"), ConvertTarget("ac3", "AC3 sound (surround)"),
        ConvertTarget("m4r", "iPhone ringtone (M4R, 40 s)"),
    )
    val imageTargets = listOf(
        ConvertTarget("jpg", "JPG picture"), ConvertTarget("png", "PNG picture"), ConvertTarget("webp", "WebP picture"),
        ConvertTarget("bmp", "BMP picture"), ConvertTarget("pdf", "PDF document"),
    )
    val pdfTargets = listOf(
        ConvertTarget("txt", "Text (TXT)"), ConvertTarget("docx", "Word document (DOCX, text)"), ConvertTarget("xlsx", "Excel sheet (XLSX, tables)"),
    )
    val soundFormats = audioTargets.map { it.format }.toSet()

    fun targets(kind: ConvertKind): List<ConvertTarget> = when (kind) {
        ConvertKind.VIDEO -> videoTargets + audioTargets
        ConvertKind.AUDIO -> audioTargets
        ConvertKind.IMAGE -> imageTargets
        ConvertKind.PDF -> pdfTargets
        ConvertKind.TEXT -> listOf(ConvertTarget("pdf", "PDF document"))
        ConvertKind.DOCUMENT, ConvertKind.OTHER -> emptyList()
    }

    /** Targets for this file, without its own format. */
    fun targetsFor(name: String): List<ConvertTarget> {
        val same = when (val e = extOf(name)) { "jpeg" -> "jpg"; "m4v" -> "mp4"; "aif" -> "aiff"; else -> e }
        return targets(kindOf(name)).filter { it.format != same }
    }

    fun extension(format: String) = when (format.lowercase()) { "mp4-hevc" -> "mp4"; "jpeg" -> "jpg"; else -> format.lowercase() }

    fun route(action: ConvertAction, name: String, format: String): ConvertAction {
        if (action != ConvertAction.CONVERT) return action
        return when (kindOf(name) to format.lowercase()) {
            ConvertKind.PDF to "txt" -> ConvertAction.PDF_TO_TEXT
            ConvertKind.PDF to "docx" -> ConvertAction.PDF_TO_WORD
            ConvertKind.PDF to "xlsx" -> ConvertAction.PDF_TO_EXCEL
            ConvertKind.IMAGE to "pdf" -> ConvertAction.IMAGES_TO_PDF
            ConvertKind.TEXT to "pdf" -> ConvertAction.TEXT_TO_PDF
            else -> action
        }
    }

    /** The result's file name: "name.ext", or "name (part).ext" and the like. The Downloads folder picks a free name. */
    fun resultName(action: ConvertAction, input: String, format: String): String {
        val stem = FileNames.sanitize(input.substringBeforeLast('.'))
        val ext = extOf(input)
        return when (action) {
            ConvertAction.COMPRESS -> "$stem (small).${when (kindOf(input)) {
                ConvertKind.VIDEO -> "mp4"; ConvertKind.AUDIO -> if (ext in setOf("mp3", "m4a", "ogg", "opus")) ext else "mp3"
                ConvertKind.PDF -> "pdf"; ConvertKind.DOCUMENT -> ext
                else -> if (ext in setOf("jpg", "webp")) ext else "jpg" }}"
            ConvertAction.TRIM -> "$stem (part).${when {
                format.isNotEmpty() -> extension(format)
                kindOf(input) == ConvertKind.VIDEO -> "mp4"
                ext in soundFormats -> ext
                else -> "m4a" }}"
            ConvertAction.JOIN -> "$stem (joined).${if (format.isNotEmpty()) extension(format) else if (kindOf(input) == ConvertKind.AUDIO) "mp3" else "mp4"}"
            ConvertAction.ADD_SOUND -> "$stem (new sound).mp4"
            ConvertAction.FRAMES -> "$stem frames"
            ConvertAction.PDF_MERGE -> "$stem (merged).pdf"
            ConvertAction.PDF_PAGES -> "$stem (pages).pdf"
            ConvertAction.PDF_SPLIT, ConvertAction.PDF_PAGES_AS_PICTURES -> "$stem pages"
            ConvertAction.PDF_TO_TEXT -> "$stem.txt"
            ConvertAction.PDF_TO_WORD -> "$stem.docx"
            ConvertAction.PDF_TO_EXCEL -> "$stem.xlsx"
            ConvertAction.IMAGES_TO_PDF, ConvertAction.TEXT_TO_PDF -> "$stem.pdf"
            ConvertAction.PDF_DELETE, ConvertAction.PDF_INSERT -> "$stem (edited).pdf"
            ConvertAction.COMBINE -> "$stem (combined).${if (format == "docx") "docx" else "pdf"}"
            ConvertAction.CUT -> resultName(ConvertAction.TRIM, input, format).replace(" (part).", " (edited).")
            ConvertAction.SPLIT_MEDIA -> "$stem parts"
            ConvertAction.CONVERT -> "$stem.${extension(format)}"
        }
    }

    // ---- times, parts and page ranges ----

    /** Times from "1:30, 5:00 10:15" in milliseconds, in order, each once. */
    fun parseTimes(text: String?): List<Long> =
        (text ?: "").split(',', ';', ' ', '\n').map { it.trim() }.filter { it.isNotEmpty() }
            .map { timeMs(it) ?: throw ConvertException("“$it” is not a time like 1:30") }.distinct().sorted()

    /** The parts to keep: the given ones (clipped, overlaps merged, in time order), or with remove, what is left once they are taken out. */
    fun keepSegments(parts: List<MediaPart>, remove: Boolean, wholeMs: Long): List<MediaPart> {
        val merged = mutableListOf<MediaPart>()
        parts.map { MediaPart(maxOf(0L, it.startMs), minOf(wholeMs, it.endMs)) }.filter { it.endMs - it.startMs >= 100 }.sortedBy { it.startMs }.forEach { p ->
            val last = merged.lastOrNull()
            if (last != null && p.startMs <= last.endMs) merged[merged.size - 1] = last.copy(endMs = maxOf(last.endMs, p.endMs)) else merged += p
        }
        if (!remove) return merged
        val keep = mutableListOf<MediaPart>()
        var at = 0L
        for (p in merged) { if (p.startMs - at >= 100) keep += MediaPart(at, p.startMs); at = p.endMs }
        if (wholeMs - at >= 100) keep += MediaPart(at, wholeMs)
        return keep
    }

    /** Pieces of the whole: every so many minutes, or starting at the given times. */
    fun splitSegments(wholeMs: Long, minutes: Double, at: List<Long>): List<MediaPart> {
        val cuts = mutableListOf<Long>()
        if (at.isNotEmpty()) cuts += at.filter { it in 1 until wholeMs }
        else if (minutes > 0) {
            val step = (minutes * 60_000).toLong()
            if (step < 1000) throw ConvertException("Pieces must be at least a second long")
            if (wholeMs / step > 1000) throw ConvertException("That would make more than 1000 pieces")
            var t = step
            while (t < wholeMs - 500) { cuts += t; t += step }
        }
        val pieces = mutableListOf<MediaPart>()
        var from = 0L
        for (c in cuts.distinct().sorted()) { if (c - from >= 100) pieces += MediaPart(from, c); from = c }
        if (pieces.isEmpty()) return emptyList()
        pieces += MediaPart(from, wholeMs)
        return pieces
    }

    /** Page numbers per file for PDF_SPLIT: every n pages, or one file per range ("1-3, 4-6, 8-"), or one per page. */
    fun parseRanges(text: String?, every: Int, count: Int): List<List<Int>> {
        if (every > 0) return (1..count step every).map { it..minOf(count, it + every - 1) }.map { it.toList() }
        val typed = (text ?: "").split(',', ';').map { it.trim() }.filter { it.isNotEmpty() }
        if (typed.isEmpty()) return (1..count).map { listOf(it) }
        return typed.map { parsePages(it, count) }
    }

    /** Page numbers from "1-3, 5, 8-" (1-based, in that order, each once), within 1..count. */
    fun parsePages(text: String?, count: Int): List<Int> {
        val pages = mutableListOf<Int>()
        for (part in (text ?: "").split(',', ';', ' ').map { it.trim() }.filter { it.isNotEmpty() }) {
            val range = Regex("""^(\d*)\s*-\s*(\d*)$""").find(part)
            val (from, to) = when {
                // An empty end means the first or last page; a number too big for a page is past the end (an error below).
                range != null -> range.groupValues[1].let { if (it.isEmpty()) 1 else it.toIntOrNull() ?: Int.MAX_VALUE } to
                    range.groupValues[2].let { if (it.isEmpty()) count else it.toIntOrNull() ?: Int.MAX_VALUE }
                part.all { it in '0'..'9' } -> (part.toIntOrNull() ?: Int.MAX_VALUE).let { it to it }
                else -> throw ConvertException("“$part” is not a page number or a range like 2-5")
            }
            if (from < 1 || to > count || from > to) throw ConvertException("Pages $part: this PDF has $count pages")
            for (p in from..to) if (p !in pages) pages += p
        }
        if (pages.isEmpty()) throw ConvertException("Type which pages to keep, like 1-3, 5")
        return pages
    }

    // ---- the queue ----

    val jobs = mutableStateListOf<ConverterJob>()
    /** Files sent from a download's "Convert" to the Converter screen. */
    val incoming = mutableStateListOf<ConvertInput>()
    val working: Int get() = jobs.count { it.state == ConvertState.QUEUED || it.state == ConvertState.CONVERTING }

    private val scope by lazy { CoroutineScope(SupervisorJob() + Dispatchers.Main) }
    private var busy = false

    fun add(context: Context, inputs: List<ConvertInput>, action: ConvertAction, options: ConvertOptions) {
        jobs.add(0, ConverterJob(inputs, action, options))
        pump(context.applicationContext)
    }

    fun cancel(job: ConverterJob) {
        job.cancelled = true
        if (job.state == ConvertState.QUEUED) job.state = ConvertState.CANCELLED
        job.stop?.invoke()
        job.running?.cancel()
    }

    fun clearFinished() {
        jobs.removeAll { it.state == ConvertState.DONE || it.state == ConvertState.FAILED || it.state == ConvertState.CANCELLED }
    }

    /** One conversion at a time: a phone's encoder and battery are shared with everything else. */
    private fun pump(context: Context) {
        if (busy) return
        val next = jobs.lastOrNull { it.state == ConvertState.QUEUED } ?: return
        busy = true
        next.state = ConvertState.CONVERTING
        next.running = scope.launch {
            try {
                val (uri, path) = run(context, next)
                next.output = uri; next.outputPath = path; next.progress = 1f; next.state = ConvertState.DONE
            } catch (e: CancellationException) {
                next.state = ConvertState.CANCELLED
            } catch (e: ConvertException) {
                next.state = if (next.cancelled) ConvertState.CANCELLED else ConvertState.FAILED; next.error = e.message
            } catch (e: Exception) {
                next.state = if (next.cancelled) ConvertState.CANCELLED else ConvertState.FAILED
                next.error = e.message ?: "The file could not be converted"
            } finally {
                next.stop = null
                busy = false
                pump(context)
            }
        }
    }

    /** Does one job in a private working folder; the result is published to Downloads when complete. */
    private suspend fun run(context: Context, job: ConverterJob): Pair<Uri?, String> {
        val work = File(context.cacheDir, "convert-${job.id}").apply { mkdirs() }
        try {
            val action = route(job.action, job.inputs.first().name, job.options.format)
            val files = withContext(Dispatchers.IO) {
                job.inputs.mapIndexed { i, input -> copyIn(context, input.uri, File(work, "in$i.${extOf(input.name).ifEmpty { "bin" }}")) }
            }
            val name = resultName(action, job.inputs.first().name, job.options.format)
            val result: List<File> = when (action) {
                ConvertAction.PDF_MERGE, ConvertAction.PDF_SPLIT, ConvertAction.PDF_PAGES, ConvertAction.PDF_TO_TEXT,
                ConvertAction.PDF_TO_WORD, ConvertAction.PDF_TO_EXCEL, ConvertAction.PDF_PAGES_AS_PICTURES,
                ConvertAction.PDF_DELETE, ConvertAction.PDF_INSERT, ConvertAction.COMBINE, ConvertAction.TEXT_TO_PDF ->
                    withContext(Dispatchers.IO) { PdfEngine.run(context, action, files, job.options, work, name, job) }
                ConvertAction.IMAGES_TO_PDF -> withContext(Dispatchers.IO) { ImageEngine.toPdf(context, files, job.inputs, work, name, job) }
                ConvertAction.CUT, ConvertAction.SPLIT_MEDIA -> pieces(context, job, action, files.first(), work)
                else -> when (kindOf(job.inputs.first().name)) {
                    ConvertKind.PDF, ConvertKind.DOCUMENT -> withContext(Dispatchers.IO) { listOf(shrink(job, files.first(), work, name)) }
                    ConvertKind.IMAGE -> withContext(Dispatchers.IO) { listOf(ImageEngine.convert(context, files.first(), action, job.options, work, name)) }
                    else -> media(context, job, action, files, work, name)
                }
            }
            if (job.cancelled) throw CancellationException()
            return withContext(Dispatchers.IO) { publish(context, result, name) }
        } finally {
            withContext(Dispatchers.IO + kotlinx.coroutines.NonCancellable) { work.deleteRecursively() }
        }
    }

    /** "Make smaller" for a PDF or an Office file: its pictures saved again as smaller JPEGs. */
    private fun shrink(job: ConverterJob, file: File, work: File, name: String): File {
        val input = job.inputs.first().name
        val level = Shrink.levelOf(job.options.quality)
        if (file.length() > Shrink.MAX_INPUT) throw ConvertException("$input is too big to make smaller on the phone (the limit is 256 MB)")
        val data = file.readBytes()
        val main = android.os.Handler(android.os.Looper.getMainLooper())
        val progress: (Float) -> Unit = { p -> main.post { job.report(p) } }
        val result = try {
            if (kindOf(input) == ConvertKind.PDF) Shrink.pdf(data, level, ImageEngine::shrinkPicture, progress) { job.cancelled }
            else Shrink.office(data, level, ImageEngine::shrinkPicture, progress) { job.cancelled }
        } catch (e: PdfFormatException) {
            throw ConvertException("$input: ${e.message}")
        } catch (e: java.util.zip.ZipException) {
            throw ConvertException("$input can't be read: it isn't a complete Office file")
        }
        if (result.size > data.size * 0.98) throw ConvertException("$input is already as small as it can get at this level. Try “Strong”.")
        return File(work, "result.${extOf(name)}").also { it.writeBytes(result) }
    }

    private suspend fun media(context: Context, job: ConverterJob, action: ConvertAction, files: List<File>, work: File, name: String): List<File> =
        if (Media3Engine.handles(action, job.inputs, job.options)) listOf(Media3Engine.run(context, action, files, job, work, name))
        else withContext(Dispatchers.IO) { FfmpegEngine.run(context, action, files, job, work, name) }

    /**
     * CUT (keep or take out parts, then join what is kept) and SPLIT_MEDIA (pieces): each piece is cut like "Cut part",
     * with the same format and editing options, then joined or saved one by one.
     */
    private suspend fun pieces(context: Context, job: ConverterJob, action: ConvertAction, file: File, work: File): List<File> {
        val input = job.inputs.first()
        val o = job.options
        val whole = withContext(Dispatchers.IO) { Media3Engine.meta(file).durationMs }.takeIf { it > 0 }
            ?: throw ConvertException("The length of ${input.name} can't be read")
        val list = if (action == ConvertAction.CUT) keepSegments(o.parts, o.removeParts, whole) else splitSegments(whole, o.splitMinutes, parseTimes(o.splitAt))
        if (list.isEmpty()) throw ConvertException(if (action == ConvertAction.CUT) "Nothing would be left: choose the parts to keep or take out" else "Choose where to split")
        val joined = action == ConvertAction.CUT && list.size > 1
        val share = if (joined) 0.7f else 1f
        val made = mutableListOf<File>()
        list.forEachIndexed { i, p ->
            if (job.cancelled) throw CancellationException()
            val sub = o.copy(
                startMs = p.startMs.takeIf { it > 0 }, endMs = p.endMs.takeIf { it < whole }, parts = emptyList(),
                fadeIn = if (joined) 0.0 else o.fadeIn, fadeOut = if (joined) 0.0 else o.fadeOut, targetSizeMB = if (joined) null else o.targetSizeMB,
            )
            val child = ConverterJob(job.inputs, ConvertAction.TRIM, sub)
            job.stop = { child.cancelled = true; child.stop?.invoke() }
            val folder = File(work, "piece$i").apply { mkdirs() }
            made += media(context, child, ConvertAction.TRIM, listOf(file), folder, resultName(ConvertAction.TRIM, input.name, o.format)).single()
            job.report((i + 1f) / list.size * share)
        }
        if (action == ConvertAction.SPLIT_MEDIA) {
            val stem = FileNames.sanitize(input.name.substringBeforeLast('.'))
            return made.mapIndexed { i, f -> File(work, "$stem - part ${i + 1}.${f.extension}").also { f.renameTo(it) } }
        }
        if (!joined) return made
        val ext = made.first().extension
        val j = ConvertOptions(format = ext, quality = o.quality, mute = o.mute, fadeIn = o.fadeIn, fadeOut = o.fadeOut, targetSizeMB = o.targetSizeMB)
        val child = ConverterJob(made.map { ConvertInput(Uri.fromFile(it), it.name) }, ConvertAction.JOIN, j)
        job.stop = { child.cancelled = true; child.stop?.invoke() }
        val folder = File(work, "joined").apply { mkdirs() }
        val result = media(context, child, ConvertAction.JOIN, made, folder, resultName(ConvertAction.JOIN, made.first().name, ext))
        job.report(1f)
        return result
    }

    private fun copyIn(context: Context, uri: Uri, to: File): File {
        val stream = if (uri.scheme == "file") File(uri.path!!).inputStream() else context.contentResolver.openInputStream(uri)
        (stream ?: throw ConvertException("The file is no longer there")).use { input -> to.outputStream().use { input.copyTo(it, 256 * 1024) } }
        return to
    }

    /** Download/Nexonic/Converted (a folder of its own for results with several files). */
    private fun publish(context: Context, files: List<File>, name: String): Pair<Uri?, String> {
        val folder = Environment.DIRECTORY_DOWNLOADS + "/Nexonic/Converted" + if (files.size > 1) "/$name" else ""
        var first: Uri? = null
        var shownName = files.firstOrNull()?.name ?: name
        for (f in files) {
            val resolver = context.contentResolver
            val values = ContentValues().apply {
                put(MediaStore.MediaColumns.DISPLAY_NAME, if (files.size == 1) name else f.name)
                put(MediaStore.MediaColumns.RELATIVE_PATH, folder)
                put(MediaStore.MediaColumns.IS_PENDING, 1)
                put(MediaStore.MediaColumns.MIME_TYPE, mime(f.name.takeIf { files.size > 1 } ?: name))
            }
            val uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values) ?: throw ConvertException("The Downloads folder is not available")
            try {
                resolver.openOutputStream(uri, "w")!!.use { out -> f.inputStream().use { it.copyTo(out, 256 * 1024) } }
                resolver.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null)
            } catch (e: Exception) {
                resolver.delete(uri, null, null)
                throw e
            }
            if (first == null) {
                first = uri
                resolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c -> if (c.moveToFirst()) shownName = c.getString(0) ?: shownName }
            }
        }
        return (if (files.size == 1) first else null) to if (files.size == 1) "Download/Nexonic/Converted/$shownName" else "Download/Nexonic/Converted/$name"
    }

    fun mime(name: String): String =
        android.webkit.MimeTypeMap.getSingleton().getMimeTypeFromExtension(extOf(name))
            ?: when (extOf(name)) { "opus" -> "audio/ogg"; "m4r" -> "audio/mp4"; "ac3" -> "audio/ac3"; "aiff" -> "audio/aiff"; "wma" -> "audio/x-ms-wma"
                "docx" -> "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
                "xlsx" -> "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                "pptx" -> "application/vnd.openxmlformats-officedocument.presentationml.presentation"
                "odt" -> "application/vnd.oasis.opendocument.text"; "ods" -> "application/vnd.oasis.opendocument.spreadsheet"
                "odp" -> "application/vnd.oasis.opendocument.presentation"; else -> "application/octet-stream" }

    /** Display name of a picked or shared file. */
    /** Display name of a picked or shared file, cleaned: the other app chooses it, so it may hold "../" or "/". */
    fun nameOf(context: Context, uri: Uri): String = FileNames.sanitize(
        runCatching {
            context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME), null, null, null)?.use { c -> if (c.moveToFirst()) c.getString(0) else null }
        }.getOrNull() ?: uri.lastPathSegment?.substringAfterLast('/') ?: "file")

    /** "90", "1:30" or "1:02:03.5" as milliseconds; empty or unreadable = not set. */
    fun timeMs(text: String): Long? {
        val parts = text.trim().split(':')
        if (parts.isEmpty() || parts.size > 3 || parts[0].isEmpty()) return null
        var seconds = 0.0
        // "NaN" and "Infinity" read as numbers too; neither is a time.
        for (p in parts) { val v = p.replace(',', '.').toDoubleOrNull() ?: return null; if (v < 0 || !v.isFinite()) return null; seconds = seconds * 60 + v }
        return if (seconds.isFinite() && seconds < 36_000_000) (seconds * 1000).toLong() else null
    }
}
