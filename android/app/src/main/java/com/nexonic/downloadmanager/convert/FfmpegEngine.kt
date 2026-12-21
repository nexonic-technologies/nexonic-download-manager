package com.nexonic.downloadmanager.convert

import android.content.Context
import com.nexonic.downloadmanager.core.FileNames
import java.io.File
import java.util.Locale

/**
 * Sound conversions, GIFs, pictures from a video, MKV without re-encoding and joined sounds, with the app's own ffmpeg
 * (libffmpeg.so, built by scripts/build-ffmpeg.sh). Paths are passed as "file:" arguments, never through a shell, and
 * "-n" never overwrites.
 */
object FfmpegEngine {
    data class Info(val duration: Double?, val video: String?, val audio: String?, val width: Int, val height: Int)

    fun ffmpeg(context: Context): String {
        val f = File(context.applicationInfo.nativeLibraryDir, "libffmpeg.so")
        if (!f.exists()) throw ConvertException("The converter's tools are missing from this installation")
        return f.absolutePath
    }

    private fun arg(f: File) = "file:" + f.absolutePath
    private fun num(v: Double) = String.format(Locale.ROOT, "%.3f", v).trimEnd('0').trimEnd('.')

    fun parseInfo(text: String): Info {
        val d = Regex("""Duration: (\d+):(\d{2}):(\d{2}(?:\.\d+)?)""").find(text)
        val duration = d?.let { m -> m.groupValues[1].toLongOrNull()?.let { h -> h * 3600.0 + m.groupValues[2].toInt() * 60 + m.groupValues[3].toDouble() } }
        val v = Regex("""Stream #\S+.*?: Video: ([A-Za-z0-9_]+)[^\n]*?, (\d{1,5})x(\d{1,5})""").find(text)
        val a = Regex("""Stream #\S+.*?: Audio: ([A-Za-z0-9_]+)""").find(text)
        return Info(duration, v?.groupValues?.get(1), a?.groupValues?.get(1), v?.groupValues?.get(2)?.toInt() ?: 0, v?.groupValues?.get(3)?.toInt() ?: 0)
    }

    fun probe(context: Context, file: File): Info {
        val p = ProcessBuilder(ffmpeg(context), "-hide_banner", "-nostdin", "-i", arg(file)).redirectErrorStream(true).start()
        val text = p.inputStream.bufferedReader().readText()
        p.waitFor()
        return parseInfo(text)
    }

    private fun audioCodec(format: String, q: ConvertQuality, kbps: Int?): List<String> {
        fun r(best: String, bal: String, small: String) = kbps?.let { "${it}k" } ?: when (q) { ConvertQuality.BEST -> best; ConvertQuality.SMALL -> small; else -> bal }
        return when (format) {
            "mp3" -> if (kbps != null) listOf("-c:a", "libmp3lame", "-b:a", "${kbps.coerceIn(32, 320)}k")
                     else listOf("-c:a", "libmp3lame", "-q:a", when (q) { ConvertQuality.BEST -> "0"; ConvertQuality.SMALL -> "6"; else -> "2" })
            "m4a", "m4r", "mkv" -> listOf("-c:a", "aac", "-b:a", r("256k", "160k", "96k"))
            "wav" -> listOf("-c:a", "pcm_s16le")
            "aiff" -> listOf("-c:a", "pcm_s16be")
            "flac" -> listOf("-c:a", "flac")
            "wma" -> listOf("-c:a", "wmav2", "-b:a", r("192k", "128k", "64k"))
            "ac3" -> listOf("-c:a", "ac3", "-b:a", r("448k", "384k", "192k"))
            "ogg" -> listOf("-c:a", "libopus", "-b:a", r("192k", "128k", "64k"))  // Opus in an .ogg file: plays everywhere Ogg does
            "opus" -> listOf("-c:a", "libopus", "-b:a", r("192k", "128k", "64k"))
            else -> throw ConvertException("Sound can't be saved as ${format.uppercase()}")
        }
    }

    private fun soundFilters(o: ConvertOptions, length: Double?): List<String> {
        val f = mutableListOf<String>()
        if (o.volume > 0 && o.volume != 100) f += "volume=${num(o.volume / 100.0)}"
        if (o.normalize) f += "loudnorm=I=-16:TP=-1.5:LRA=11"
        var s = o.speed.toDouble().coerceIn(0.25, 4.0)
        while (s > 2) { f += "atempo=2"; s /= 2 }
        while (s < 0.5) { f += "atempo=0.5"; s /= 0.5 }
        if (kotlin.math.abs(s - 1) > 0.001) f += "atempo=${num(s)}"
        if (o.fadeIn > 0) f += "afade=t=in:st=0:d=${num(o.fadeIn)}"
        if (o.fadeOut > 0 && length != null && length > o.fadeOut) f += "afade=t=out:st=${num(length - o.fadeOut)}:d=${num(o.fadeOut)}"
        return f
    }

    /** The ffmpeg command (see the desktop Converter for the same rules). */
    fun arguments(action: ConvertAction, inputs: List<File>, output: File, o: ConvertOptions, infos: List<Info>): List<String> {
        val format = Converter.extOf(output.name).ifEmpty { "jpg" }
        val info = infos.firstOrNull() ?: Info(null, null, null, 0, 0)
        val a = mutableListOf("-hide_banner", "-nostdin", "-n", "-loglevel", "error", "-progress", "pipe:1", "-nostats")
        if (action == ConvertAction.JOIN) {
            if (inputs.size < 2) throw ConvertException("Choose at least two files to join")
            inputs.forEach { a += listOf("-i", arg(it)) }
            val graph = inputs.indices.joinToString(";") { "[$it:a:0]aresample=48000,aformat=channel_layouts=stereo[a$it]" } +
                ";" + inputs.indices.joinToString("") { "[a$it]" } + "concat=n=${inputs.size}:v=0:a=1[a]"
            a += listOf("-filter_complex", graph, "-map", "[a]")
            a += audioCodec(format, o.quality, null)
            return a + arg(output)
        }
        o.startMs?.let { a += listOf("-ss", num(it / 1000.0)) }
        o.endMs?.let { a += listOf("-to", num(it / 1000.0)) }
        if (format == "m4r" && o.endMs == null) a += listOf("-t", "40")
        a += listOf("-i", arg(inputs.first()))
        var length = info.duration?.let { whole ->
            val from = (o.startMs ?: 0) / 1000.0
            val to = o.endMs?.let { minOf(it / 1000.0, whole) } ?: whole
            (to - from).takeIf { it > 0 }
        }
        if (length != null && kotlin.math.abs(o.speed - 1) > 0.001) length /= o.speed.toDouble().coerceIn(0.25, 4.0)
        if (format == "m4r" && length != null && length > 40) length = 40.0

        if (action == ConvertAction.FRAMES) {
            val f = mutableListOf("fps=1/${num(o.frameEvery.coerceAtLeast(0.04))}")
            o.maxWidth?.let { f += "scale='min($it,iw)':-2" }
            return a + listOf("-vf", f.joinToString(","), "-c:v", "mjpeg", "-q:v", "3", "-pix_fmt", "yuvj420p", "-f", "image2", arg(output))
        }
        if (format == "gif") {
            val f = mutableListOf("fps=${o.frameRate?.coerceAtMost(30) ?: 12}", "scale='min(${o.maxWidth ?: 480},iw)':-2")
            if (kotlin.math.abs(o.speed - 1) > 0.001) f += "setpts=PTS/${num(o.speed.toDouble().coerceIn(0.25, 4.0))}"
            f += "split[pa][pb];[pa]palettegen[pp];[pb][pp]paletteuse"
            return a + listOf("-an", "-vf", f.joinToString(","), "-loop", "0", "-f", "gif", arg(output))
        }
        if (format == "mkv") {
            // Re-packed as it is: fast and without any loss (re-encoding is done to MP4 with the phone's encoder).
            return a + listOf("-map", "0:v:0?", "-map", "0:a:0?", "-c", "copy") + (if (o.mute) listOf("-an") else emptyList()) + arg(output)
        }
        if (format in Converter.soundFormats) {
            if (info.audio == null && info.duration != null) throw ConvertException("This file has no sound")
            a += listOf("-vn", "-map", "0:a:0")
            val af = soundFilters(o, length)
            if (af.isNotEmpty()) a += listOf("-af", af.joinToString(","))
            val kbps = o.targetSizeMB?.let { mb -> length?.takeIf { it > 0.5 }?.let { (mb * 8 * 1024 * 1024 / 1000 / it * 0.96).toInt() } }
            // "Make smaller": light keeps the "balanced" quality, medium the "small" one, strong also a low bit rate.
            val shrinking = action == ConvertAction.COMPRESS && kbps == null
            a += audioCodec(format, if (shrinking) (if (o.quality == ConvertQuality.BEST) ConvertQuality.BALANCED else ConvertQuality.SMALL) else o.quality,
                kbps ?: (if (shrinking && o.quality == ConvertQuality.SMALL) 64 else null))
            if (o.mono) a += listOf("-ac", "1")
            when (format) { "m4r" -> a += listOf("-f", "ipod"); "wma" -> a += listOf("-f", "asf"); "ogg" -> a += listOf("-f", "ogg") }
            return a + arg(output)
        }
        throw ConvertException("Can't make ${format.uppercase()} from this file here")
    }

    fun parseProgress(line: String): Double? =
        Regex("""^out_time_(?:us|ms)=(\d+)\s*$""").find(line)?.groupValues?.get(1)?.toLongOrNull()?.let { it / 1_000_000.0 }

    fun run(context: Context, action: ConvertAction, files: List<File>, job: ConverterJob, work: File, name: String): List<File> {
        val infos = files.map { probe(context, it) }
        val frames = action == ConvertAction.FRAMES
        val outDir = File(work, "out").apply { mkdirs() }
        val output = if (frames) File(outDir, FileNames.sanitize(name.substringBeforeLast(" frames")).replace("%", "%%") + " %04d.jpg")
                     else File(outDir, "result." + Converter.extOf(name))
        val args = arguments(action, files, output, job.options, infos)
        var length = when (action) {
            ConvertAction.JOIN -> infos.mapNotNull { it.duration }.sum().takeIf { it > 0 }
            else -> infos.firstOrNull()?.duration?.let { whole ->
                val from = (job.options.startMs ?: 0) / 1000.0
                val to = job.options.endMs?.let { minOf(it / 1000.0, whole) } ?: whole
                (to - from).takeIf { it > 0 }
            }
        }
        if (length != null && kotlin.math.abs(job.options.speed - 1) > 0.001) length /= job.options.speed.toDouble().coerceIn(0.25, 4.0)
        val p = ProcessBuilder(listOf(ffmpeg(context)) + args).directory(work).start()
        job.stop = { p.destroy() }
        val errors = StringBuilder()
        val errThread = Thread { p.errorStream.bufferedReader().forEachLine { synchronized(errors) { errors.appendLine(it) } } }.apply { start() }
        val total = length ?: 0.0
        val main = android.os.Handler(android.os.Looper.getMainLooper())
        p.inputStream.bufferedReader().forEachLine { line ->
            val t = parseProgress(line)
            if (t != null && total > 0) main.post { job.report((t / total).toFloat()) }
        }
        val code = p.waitFor()
        errThread.join(2000)
        job.stop = null
        if (job.cancelled) throw kotlinx.coroutines.CancellationException()
        if (code != 0) {
            val last = synchronized(errors) { errors.lines().lastOrNull { it.isNotBlank() } }
            throw ConvertException(if (last != null) "The file could not be converted: $last" else "The file could not be converted")
        }
        val made = outDir.listFiles()?.filter { it.isFile && it.length() > 0 }?.sortedBy { it.name }.orEmpty()
        if (made.isEmpty()) throw ConvertException("The file could not be converted")
        return made
    }
}
