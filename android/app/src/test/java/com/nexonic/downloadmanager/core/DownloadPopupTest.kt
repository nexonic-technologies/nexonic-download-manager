package com.nexonic.downloadmanager.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class DownloadPopupTest {
    @Test fun fileLinksGetThePopUp() {
        assertEquals("https://example.com/files/setup.exe", DownloadPopup.fileLink("https://example.com/files/setup.exe"))
        assertEquals("https://cdn.example.com/a/report.pdf?token=1", DownloadPopup.fileLink(" https://cdn.example.com/a/report.pdf?token=1 "))
        assertEquals("https://example.com/v/clip.mp4", DownloadPopup.fileLink("https://example.com/v/clip.mp4"))
    }

    @Test fun pagesStreamsAndTorrentsOpenTheApp() {
        assertNull(DownloadPopup.fileLink("https://example.com/"))
        assertNull(DownloadPopup.fileLink("https://example.com/blog/post"))
        assertNull(DownloadPopup.fileLink("https://example.com/live/index.m3u8"))
        assertNull(DownloadPopup.fileLink("https://example.com/linux.iso.torrent"))
        assertNull(DownloadPopup.fileLink("magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567"))
        assertNull(DownloadPopup.fileLink("https://www.youtube.com/playlist?list=PL0123456789"))
    }

    @Test fun qrLinksFromTheDesktopApp() {
        assertEquals(listOf("https://example.com/a.zip", "https://example.com/b.zip"),
            DownloadPopup.qrLinks("nexonic://add?url=https%3A%2F%2Fexample.com%2Fa.zip&url=https%3A%2F%2Fexample.com%2Fb.zip"))
        assertTrue(DownloadPopup.qrLinks("nexonic://add?url=https%3A%2F%2Fexample.com%2Fx.torrent").isEmpty())
        assertTrue(DownloadPopup.qrLinks("https://example.com/a.zip").isEmpty())
    }
}
