package com.nexonic.downloadmanager.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class RulesTest {
    @Test fun planSplitsIntoEqualSegments() {
        val s = SegmentPlanner.plan(10L * 1024 * 1024, 8)
        assertEquals(8, s.size)
        assertEquals(0L, s.first().start)
        assertEquals(10L * 1024 * 1024 - 1, s.last().end)
        for (i in 1 until s.size) assertEquals(s[i - 1].end + 1, s[i].start)
    }

    @Test fun planKeepsSegmentsAtLeastHalfAMegabyte() {
        assertEquals(2, SegmentPlanner.plan(1024L * 1024, 32).size)
        assertEquals(1, SegmentPlanner.plan(1000, 8).size)
        assertEquals(-1L, SegmentPlanner.plan(null, 8).single().end)
    }

    @Test fun splitLargestHalvesTheRemainingBytes() {
        val segs = SegmentPlanner.plan(8L * 1024 * 1024, 2)
        segs[0].written = segs[0].length
        val (index, newEnd, added) = SegmentPlanner.splitLargest(segs, 2)!!
        assertEquals(1, index)
        assertEquals(newEnd + 1, added.start)
        assertEquals(segs[1].end, added.end)
        segs[1].written = segs[1].length - 1000
        assertNull(SegmentPlanner.splitLargest(segs, 3))
    }

    @Test fun fileNamesAreSafe() {
        assertEquals("a_b_c.txt", FileNames.sanitize("a/b\\c.txt"))
        // A right-to-left mark would show "invoice\u202Efdp.exe" as "invoiceexe.pdf".
        assertEquals("invoice_fdp.exe", FileNames.sanitize("invoice\u202Efdp.exe"))
        assertEquals("a_b_c_.txt", FileNames.sanitize("a\u200Fb\u2066c\u061C.txt"))
        assertEquals("\u06A9\u062A\u0627\u0628.pdf", FileNames.sanitize("\u06A9\u062A\u0627\u0628.pdf"))
        FileNames.sanitize("../../passwd").let { assertFalse(it.contains("/") || it.startsWith(".")) }
        assertFalse(FileNames.sanitize("..hidden").startsWith("."))
        assertEquals("download", FileNames.sanitize("   "))
        assertTrue(FileNames.sanitize("x".repeat(300) + ".zip").let { it.length <= 200 && it.endsWith(".zip") })
        // Multi-byte names fit the 255-byte file-system limit, keep the extension and never split a character.
        FileNames.sanitize("\u4E2D".repeat(150) + ".mp4").let { assertTrue(it.toByteArray().size <= FileNames.MAX_NAME_BYTES && it.endsWith(".mp4")) }
        FileNames.sanitize("\uD83D\uDE00".repeat(80) + ".ZIP").let {
            assertTrue(it.toByteArray().size <= FileNames.MAX_NAME_BYTES && it.endsWith(".ZIP") && !it.contains('\uFFFD'))
            assertEquals(0, it.removeSuffix(".ZIP").length % 2)
        }
        assertEquals("short.pdf", FileNames.sanitize("short.pdf"))
    }

    @Test fun contentDispositionPrefersTheEncodedName() {
        assertEquals("résumé.pdf", FileNames.fromContentDisposition("attachment; filename=\"x.pdf\"; filename*=UTF-8''r%C3%A9sum%C3%A9.pdf"))
        assertEquals("plain.zip", FileNames.fromContentDisposition("attachment; filename=\"plain.zip\""))
        assertEquals("evil", FileNames.fromContentDisposition("attachment; filename=\"../evil\"")?.trimStart('_'))
        assertNull(FileNames.fromContentDisposition(null))
        // A ';' inside a quoted name is part of the name; ISO-8859-1 names are read as such; "+" stays "+".
        assertEquals("Report; final.pdf", FileNames.fromContentDisposition("attachment; filename=\"Report; final.pdf\""))
        // Names as servers really send them: UTF-8 read as Latin-1, %-escapes and MIME encoded words.
        val garbled = String("گزارش.pdf".toByteArray(Charsets.UTF_8), Charsets.ISO_8859_1)
        assertEquals("گزارش.pdf", FileNames.fromContentDisposition("attachment; filename=\"$garbled\""))
        assertEquals("отчёт 2026.zip", FileNames.fromContentDisposition("attachment; filename=\"%D0%BE%D1%82%D1%87%D1%91%D1%82%202026.zip\""))
        assertEquals("报告.docx", FileNames.fromContentDisposition("attachment; filename=\"=?UTF-8?B?5oql5ZGKLmRvY3g=?=\""))
        assertEquals("café.txt", FileNames.fromContentDisposition("attachment; filename=\"=?ISO-8859-1?Q?caf=E9.txt?=\""))
        assertEquals("résumé.pdf", FileNames.fromContentDisposition("attachment; filename=\"résumé.pdf\""))
        assertEquals("100% done.txt", FileNames.fromContentDisposition("attachment; filename=\"100% done.txt\""))
        assertEquals("résumé.pdf", FileNames.fromContentDisposition("attachment; filename*=ISO-8859-1''r%E9sum%E9.pdf"))
        assertEquals("a+b.txt", FileNames.fromContentDisposition("attachment; filename*=UTF-8''a+b.txt"))
        assertEquals("good.bin", FileNames.fromContentDisposition("attachment; filename=\"\"; filename=good.bin"))
        assertNull(FileNames.fromContentDisposition("attachment"))
    }

    @Test fun namesFromLinksAndUniqueNames() {
        assertEquals("file name.mp4", FileNames.fromUrl("https://x.com/a/file%20name.mp4?sig=1"))
        assertEquals("x.com", FileNames.fromUrl("https://x.com/"))
        val taken = setOf("a.zip", "a (1).zip")
        assertEquals("a (2).zip", FileNames.unique("a.zip") { it in taken })
    }

    @Test fun categories() {
        assertEquals(FileCategory.VIDEO, FileCategory.of("clip.MP4"))
        assertEquals(FileCategory.PROGRAMS, FileCategory.of("app.apk"))
        assertEquals(FileCategory.OTHER, FileCategory.of("noext"))
        assertNull(FileCategory.OTHER.folder)
    }

    @Test fun linksAreSplitAndUnwrapped() {
        val l = Links.split("https://a.com/1.zip, https://b.com/2.zip\nftp://no javascript:alert(1) https://a.com/1.zip")
        assertEquals(listOf("https://a.com/1.zip", "https://b.com/2.zip"), l)
        assertEquals("https://img.com/p.jpg", Links.unwrap("https://www.google.com/imgres?imgurl=https%3A%2F%2Fimg.com%2Fp.jpg&tbnid=1"))
        assertEquals("https://x.org/", Links.unwrap("https://l.facebook.com/l.php?u=https%3A%2F%2Fx.org%2F&h=1"))
        assertEquals("https://www.google.com/imgres?imgurl=javascript:x", Links.unwrap("https://www.google.com/imgres?imgurl=javascript:x"))
        assertEquals("https://drive.usercontent.google.com/download?id=1AbCdEfGhIjKlMn&export=download&confirm=t",
            Links.unwrap("https://drive.google.com/file/d/1AbCdEfGhIjKlMn/view?usp=sharing"))
        assertEquals("https://drive.usercontent.google.com/download?id=1AbCdEfGhIjKlMn&export=download&confirm=t&resourcekey=0-x",
            Links.unwrap("https://drive.google.com/open?id=1AbCdEfGhIjKlMn&resourcekey=0-x"))
        assertEquals("https://docs.google.com/spreadsheets/d/1AbCdEfGhIjKlMn/export?format=xlsx",
            Links.unwrap("https://docs.google.com/spreadsheets/d/1AbCdEfGhIjKlMn/edit#gid=0"))
        assertEquals("https://www.dropbox.com/scl/fi/abc/f.zip?rlkey=k&dl=1", Links.unwrap("https://www.dropbox.com/scl/fi/abc/f.zip?rlkey=k&dl=0"))
        assertEquals("https://raw.githubusercontent.com/u/r/main/a/b.txt", Links.unwrap("https://github.com/u/r/blob/main/a/b.txt"))
        assertEquals("https://drive.google.com/drive/folders/abc", Links.unwrap("https://drive.google.com/drive/folders/abc"))
    }

    @Test fun credentialsOnlyGoToTheSameSite() {
        assertTrue(Net.sameSite("https://a.com/x", "https://A.com:443/y"))
        assertFalse(Net.sameSite("https://cdn.a.com/x", "https://a.com/y"))
        assertFalse(Net.sameSite("http://a.com/x", "https://a.com/y"))
        assertFalse(Net.sameSite("https://a.com:8443/x", "https://a.com/y"))
        assertFalse(Net.sameSite("https://a.com/x", "http://a.com/y")) // other port
        assertTrue(Net.sameSite("http://a.com:80/x", "http://a.com/y"))
    }

    @Test fun rangesAndVersions() {
        assertTrue(Net.rangeMatches("bytes 5-9/10", 5, 10))
        assertFalse(Net.rangeMatches("bytes 0-9/10", 5, 10))
        assertFalse(Net.rangeMatches("bytes 5-9/11", 5, 10))
        assertFalse(Net.rangeMatches(null, 0, 10))
        assertEquals(12345L, Net.totalFromContentRange("bytes 0-0/12345"))
        assertEquals("\"abc\"", Net.validator("\"abc\"", "Mon"))
        assertEquals("Mon", Net.validator("W/\"weak\"", "Mon"))
        assertFalse(Net.sameVersion(null, "x"))
        assertFalse(Net.sameVersion("x", null))
        assertFalse(Net.sameVersion(null, null))
        assertTrue(Net.sameVersion("x", "x"))
        assertFalse(Net.sameVersion("x", "y"))
    }

    @Test fun mediaDetection() {
        assertTrue(Media.isMedia("https://v.com/a.mp4", null, -1))
        assertTrue(Media.isMedia("https://v.com/play?id=1", "video/mp4", 5_000_000))
        assertFalse(Media.isMedia("https://v.com/a.m3u8", "application/vnd.apple.mpegurl", -1))
        assertFalse(Media.isMedia("https://v.com/a.mp4", "video/mp4", 1000))
        assertFalse(Media.isMedia("blob:https://v.com/1", "video/mp4", -1))
        assertTrue(Media.isStream("https://v.com/master.m3u8"))
        assertTrue(Media.isStream("https://v.com/manifest.mpd?t=1"))
        assertTrue(Media.isStream("https://v.com/chunk.m4s"))
        assertTrue(Media.isStream("https://v.com/seg.ts"))
        assertFalse(Media.isStream("https://v.com/video.mp4"))
        assertTrue(Media.looksDownloadable("https://x.com/setup.apk?x=1"))
        assertFalse(Media.looksDownloadable("https://x.com/page.html"))
    }

    @Test fun batchPatterns() {
        assertEquals(listOf("f01.jpg", "f02.jpg", "f03.jpg"), BatchPattern.expand("f[01-03].jpg"))
        assertEquals(listOf("a", "b", "c").map { "x$it" }, BatchPattern.expand("x[a-c]"))
        assertEquals(4, BatchPattern.expand("[1-2]-[1-2]").size)
        // A number too long for a link is left as typed (it used to crash the add-download sheet while typing).
        assertEquals(listOf("x[0199999999999999999999-10].jpg"), BatchPattern.expand("x[0199999999999999999999-10].jpg"))
        // Two big ranges stop at the limit at once instead of making every combination first.
        val started = System.nanoTime()
        assertEquals(2000, BatchPattern.expand("x[1-1000]-[1-1000]", 2000).size)
        assertTrue((System.nanoTime() - started) / 1_000_000 < 1000)
        assertEquals(10_000, BatchPattern.expand("[1-99999]").size)
    }

    @Test fun formatting() {
        assertEquals("1.5 MB", Format.size(1536L * 1024))
        assertEquals("2m 5s", Format.eta(125))
        assertEquals("more than 99 days", Format.eta(100L * 86400))
    }

    @Test fun linksFromDesktopQrCodes() {
        val l = Links.fromNexonicLink("nexonic://add?url=https%3A%2F%2Fexample.com%2Fa.zip&url=https%3A%2F%2Fexample.com%2Fb.iso&url=file%3A%2F%2F%2Fetc%2Fpasswd&x=1")
        assertEquals(listOf("https://example.com/a.zip", "https://example.com/b.iso"), l)
        assertTrue(Links.fromNexonicLink("https://example.com/?url=https%3A%2F%2Fx.com%2Fa").isEmpty())
        assertTrue(Links.fromNexonicLink("nexonic://add").isEmpty())
    }

    @Test fun searchEngines() {
        assertEquals("https://duckduckgo.com/?q=nexonic+download", SearchEngines.url(null, " nexonic download "))
        assertEquals("https://www.google.com/search?q=a%26b", SearchEngines.url("google", "a&b"))
        assertEquals("DuckDuckGo", SearchEngines.of("unknown").name)
        assertEquals(6, SearchEngines.all.map { it.id }.distinct().size)
    }

    @Test fun bookmarksKeepOnePerAddressNewestFirst() {
        var list = Bookmarks.add(emptyList(), "https://a.com/", "A")
        list = Bookmarks.add(list, "https://b.com/", "")
        list = Bookmarks.add(list, "https://a.com/", "A again")
        list = Bookmarks.add(list, "javascript:alert(1)", "bad")
        assertEquals(listOf("https://a.com/", "https://b.com/"), list.map { it.url })
        assertEquals("https://b.com/", list[1].title)
        val back = Bookmarks.parse(Bookmarks.format(list) + "not a link\tx\n")
        assertEquals(list, back)
        assertTrue(Bookmarks.remove(list, "https://a.com/").none { it.url == "https://a.com/" })
        assertEquals("", Bookmarks.format(emptyList()))
    }
}
