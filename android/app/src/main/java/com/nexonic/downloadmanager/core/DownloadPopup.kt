package com.nexonic.downloadmanager.core

import com.nexonic.downloadmanager.torrent.TorrentPreview

/**
 * Which links opened in Nexonic from another app get the download pop-up (a small window over that app) instead of
 * the whole app. Web pages, streams, torrents and playlists always open the full app.
 */
object DownloadPopup {
    /** A link to a file opened with Nexonic ("Open with"), or null when it is a page or needs the full app. */
    fun fileLink(url: String): String? = url.trim().takeIf {
        Links.isWebLink(it) && Media.looksDownloadable(it) && !Media.isStream(it) &&
            !TorrentPreview.isTorrent(it) && !Playlists.isPlaylist(it)
    }

    /** The links of a nexonic://add?url=… link (a QR code from the desktop app) the pop-up can take, or none. */
    fun qrLinks(url: String): List<String> =
        Links.fromNexonicLink(url).takeIf { l -> l.none { TorrentPreview.isTorrent(it) || Playlists.isPlaylist(it) } }.orEmpty()
}
