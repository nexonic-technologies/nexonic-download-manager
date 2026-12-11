package com.nexonic.downloadmanager.convert

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.ColorMatrix
import android.graphics.ColorMatrixColorFilter
import android.graphics.ImageDecoder
import android.graphics.Matrix
import android.graphics.Paint
import android.graphics.Rect
import android.graphics.Typeface
import android.graphics.pdf.PdfDocument
import android.os.Build
import java.io.File
import java.io.FileOutputStream

/** Pictures with Android's own image tools: JPG, PNG, WebP, BMP and PDF, with the same edits as on the desktop. */
object ImageEngine {
    fun decode(file: File): Bitmap =
        runCatching { ImageDecoder.decodeBitmap(ImageDecoder.createSource(file)) { d, _, _ -> d.allocator = ImageDecoder.ALLOCATOR_SOFTWARE; d.isMutableRequired = true } }
            .getOrNull() ?: BitmapFactory.decodeFile(file.absolutePath)?.copy(Bitmap.Config.ARGB_8888, true)
            ?: throw ConvertException("This is not a picture that can be read")

    private fun decodeUri(context: Context, uri: android.net.Uri): Bitmap? = runCatching {
        ImageDecoder.decodeBitmap(ImageDecoder.createSource(context.contentResolver, uri)) { d, _, _ -> d.allocator = ImageDecoder.ALLOCATOR_SOFTWARE }
    }.getOrNull()

    /** Crop, fit within a width (never larger), turn, flip, black and white, then a logo and text in a corner. */
    fun edit(context: Context, source: Bitmap, o: ConvertOptions, defaultMax: Int?): Bitmap {
        var b = source
        if (o.cropLeft > 0 || o.cropTop > 0 || o.cropRight > 0 || o.cropBottom > 0) {
            val w = (b.width - o.cropLeft - o.cropRight).coerceAtLeast(1)
            val h = (b.height - o.cropTop - o.cropBottom).coerceAtLeast(1)
            b = Bitmap.createBitmap(b, o.cropLeft.coerceIn(0, b.width - 1), o.cropTop.coerceIn(0, b.height - 1), w.coerceAtMost(b.width - o.cropLeft.coerceIn(0, b.width - 1)), h.coerceAtMost(b.height - o.cropTop.coerceIn(0, b.height - 1)))
        }
        val max = o.maxWidth ?: defaultMax
        if (max != null && max > 0 && b.width > max) b = Bitmap.createScaledBitmap(b, max, (b.height.toLong() * max / b.width).toInt().coerceAtLeast(1), true)
        val turn = ((o.rotate % 360) + 360) % 360
        if (turn != 0 || o.flipHorizontal || o.flipVertical) {
            val m = Matrix()
            m.postScale(if (o.flipHorizontal) -1f else 1f, if (o.flipVertical) -1f else 1f)
            m.postRotate(turn.toFloat())
            b = Bitmap.createBitmap(b, 0, 0, b.width, b.height, m, true)
        }
        val out = Bitmap.createBitmap(b.width, b.height, Bitmap.Config.ARGB_8888)
        val canvas = Canvas(out)
        val paint = Paint(Paint.FILTER_BITMAP_FLAG)
        if (o.grayscale) paint.colorFilter = ColorMatrixColorFilter(ColorMatrix().apply { setSaturation(0f) })
        canvas.drawBitmap(b, 0f, 0f, paint)
        val margin = (out.height / 40f).coerceAtLeast(8f)
        o.watermarkImage?.let { uri ->
            decodeUri(context, uri)?.let { logo ->
                val w = (out.width / 5).coerceAtLeast(16)
                val scaled = Bitmap.createScaledBitmap(logo, w, (logo.height.toLong() * w / logo.width).toInt().coerceAtLeast(1), true)
                val (x, y) = place(o.corner, out.width, out.height, scaled.width.toFloat(), scaled.height.toFloat(), margin)
                canvas.drawBitmap(scaled, x, y, Paint(Paint.FILTER_BITMAP_FLAG).apply { alpha = 217 })
            }
        }
        o.watermarkText?.takeIf { it.isNotBlank() }?.let { text ->
            val p = Paint(Paint.ANTI_ALIAS_FLAG).apply {
                color = Color.WHITE; textSize = (out.height / 24f).coerceAtLeast(14f); typeface = Typeface.DEFAULT_BOLD
                setShadowLayer(textSize / 8, 0f, 0f, Color.argb(200, 0, 0, 0))
            }
            val bounds = Rect().also { p.getTextBounds(text, 0, text.length, it) }
            val (x, y) = place(o.corner, out.width, out.height, bounds.width().toFloat(), bounds.height().toFloat(), margin)
            canvas.drawText(text.trim(), x, y + bounds.height(), p)
        }
        return out
    }

    private fun place(c: Corner, w: Int, h: Int, ow: Float, oh: Float, m: Float): Pair<Float, Float> = when (c) {
        Corner.TOP_LEFT -> m to m
        Corner.TOP_RIGHT -> (w - ow - m) to m
        Corner.BOTTOM_LEFT -> m to (h - oh - m)
        Corner.CENTER -> ((w - ow) / 2) to ((h - oh) / 2)
        Corner.BOTTOM_RIGHT -> (w - ow - m) to (h - oh - m)
    }

    fun convert(context: Context, file: File, action: ConvertAction, o: ConvertOptions, work: File, name: String): File {
        val compress = action == ConvertAction.COMPRESS
        val format = Converter.extOf(name)
        // "Make smaller": light, medium or strong (the quality choice) sets the size and the JPEG quality.
        val cap = when (o.quality) { ConvertQuality.BEST -> 2560; ConvertQuality.SMALL -> 1280; else -> 1920 }
        val picture = edit(context, decode(file), o, if (compress) cap else null)
        val out = File(work, "result.$format")
        val quality = if (compress) when (o.quality) { ConvertQuality.BEST -> 75; ConvertQuality.SMALL -> 45; else -> 60 }
                      else when (o.quality) { ConvertQuality.BEST -> 95; ConvertQuality.SMALL -> 60; else -> 85 }
        when (format) {
            "jpg" -> FileOutputStream(out).use { flatten(picture).compress(Bitmap.CompressFormat.JPEG, quality, it) }
            "png" -> FileOutputStream(out).use { picture.compress(Bitmap.CompressFormat.PNG, 100, it) }
            "webp" -> FileOutputStream(out).use {
                val f = if (Build.VERSION.SDK_INT >= 30) Bitmap.CompressFormat.WEBP_LOSSY else @Suppress("DEPRECATION") Bitmap.CompressFormat.WEBP
                picture.compress(f, quality, it)
            }
            "bmp" -> writeBmp(flatten(picture), out)
            else -> throw ConvertException("Pictures can't be saved as ${format.uppercase()} here")
        }
        if (!out.exists() || out.length() == 0L) throw ConvertException("The picture could not be saved")
        return out
    }

    /** JPG and BMP have no transparency: transparent parts become white. */
    private fun flatten(b: Bitmap): Bitmap {
        if (!b.hasAlpha()) return b
        val out = Bitmap.createBitmap(b.width, b.height, Bitmap.Config.ARGB_8888)
        Canvas(out).apply { drawColor(Color.WHITE); drawBitmap(b, 0f, 0f, null) }
        return out
    }

    /** A 24-bit BMP (rows bottom to top, padded to 4 bytes). */
    private fun writeBmp(b: Bitmap, out: File) {
        val w = b.width; val h = b.height; val row = (w * 3 + 3) / 4 * 4
        val size = 54 + row * h
        val bytes = ByteArray(size)
        fun put32(at: Int, v: Int) { bytes[at] = v.toByte(); bytes[at + 1] = (v shr 8).toByte(); bytes[at + 2] = (v shr 16).toByte(); bytes[at + 3] = (v shr 24).toByte() }
        bytes[0] = 'B'.code.toByte(); bytes[1] = 'M'.code.toByte(); put32(2, size); put32(10, 54); put32(14, 40); put32(18, w); put32(22, h)
        bytes[26] = 1; bytes[28] = 24; put32(34, row * h); put32(38, 2835); put32(42, 2835)
        val pixels = IntArray(w)
        for (y in 0 until h) {
            b.getPixels(pixels, 0, w, 0, h - 1 - y, w, 1)
            var at = 54 + y * row
            for (x in 0 until w) { val c = pixels[x]; bytes[at++] = (c and 0xFF).toByte(); bytes[at++] = ((c shr 8) and 0xFF).toByte(); bytes[at++] = ((c shr 16) and 0xFF).toByte() }
        }
        out.writeBytes(bytes)
    }

    /** One page per picture, at the picture's own size (72 points per inch, so at most 1500 points on a side). */
    fun toPdf(context: Context, files: List<File>, inputs: List<ConvertInput>, work: File, name: String, job: ConverterJob): List<File> {
        val doc = PdfDocument()
        try {
            files.forEachIndexed { i, f ->
                if (job.cancelled) throw kotlinx.coroutines.CancellationException()
                val b = runCatching { decode(f) }.getOrElse { throw ConvertException("${inputs[i].name} is not a picture that can be read") }
                val scale = minOf(1f, 1500f / maxOf(b.width, b.height))
                val pw = (b.width * scale).toInt().coerceAtLeast(1); val ph = (b.height * scale).toInt().coerceAtLeast(1)
                val page = doc.startPage(PdfDocument.PageInfo.Builder(pw, ph, i + 1).create())
                page.canvas.drawBitmap(b, null, Rect(0, 0, pw, ph), Paint(Paint.FILTER_BITMAP_FLAG))
                doc.finishPage(page)
                b.recycle()
                android.os.Handler(android.os.Looper.getMainLooper()).post { job.report((i + 1f) / files.size) }
            }
            val out = File(work, "result.pdf")
            FileOutputStream(out).use { doc.writeTo(it) }
            return listOf(out)
        } finally { doc.close() }
    }

    /**
     * A picture inside a PDF or an Office file made smaller (Shrink): a JPEG at most Shrink.maxSide pixels on its longest
     * side, or a smaller PNG for a PNG. Null when it can't be read or would be too big for the phone's memory.
     */
    fun shrinkPicture(p: ShrinkPicture, level: ShrinkLevel): ByteArray? = try {
        val side = Shrink.maxSide(level)
        val longest = maxOf(p.width, p.height)
        val bitmap: Bitmap? = when (p.kind) {
            PictureKind.JPEG, PictureKind.PNG -> {
                var sample = 1
                while (longest / (sample * 2) >= side) sample *= 2
                BitmapFactory.decodeByteArray(p.data, 0, p.data.size, BitmapFactory.Options().apply { inSampleSize = sample })
            }
            PictureKind.GRAY, PictureKind.RGB -> {
                if (p.width.toLong() * p.height > 40_000_000) null
                else {
                    val step = if (p.kind == PictureKind.GRAY) 1 else 3
                    val colours = IntArray(p.width * p.height) { i ->
                        val at = i * step
                        if (step == 1) { val g = p.data[at].toInt() and 0xFF; Color.rgb(g, g, g) }
                        else Color.rgb(p.data[at].toInt() and 0xFF, p.data[at + 1].toInt() and 0xFF, p.data[at + 2].toInt() and 0xFF)
                    }
                    Bitmap.createBitmap(colours, p.width, p.height, Bitmap.Config.ARGB_8888)
                }
            }
        }
        bitmap?.let { full ->
            val big = maxOf(full.width, full.height)
            val fitted = if (big > side) Bitmap.createScaledBitmap(full, maxOf(1, full.width * side / big), maxOf(1, full.height * side / big), true) else full
            java.io.ByteArrayOutputStream().use { out ->
                if (p.kind == PictureKind.PNG) fitted.compress(Bitmap.CompressFormat.PNG, 100, out)
                else flatten(fitted).compress(Bitmap.CompressFormat.JPEG, Shrink.jpegQuality(level), out)
                out.toByteArray()
            }
        }
    } catch (e: OutOfMemoryError) { null } catch (e: RuntimeException) { null }
}
