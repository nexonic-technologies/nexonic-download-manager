package com.nexonic.downloadmanager.convert

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

class ConverterTest {
    @Test fun filesAreSortedAndOfferTheirFormats() {
        assertEquals(ConvertKind.VIDEO, Converter.kindOf("Clip.MP4"))
        assertEquals(ConvertKind.PDF, Converter.kindOf("a.pdf"))
        assertEquals(ConvertKind.OTHER, Converter.kindOf("setup.apk"))
        val mp3 = Converter.targetsFor("song.mp3").map { it.format }
        assertFalse("mp3" in mp3)
        assertTrue("flac" in mp3)
        val video = Converter.targetsFor("clip.mkv").map { it.format }
        assertTrue("mp4" in video && "mp3" in video && "gif" in video)
        assertFalse("mkv" in video)
        assertEquals(listOf("txt", "docx", "xlsx"), Converter.targetsFor("a.pdf").map { it.format })
    }

    @Test fun jobsAreRoutedAndNamed() {
        assertEquals(ConvertAction.PDF_TO_WORD, Converter.route(ConvertAction.CONVERT, "a.pdf", "docx"))
        assertEquals(ConvertAction.IMAGES_TO_PDF, Converter.route(ConvertAction.CONVERT, "a.png", "pdf"))
        assertEquals(ConvertAction.CONVERT, Converter.route(ConvertAction.CONVERT, "a.mp4", "mp3"))
        assertEquals("clip.mp4", Converter.resultName(ConvertAction.CONVERT, "clip.mkv", "mp4-hevc"))
        assertEquals("clip (small).mp4", Converter.resultName(ConvertAction.COMPRESS, "clip.mkv", ""))
        assertEquals("song (part).flac", Converter.resultName(ConvertAction.TRIM, "song.flac", ""))
        assertEquals("a (merged).pdf", Converter.resultName(ConvertAction.PDF_MERGE, "a.pdf", "pdf"))
        assertEquals(listOf(1, 2, 3, 5), Converter.parsePages("1-3, 5", 9))
        assertEquals(listOf(8, 9), Converter.parsePages("8-", 9))
        assertEquals(90_000L, Converter.timeMs("1:30"))
        assertEquals(null, Converter.timeMs("x"))
    }

    @Test(expected = ConvertException::class) fun pagesOutsideThePdfAreRefused() { Converter.parsePages("10", 9) }

    @Test fun ffmpegCommands() {
        val info = FfmpegEngine.Info(60.0, "h264", "aac", 1920, 1080)
        val mp3 = FfmpegEngine.arguments(ConvertAction.CONVERT, listOf(File("/x/in0.mp4")), File("/x/out/result.mp3"),
            ConvertOptions(format = "mp3", volume = 150, speed = 3f, mono = true), listOf(info))
        assertEquals(listOf("-hide_banner", "-nostdin", "-n"), mp3.take(3))
        assertTrue(mp3.contains("libmp3lame"))
        assertEquals("volume=1.5,atempo=2,atempo=1.5", mp3[mp3.indexOf("-af") + 1])
        assertEquals("1", mp3[mp3.indexOf("-ac") + 1])
        assertTrue(mp3.contains("file:/x/in0.mp4"))
        val ring = FfmpegEngine.arguments(ConvertAction.CONVERT, listOf(File("/x/a.mp3")), File("/x/out/result.m4r"), ConvertOptions(format = "m4r"), listOf(info))
        assertEquals("40", ring[ring.indexOf("-t") + 1])
        assertEquals("ipod", ring[ring.indexOf("-f") + 1])
        val gif = FfmpegEngine.arguments(ConvertAction.CONVERT, listOf(File("/x/a.mp4")), File("/x/out/result.gif"), ConvertOptions(format = "gif"), listOf(info))
        assertTrue(gif[gif.indexOf("-vf") + 1].startsWith("fps=12,scale='min(480,iw)':-2"))
        val mkv = FfmpegEngine.arguments(ConvertAction.CONVERT, listOf(File("/x/a.mp4")), File("/x/out/result.mkv"), ConvertOptions(format = "mkv"), listOf(info))
        assertEquals("copy", mkv[mkv.indexOf("-c") + 1])
        val parsed = FfmpegEngine.parseInfo("  Duration: 00:01:02.50, start: 0\n  Stream #0:0: Video: h264 (High), yuv420p, 1280x720, 30 fps\n  Stream #0:1: Audio: aac (LC), 44100 Hz\n")
        assertEquals(62.5, parsed.duration!!, 0.001)
        assertEquals(1280, parsed.width)
        assertEquals("aac", parsed.audio)
        assertEquals(12.5, FfmpegEngine.parseProgress("out_time_us=12500000")!!, 0.001)
    }

    @Test fun subtitlesAreRead() {
        val srt = Media3Engine.parseSubtitles("1\n00:00:01,500 --> 00:00:03,000\n<i>Hello</i>\nthere\n\n2\n00:01:02,000 --> 00:01:04,250\nBye\n")
        assertEquals(2, srt.size)
        assertEquals(1_500_000L, srt[0].first)
        assertEquals("Hello\nthere", srt[0].third)
        val ass = Media3Engine.parseSubtitles("[Script Info]\n\n[Events]\nDialogue: 0,0:00:02.00,0:00:04.50,Default,,0,0,0,,{\\b1}Bold{\\b0}, with comma\\NNext\n")
        assertEquals("Bold, with comma\nNext", ass.single().third)
    }

    @Test fun pdfWordsBecomeRows() {
        val rows = PdfEngine.rows(listOf(
            PdfEngine.Word("Name", 10f, 40f, 90f, 100f), PdfEngine.Word("Price", 200f, 230f, 90.5f, 100.5f),
            PdfEngine.Word("Apple", 10f, 40f, 110f, 120f), PdfEngine.Word("pie", 43f, 60f, 110f, 120f), PdfEngine.Word("3.50", 200f, 224f, 110f, 120f),
        ))
        assertEquals(listOf(listOf("Name", "Price"), listOf("Apple pie", "3.50")), rows)
    }

    @Test fun partsAreKeptOrTakenOut() {
        val keep = Converter.keepSegments(listOf(MediaPart(50_000, 70_000), MediaPart(10_000, 20_000), MediaPart(15_000, 30_000)), false, 100_000)
        assertEquals(listOf(MediaPart(10_000, 30_000), MediaPart(50_000, 70_000)), keep)
        val rest = Converter.keepSegments(listOf(MediaPart(0, 10_000), MediaPart(40_000, 60_000)), true, 100_000)
        assertEquals(listOf(MediaPart(10_000, 40_000), MediaPart(60_000, 100_000)), rest)
        assertEquals(emptyList<MediaPart>(), Converter.keepSegments(listOf(MediaPart(0, 100_000)), true, 100_000))
        assertEquals("clip (edited).mp4", Converter.resultName(ConvertAction.CUT, "clip.mkv", ""))
        assertEquals("song (edited).flac", Converter.resultName(ConvertAction.CUT, "song.flac", ""))
    }

    @Test fun piecesFollowMinutesOrTimes() {
        assertEquals(listOf(0L, 60_000L, 120_000L), Converter.splitSegments(150_000, 1.0, emptyList()).map { it.startMs })
        assertEquals(listOf(MediaPart(0, 30_000), MediaPart(30_000, 100_000)), Converter.splitSegments(100_000, 0.0, Converter.parseTimes("0:30, 3:00")))
        assertEquals(listOf(30_000L, 90_000L), Converter.parseTimes("1:30 0:30, 1:30"))
        assertTrue(Converter.splitSegments(100_000, 0.0, emptyList()).isEmpty())
    }

    @Test fun pageRangesBecomeFiles() {
        assertEquals(listOf(listOf(1, 2), listOf(3, 4), listOf(5)), Converter.parseRanges(null, 2, 5))
        assertEquals(listOf(listOf(1, 2, 3), listOf(4, 5, 6)), Converter.parseRanges("1-3, 4-", 0, 6))
        assertEquals(3, Converter.parseRanges("", 0, 3).size)
        assertEquals(ConvertAction.TEXT_TO_PDF, Converter.route(ConvertAction.CONVERT, "notes.txt", "pdf"))
        assertEquals("a (combined).docx", Converter.resultName(ConvertAction.COMBINE, "a.pdf", "docx"))
    }
}
