@file:OptIn(ExperimentalMaterial3Api::class)

package com.nexonic.downloadmanager.ui

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.Handler
import android.os.Looper
import androidx.activity.compose.BackHandler
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.padding
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.outlined.Download
import androidx.compose.material.icons.outlined.Language
import androidx.compose.material.icons.outlined.Settings
import androidx.compose.material.icons.outlined.SwapHoriz
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Badge
import androidx.compose.material3.BadgedBox
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.Icon
import androidx.compose.material3.NavigationBar
import androidx.compose.material3.NavigationBarItem
import androidx.compose.material3.Scaffold
import androidx.compose.material3.SnackbarHost
import androidx.compose.material3.SnackbarHostState
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import com.nexonic.downloadmanager.Tab
import com.nexonic.downloadmanager.core.tr
import com.nexonic.downloadmanager.UiState
import com.nexonic.downloadmanager.browser.Browser
import com.nexonic.downloadmanager.browser.BrowserRules
import com.nexonic.downloadmanager.browser.Offer
import com.nexonic.downloadmanager.core.DownloadRequest
import com.nexonic.downloadmanager.core.Http
import com.nexonic.downloadmanager.core.Playlists
import com.nexonic.downloadmanager.core.Links
import com.nexonic.downloadmanager.core.VideoPages
import com.nexonic.downloadmanager.data.Downloads
import com.nexonic.downloadmanager.data.NewDownload
import com.nexonic.downloadmanager.data.Secrets
import com.nexonic.downloadmanager.data.Status

@Composable
fun App(ui: UiState, browser: Browser) {
    val items by Downloads.items.collectAsState()
    val snackbar = remember { SnackbarHostState() }
    val active = items.count { it.status == Status.DOWNLOADING || it.status == Status.QUEUED }

    LaunchedEffect(ui.message) {
        ui.message?.let { snackbar.showSnackbar(tr(it)); ui.message = null }
    }
    BackHandler(enabled = ui.tab != Tab.DOWNLOADS) {
        if (ui.tab == Tab.BROWSER && browser.view.canGoBack()) browser.back() else ui.tab = Tab.DOWNLOADS
    }

    Scaffold(
        snackbarHost = { SnackbarHost(snackbar) },
        bottomBar = {
            NavigationBar {
                NavigationBarItem(
                    selected = ui.tab == Tab.DOWNLOADS, onClick = { ui.tab = Tab.DOWNLOADS },
                    icon = {
                        BadgedBox(badge = { if (active > 0) Badge { Text("$active") } }) { Icon(Icons.Outlined.Download, null) }
                    },
                    label = { Text(tr("Downloads")) },
                )
                NavigationBarItem(
                    selected = ui.tab == Tab.BROWSER, onClick = { ui.tab = Tab.BROWSER; browser.startIfNeeded() },
                    icon = { Icon(Icons.Outlined.Language, null) }, label = { Text(tr("Browser")) },
                )
                NavigationBarItem(
                    selected = ui.tab == Tab.CONVERTER, onClick = { ui.tab = Tab.CONVERTER },
                    icon = {
                        val converting = com.nexonic.downloadmanager.convert.Converter.working
                        BadgedBox(badge = { if (converting > 0) Badge { Text("$converting") } }) { Icon(Icons.Outlined.SwapHoriz, null) }
                    },
                    label = { Text(tr("Converter")) },
                )
                NavigationBarItem(
                    selected = ui.tab == Tab.SETTINGS, onClick = { ui.tab = Tab.SETTINGS },
                    icon = { Icon(Icons.Outlined.Settings, null) }, label = { Text(tr("Settings")) },
                )
            }
        },
    ) { padding ->
        Box(Modifier.padding(padding)) {
            when (ui.tab) {
                Tab.DOWNLOADS -> DownloadsScreen(items, ui, onOpenBrowser = { ui.tab = Tab.BROWSER; browser.startIfNeeded() })
                Tab.BROWSER -> BrowserScreen(browser, ui)
                Tab.CONVERTER -> ConverterScreen { ui.message = it }
                Tab.SETTINGS -> SettingsScreen(browser) { ui.message = it }
            }
        }
    }

    // The widget's Add button: Android lets an app read the clipboard only once its window has the focus.
    val pasteContext = LocalContext.current
    LaunchedEffect(ui.pasteCopied) {
        if (!ui.pasteCopied) return@LaunchedEffect
        kotlinx.coroutines.delay(400)
        val clip = pasteContext.getSystemService(ClipboardManager::class.java)?.primaryClip
        val text = clip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(pasteContext)?.toString().orEmpty()
        ui.pasteCopied = false
        ui.addText = Links.split(text).joinToString("\n")
    }

    // A magnet link pasted or shared as text opens the Add Torrent window instead.
    LaunchedEffect(ui.addText) {
        val t = ui.addText?.trim()
        if (t != null && t.startsWith("magnet:?", true) && !t.contains('\n')) { ui.addText = null; ui.addTorrent = t }
        // A playlist or channel link lists its videos first, so you choose which ones to save.
        else if (t != null && !t.contains('\n') && Playlists.isPlaylist(t)) { ui.addText = null; ui.addPlaylist = t }
    }
    ui.addPlaylist?.let { link ->
        ProfileBatchSheet(link, onDismiss = { ui.addPlaylist = null }) { ui.message = it }
    }
    if (ui.showLibrary) MediaLibrarySheet(items, onDismiss = { ui.showLibrary = false }) { ui.message = it }
    if (ui.showFeeds) FeedsSheet(onDismiss = { ui.showFeeds = false })
    // A torrent found in an RSS feed opens in the Add Torrent window.
    val feedTorrent by Downloads.feedTorrent.collectAsState()
    LaunchedEffect(feedTorrent) {
        val t = feedTorrent ?: return@LaunchedEffect
        if (ui.addTorrent == null) { ui.addTorrent = t; Downloads.feedTorrent.value = null }
    }
    ui.addTorrent?.let { source ->
        key(source) {
            TorrentSheet(source) { msg -> ui.addTorrent = null; if (msg != null) ui.message = msg }
        }
    }

    if (ui.addOffer != null || ui.addText != null) {
        key(ui.addOffer, ui.addText) {
            AddDownloadSheet(
                given = ui.addOffer,
                text = ui.addText,
                onDone = { msg ->
                    ui.addOffer = null; ui.addText = null
                    if (msg != null) ui.message = msg
                },
                onTorrent = { source -> ui.addOffer = null; ui.addText = null; ui.addTorrent = source },
            )
        }
    }

    ui.longPress?.let { (offer, image) ->
        val context = LocalContext.current
        AlertDialog(
            onDismissRequest = { ui.longPress = null },
            title = { Text(tr(if (image) "Image" else "Link"), maxLines = 1) },
            text = { Text(offer.url, maxLines = 4) },
            confirmButton = {
                TextButton(onClick = {
                    ui.longPress = null
                    if (BrowserRules.isTorrentDownload(offer.url, offer.mime)) ui.addTorrent = offer.url
                    else ui.addOffer = offer
                }) { Text(tr(if (image) "Download image" else "Download link")) }
            },
            dismissButton = {
                TextButton(onClick = {
                    ui.longPress = null
                    copy(context, offer.url)
                    ui.message = "Link copied"
                }) { Text(tr("Copy link")) }
            },
        )
    }

    ui.detailId?.let { id ->
        items.firstOrNull { it.id == id }?.let { item ->
            DetailSheet(item, onDismiss = { ui.detailId = null }, onConvert = { uri ->
                ui.detailId = null
                com.nexonic.downloadmanager.convert.Converter.incoming.add(com.nexonic.downloadmanager.convert.ConvertInput(uri, item.fileName))
                ui.tab = Tab.CONVERTER
            }) { ui.message = it }
        }
            ?: run { ui.detailId = null }
    }
}

fun copy(context: Context, text: String) {
    context.getSystemService(ClipboardManager::class.java)?.setPrimaryClip(ClipData.newPlainText(tr("link"), text))
}

/** Adds a browser download without asking (when "Ask before downloading" is off). */
fun quickAdd(offer: Offer, message: (String) -> Unit) {
    val main = Handler(Looper.getMainLooper())
    Thread {
        val videoSite = VideoPages.isVideoSite(offer.url)
        val req = DownloadRequest(offer.url, offer.cookies, offer.referer, offer.userAgent)
        val probe = if (videoSite) null else runCatching { Http.probe(req) }.getOrNull()
        val isVideo = videoSite || VideoPages.isWebPage(probe?.contentType)
        Downloads.add(
            NewDownload(
                url = offer.url,
                fileName = if (isVideo) VideoPages.AUTO_NAME else (probe?.fileName ?: offer.fileName ?: "download"),
                size = if (isVideo) null else (probe?.size ?: offer.size.takeIf { it >= 0 }),
                resumable = if (isVideo) false else (probe?.resumable ?: false),
                referer = offer.referer,
                userAgent = offer.userAgent,
                secrets = Secrets(cookies = offer.cookies),
                mime = if (isVideo) null else (probe?.contentType ?: offer.mime),
                quality = offer.quality,
                video = if (isVideo) VideoPages.best else null,
            ),
            startNow = true,
        )
        main.post { message("Download started") }
    }.start()
}
