@file:androidx.annotation.OptIn(androidx.media3.common.util.UnstableApi::class)

package com.nexonic.downloadmanager.convert

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Color
import android.graphics.ImageDecoder
import android.media.MediaMetadataRetriever
import android.os.Handler
import android.os.Looper
import android.text.Spannable
import android.text.SpannableString
import android.text.Layout
import android.text.style.AbsoluteSizeSpan
import android.text.style.AlignmentSpan
import android.text.style.BackgroundColorSpan
import android.text.style.ForegroundColorSpan
import androidx.media3.common.Effect
import androidx.media3.common.MediaItem
import androidx.media3.common.MimeTypes
import androidx.media3.common.audio.AudioProcessor
import androidx.media3.common.audio.ChannelMixingAudioProcessor
import androidx.media3.common.audio.ChannelMixingMatrix
import androidx.media3.common.audio.SonicAudioProcessor
import androidx.media3.effect.BitmapOverlay
import androidx.media3.effect.Crop
import androidx.media3.effect.FrameDropEffect
import androidx.media3.effect.OverlayEffect
import androidx.media3.effect.OverlaySettings
import androidx.media3.effect.Presentation
import androidx.media3.effect.RgbFilter
import androidx.media3.effect.ScaleAndRotateTransformation
import androidx.media3.effect.SpeedChangeEffect
import androidx.media3.effect.TextOverlay
import androidx.media3.effect.TextureOverlay
import androidx.media3.transformer.Composition
import androidx.media3.transformer.DefaultEncoderFactory
import androidx.media3.transformer.EditedMediaItem
import androidx.media3.transformer.EditedMediaItemSequence
import androidx.media3.transformer.Effects
import androidx.media3.transformer.EncoderUtil
import androidx.media3.transformer.ExportException
import androidx.media3.transformer.ExportResult
import androidx.media3.transformer.ProgressHolder
import androidx.media3.transformer.Transformer
import androidx.media3.transformer.VideoEncoderSettings
import com.google.common.collect.ImmutableList
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/**
 * Videos to MP4 (H.264 or H.265) and sound to M4A with the phone's own hardware encoders (AndroidX Media3
 * Transformer): fast, light on the battery, and licensed with the phone. Trim, speed, size, turn, flip, crop, black and
 * white, frame rate, volume, mono, no sound, watermark text and logo, subtitles drawn in, a target size, joining and
 * replacing the sound.
 */
object Media3Engine {
    data class Meta(val width: Int, val height: Int, val durationMs: Long, val hasVideo: Boolean, val hasAudio: Boolean)

    /** Which jobs this engine does; the rest go to ffmpeg. */
    fun handles(action: ConvertAction, inputs: List<ConvertInput>, o: ConvertOptions): Boolean {
        val kind = Converter.kindOf(inputs.first().name)
        return when (action) {
            ConvertAction.ADD_SOUND -> true
            ConvertAction.JOIN -> kind == ConvertKind.VIDEO
            ConvertAction.COMPRESS, ConvertAction.TRIM -> kind == ConvertKind.VIDEO
            ConvertAction.CONVERT -> o.format in setOf("mp4", "mp4-hevc") || (o.format == "m4a" && kind == ConvertKind.VIDEO)
            else -> false
        }
    }

    fun hevcSupported(): Boolean = runCatching { EncoderUtil.getSupportedEncoders(MimeTypes.VIDEO_H265).isNotEmpty() }.getOrDefault(false)

    fun meta(file: File): Meta {
        val r = MediaMetadataRetriever()
        return try {
            r.setDataSource(file.absolutePath)
            val w = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_WIDTH)?.toIntOrNull() ?: 0
            val h = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_HEIGHT)?.toIntOrNull() ?: 0
            val rot = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_ROTATION)?.toIntOrNull() ?: 0
            val d = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0
            val video = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_HAS_VIDEO) == "yes"
            val audio = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_HAS_AUDIO) == "yes"
            if (rot == 90 || rot == 270) Meta(h, w, d, video, audio) else Meta(w, h, d, video, audio)
        } catch (e: Exception) {
            Meta(0, 0, 0, true, true)
        } finally { runCatching { r.release() } }
    }

    /** The picture's size after cropping, resizing and turning. */
    private fun finalSize(o: ConvertOptions, m: Meta, defaultMax: Int?): Pair<Int, Int> {
        var w = (if (m.width > 0) m.width else 1280) - o.cropLeft - o.cropRight
        var h = (if (m.height > 0) m.height else 720) - o.cropTop - o.cropBottom
        w = w.coerceAtLeast(16); h = h.coerceAtLeast(16)
        val max = o.maxWidth ?: defaultMax
        if (max != null && max > 0 && w > max) { h = (h.toLong() * max / w).toInt(); w = max }
        w = w / 2 * 2; h = h / 2 * 2
        return if ((((o.rotate % 360) + 360) % 360) == 90 || (((o.rotate % 360) + 360) % 360) == 270) h to w else w to h
    }

    private fun anchor(c: Corner): Pair<Pair<Float, Float>, Pair<Float, Float>> = when (c) {
        // (where on the video, which point of the overlay), both from -1 to 1
        Corner.TOP_LEFT -> (-0.95f to 0.93f) to (-1f to 1f)
        Corner.TOP_RIGHT -> (0.95f to 0.93f) to (1f to 1f)
        Corner.BOTTOM_LEFT -> (-0.95f to -0.93f) to (-1f to -1f)
        Corner.CENTER -> (0f to 0f) to (0f to 0f)
        Corner.BOTTOM_RIGHT -> (0.95f to -0.93f) to (1f to -1f)
    }

    private fun settings(c: Corner, alpha: Float = 1f): OverlaySettings {
        val (bg, ov) = anchor(c)
        return OverlaySettings.Builder().setBackgroundFrameAnchor(bg.first, bg.second).setOverlayFrameAnchor(ov.first, ov.second).setAlphaScale(alpha).build()
    }

    private fun styled(text: String, px: Int, box: Boolean): SpannableString {
        val s = SpannableString(text)
        s.setSpan(ForegroundColorSpan(Color.WHITE), 0, text.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        s.setSpan(AbsoluteSizeSpan(px), 0, text.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        if (box) {
            s.setSpan(BackgroundColorSpan(Color.argb(150, 0, 0, 0)), 0, text.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
            s.setSpan(AlignmentSpan.Standard(Layout.Alignment.ALIGN_CENTER), 0, text.length, Spannable.SPAN_EXCLUSIVE_EXCLUSIVE)
        }
        return s
    }

    /** Subtitles drawn in: the text of the cue showing at each moment of the result. */
    private class Subtitles(private val cues: List<Triple<Long, Long, String>>, private val px: Int, private val offsetUs: Long, private val speed: Float) : TextOverlay() {
        private val settings = OverlaySettings.Builder().setBackgroundFrameAnchor(0f, -0.88f).setOverlayFrameAnchor(0f, -1f).build()
        override fun getText(presentationTimeUs: Long): SpannableString {
            val t = (presentationTimeUs * speed).toLong() + offsetUs
            val cue = cues.firstOrNull { t >= it.first && t < it.second }
            return styled(cue?.third ?: " ", px, cue != null)
        }
        override fun getOverlaySettings(presentationTimeUs: Long): OverlaySettings = settings
    }

    /** SRT, VTT and ASS cues as (start µs, end µs, text). */
    fun parseSubtitles(content: String): List<Triple<Long, Long, String>> {
        val text = content.replace("\r\n", "\n").replace('\r', '\n').removePrefix("﻿")
        fun clock(s: String): Long? {
            val parts = s.trim().replace(',', '.').split(':')
            if (parts.size !in 2..3) return null
            var total = 0.0
            for (p in parts) total = total * 60 + (p.toDoubleOrNull() ?: return null)
            return (total * 1_000_000).toLong()
        }
        val cues = mutableListOf<Triple<Long, Long, String>>()
        if (text.contains("[Script Info]")) {
            for (line in text.lines().filter { it.startsWith("Dialogue:") }) {
                val f = line.removePrefix("Dialogue:").split(',', limit = 10)
                if (f.size < 10) continue
                val a = clock(f[1]) ?: continue; val b = clock(f[2]) ?: continue
                val body = f[9].replace(Regex("""\{[^}]*\}"""), "").replace("\\N", "\n").replace("\\n", "\n").replace("\\h", " ").trim()
                if (body.isNotEmpty() && b > a) cues += Triple(a, b, body)
            }
        } else {
            for (block in text.split(Regex("""\n\s*\n"""))) {
                val lines = block.lines()
                val at = lines.indexOfFirst { it.contains("-->") }
                if (at < 0) continue
                val times = lines[at].split("-->")
                val a = clock(times[0]) ?: continue
                val b = clock(times.getOrNull(1)?.trim()?.split(' ')?.firstOrNull() ?: "") ?: continue
                val body = lines.drop(at + 1).map { it.replace(Regex("<[^>]*>"), "").trim() }.filter { it.isNotEmpty() }.joinToString("\n")
                if (body.isNotEmpty() && b > a) cues += Triple(a, b, body)
            }
        }
        return cues.sortedBy { it.first }
    }

    private fun bitmap(context: Context, uri: android.net.Uri, maxWidth: Int): Bitmap? = runCatching {
        val b = ImageDecoder.decodeBitmap(ImageDecoder.createSource(context.contentResolver, uri)) { d, _, _ -> d.allocator = ImageDecoder.ALLOCATOR_SOFTWARE }
        if (b.width > maxWidth) Bitmap.createScaledBitmap(b, maxWidth, (b.height.toLong() * maxWidth / b.width).toInt().coerceAtLeast(1), true) else b
    }.getOrNull() ?: runCatching { context.contentResolver.openInputStream(uri)?.use { BitmapFactory.decodeStream(it) } }.getOrNull()

    /** The video and sound effects for one file. */
    private fun effects(context: Context, o: ConvertOptions, m: Meta, defaultMax: Int?, compress: Boolean): Effects {
        val video = mutableListOf<Effect>()
        val audio = mutableListOf<AudioProcessor>()
        if (m.width > 0 && m.height > 0 && (o.cropLeft > 0 || o.cropTop > 0 || o.cropRight > 0 || o.cropBottom > 0)) {
            video += Crop(-1f + 2f * o.cropLeft / m.width, 1f - 2f * o.cropRight / m.width, -1f + 2f * o.cropBottom / m.height, 1f - 2f * o.cropTop / m.height)
        }
        val (fw, fh) = finalSize(o, m, defaultMax)
        val max = o.maxWidth ?: defaultMax
        if (max != null && max > 0 && m.width - o.cropLeft - o.cropRight > max) {
            val turned = (((o.rotate % 360) + 360) % 360).let { it == 90 || it == 270 }
            video += Presentation.createForWidthAndHeight(if (turned) fh else fw, if (turned) fw else fh, Presentation.LAYOUT_SCALE_TO_FIT)
        }
        val turn = ((o.rotate % 360) + 360) % 360
        if (turn != 0 || o.flipHorizontal || o.flipVertical) {
            video += ScaleAndRotateTransformation.Builder()
                .setScale(if (o.flipHorizontal) -1f else 1f, if (o.flipVertical) -1f else 1f)
                .setRotationDegrees((360 - turn) % 360f)  // Media3 turns counterclockwise; the option is clockwise
                .build()
        }
        if (o.grayscale) video += RgbFilter.createGrayscaleFilter()
        val overlays = mutableListOf<TextureOverlay>()
        o.watermarkImage?.let { uri -> bitmap(context, uri, (fw / 5).coerceAtLeast(16))?.let { overlays += BitmapOverlay.createStaticBitmapOverlay(it, settings(o.corner, 0.85f)) } }
        o.watermarkText?.takeIf { it.isNotBlank() }?.let { overlays += TextOverlay.createStaticTextOverlay(styled(it.trim(), (fh / 24).coerceAtLeast(14), false), settings(o.corner, 0.9f)) }
        o.subtitles?.let { uri ->
            val content = context.contentResolver.openInputStream(uri)?.use { it.readBytes().toString(Charsets.UTF_8) } ?: throw ConvertException("The subtitle file is no longer there")
            val cues = parseSubtitles(content)
            if (cues.isEmpty()) throw ConvertException("The subtitle file has no subtitles this converter can read (SRT, VTT or ASS)")
            overlays += Subtitles(cues, (fh / 18).coerceAtLeast(16), (o.startMs ?: 0) * 1000, o.speed)
        }
        if (overlays.isNotEmpty()) video += OverlayEffect(ImmutableList.copyOf(overlays))
        if (kotlin.math.abs(o.speed - 1f) > 0.001f) {
            video += SpeedChangeEffect(o.speed.coerceIn(0.25f, 4f))
            audio += SonicAudioProcessor().apply { setSpeed(o.speed.coerceIn(0.25f, 4f)); setPitch(1f) }
        }
        o.frameRate?.takeIf { it > 0 }?.let { video += FrameDropEffect.createDefaultFrameDropEffect(it.toFloat()) }
        if (o.volume != 100 || o.mono) {
            val v = o.volume / 100f
            val mixer = ChannelMixingAudioProcessor()
            mixer.putChannelMixingMatrix(ChannelMixingMatrix.create(1, 1).scaleBy(v))
            mixer.putChannelMixingMatrix(ChannelMixingMatrix.create(2, if (o.mono) 1 else 2).scaleBy(v))
            audio += mixer
        }
        return Effects(audio, video)
    }

    /** Bit rate for the chosen quality or target size (null lets the encoder choose, which is "Balanced"). */
    private fun videoBitrate(o: ConvertOptions, size: Pair<Int, Int>, durationMs: Long, quality: ConvertQuality): Int? {
        o.targetSizeMB?.let { mb ->
            if (durationMs > 500) {
                val seconds = durationMs / 1000.0 / o.speed.coerceIn(0.25f, 4f)
                val total = mb * 8 * 1024 * 1024 / seconds * 0.96
                return (total - if (o.mute) 0.0 else 128_000.0).coerceAtLeast(150_000.0).toInt()
            }
        }
        val pixels = size.first.toLong() * size.second
        return when (quality) {
            ConvertQuality.BEST -> (pixels * 30 * 0.2).toInt().coerceAtLeast(2_000_000)
            ConvertQuality.SMALL -> (pixels * 30 * 0.06).toInt().coerceAtLeast(300_000)
            ConvertQuality.BALANCED -> null
        }
    }

    suspend fun run(context: Context, action: ConvertAction, files: List<File>, job: ConverterJob, work: File, name: String): File {
        val o = job.options
        val metas = files.map { meta(it) }
        val first = metas.first()
        val compress = action == ConvertAction.COMPRESS
        // "Make smaller": light, medium or strong (the quality choice) sets the size.
        val defaultMax = if (compress && o.targetSizeMB == null) when (o.quality) { ConvertQuality.BEST -> 1920; ConvertQuality.SMALL -> 854; else -> 1280 } else null
        val audioOnly = o.format == "m4a"
        val hevc = o.format == "mp4-hevc"
        if (hevc && !hevcSupported()) throw ConvertException("This phone has no H.265 encoder; choose MP4")
        val output = File(work, "result." + if (audioOnly) "m4a" else "mp4")

        fun item(file: File, clip: Boolean): MediaItem {
            val b = MediaItem.Builder().setUri(android.net.Uri.fromFile(file))
            if (clip && (o.startMs != null || o.endMs != null)) {
                val c = MediaItem.ClippingConfiguration.Builder()
                o.startMs?.let { c.setStartPositionMs(it) }
                o.endMs?.let { c.setEndPositionMs(it) }
                b.setClippingConfiguration(c.build())
            }
            return b.build()
        }

        val composition: Composition = when (action) {
            ConvertAction.JOIN -> {
                // Every part takes the first one's size (with black bars where the shape differs).
                val items = files.map { f ->
                    EditedMediaItem.Builder(item(f, false)).setEffects(Effects(emptyList(), listOf(
                        Presentation.createForWidthAndHeight(first.width.coerceAtLeast(2) / 2 * 2, first.height.coerceAtLeast(2) / 2 * 2, Presentation.LAYOUT_SCALE_TO_FIT)
                    ))).setRemoveAudio(o.mute || metas.any { !it.hasAudio }).build()
                }
                Composition.Builder(listOf(EditedMediaItemSequence(items))).build()
            }
            ConvertAction.ADD_SOUND -> {
                if (files.size != 2) throw ConvertException("Choose a video and a sound file")
                val pictures = EditedMediaItem.Builder(item(files[0], false)).setRemoveAudio(true).build()
                val sound = EditedMediaItem.Builder(item(files[1], false)).setRemoveVideo(true).build()
                Composition.Builder(listOf(EditedMediaItemSequence(listOf(pictures)), EditedMediaItemSequence(listOf(sound)))).build()
            }
            else -> {
                val edited = EditedMediaItem.Builder(item(files[0], true))
                    .setEffects(effects(context, o, first, defaultMax, compress))
                    .setRemoveAudio(o.mute)
                    .setRemoveVideo(audioOnly)
                    .build()
                Composition.Builder(listOf(EditedMediaItemSequence(listOf(edited)))).build()
            }
        }

        val clipFrom = o.startMs ?: 0L
        val clipTo = o.endMs?.let { minOf(it, first.durationMs) } ?: first.durationMs
        val clippedMs = (clipTo - clipFrom).coerceAtLeast(0L)
        val size = finalSize(o, first, defaultMax)
        val quality = if (compress && o.targetSizeMB == null) (if (o.quality == ConvertQuality.BEST) ConvertQuality.BALANCED else ConvertQuality.SMALL) else o.quality
        val bitrate = if (audioOnly) null else videoBitrate(o, size, if (action == ConvertAction.JOIN) metas.sumOf { it.durationMs } else clippedMs, quality)

        return withContext(Dispatchers.Main) {
            suspendCancellableCoroutine { cont ->
                val encoders = DefaultEncoderFactory.Builder(context)
                    .apply { bitrate?.let { setRequestedVideoEncoderSettings(VideoEncoderSettings.Builder().setBitrate(it).build()) } }
                    .setEnableFallback(true)
                    .build()
                val transformer = Transformer.Builder(context)
                    .setVideoMimeType(if (hevc) MimeTypes.VIDEO_H265 else MimeTypes.VIDEO_H264)
                    .setAudioMimeType(MimeTypes.AUDIO_AAC)
                    .setEncoderFactory(encoders)
                    .addListener(object : Transformer.Listener {
                        override fun onCompleted(composition: Composition, exportResult: ExportResult) {
                            if (cont.isActive) cont.resume(output)
                        }
                        override fun onError(composition: Composition, exportResult: ExportResult, exportException: ExportException) {
                            if (cont.isActive) cont.resumeWithException(ConvertException("The video could not be converted: " + (exportException.message ?: exportException.errorCodeName)))
                        }
                    })
                    .build()
                val main = Handler(Looper.getMainLooper())
                job.stop = { main.post { runCatching { transformer.cancel() } } }
                cont.invokeOnCancellation { main.post { runCatching { transformer.cancel() } } }
                transformer.start(composition, output.absolutePath)
                // Progress, read on the main thread as Transformer asks.
                val holder = ProgressHolder()
                kotlinx.coroutines.MainScope().launch {
                    while (cont.isActive) {
                        if (transformer.getProgress(holder) == Transformer.PROGRESS_STATE_AVAILABLE) job.report(holder.progress / 100f)
                        delay(300)
                    }
                }
            }
        }
    }
}
