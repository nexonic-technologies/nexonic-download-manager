package com.nexonic.downloadmanager.core

import java.net.URI

/** One stream the video engine found on a page (a simplified yt-dlp format). */
data class StreamFormat(
    val height: Int,
    val hasVideo: Boolean,
    val hasAudio: Boolean,
    val ext: String?,
    val size: Long?,
)

/** A quality the user can pick in the download window. */
data class VideoChoice(
    val label: String,
    /** yt-dlp format selector. */
    val selector: String,
    /** File extension of the result. */
    val ext: String,
    val size: Long?,
    val audioOnly: Boolean = false,
)

/** Rules for links that are video pages (YouTube, Facebook, Instagram…), the same idea as the desktop apps. */
object VideoPages {
    /** Name of a video added without reading its page first; the finished file is named after the video. */
    const val AUTO_NAME = "video.mp4"

    /** Best quality, for video links added several at a time. */
    val best = VideoChoice("Best quality", "bv*[ext=mp4]+ba[ext=m4a]/bv*+ba/b", "mp4", null)
    private val hosts = listOf(
        "youtube.com", "youtu.be", "facebook.com", "fb.watch", "fb.com", "instagram.com", "tiktok.com",
        "twitter.com", "x.com", "vimeo.com", "dailymotion.com", "dai.ly", "reddit.com", "redd.it", "twitch.tv",
        "threads.net", "threads.com", "pinterest.com", "pin.it", "linkedin.com", "snapchat.com", "bilibili.com",
        "soundcloud.com", "bandcamp.com", "streamable.com", "rumble.com", "ok.ru", "vk.com", "likee.video",
    )

    private fun host(url: String): String? =
        runCatching { URI(url.trim()).host?.lowercase()?.removePrefix("www.")?.removePrefix("m.") }.getOrNull()

    /** True for links to sites whose pages hold a video (not a file), so the video engine reads them. */
    fun isVideoSite(url: String): Boolean {
        val h = host(url) ?: return false
        return hosts.any { h == it || h.endsWith(".$it") }
    }

    /**
     * A page on a video site that is one video. On the big sites, where the addresses of videos are known, a profile,
     * channel, playlist, feed or search is not: the video engine would save everything on it. On other video sites any
     * page but the home page may hold one.
     */
    fun isVideoPage(url: String): Boolean {
        if (!isVideoSite(url)) return false
        val h = host(url) ?: return false
        val u = runCatching { URI(url.trim()) }.getOrNull() ?: return false
        val path = u.rawPath.orEmpty()
        val known = oneVideo.entries.firstOrNull { (site, _) -> h == site || h.endsWith(".$site") }
        if (known != null) return known.value.containsMatchIn(if (u.rawQuery.isNullOrEmpty()) path else "$path?${u.rawQuery}")
        return path.trim('/').isNotEmpty() || !u.rawQuery.isNullOrEmpty()
    }

    /** The addresses that are one video, on the sites whose other pages list many (the same rules as extension/posts.js). */
    private val oneVideo = mapOf(
        "youtube.com" to Regex("""^/watch(_popup)?\?(.*&)?v=[\w-]{3,}|^/(shorts|live|embed|v|e)/[\w-]{3,}"""),
        "youtu.be" to Regex("""^/[\w-]{3,}"""),
        "instagram.com" to Regex("""^/([^/]+/)?(p|reel|reels|tv)/(?!audio/)[\w-]{5,}|^/stories/(?!highlights/)[\w.]+/\d{6,}|^/share/"""),
        "vm.tiktok.com" to Regex("""^/\w{4,}"""),
        "vt.tiktok.com" to Regex("""^/\w{4,}"""),
        "tiktok.com" to Regex("""^/@[\w.-]*/(video|photo)/\d{8,}|^/v/\d{8,}|^/t/\w+"""),
        "x.com" to Regex("""^/([^/]+|i/web)/status(es)?/\d{5,}|^/i/broadcasts/\w+"""),
        "twitter.com" to Regex("""^/([^/]+|i/web)/status(es)?/\d{5,}|^/i/broadcasts/\w+"""),
        "threads.net" to Regex("""^/@[\w.]+/post/|^/t/"""),
        "threads.com" to Regex("""^/@[\w.]+/post/|^/t/"""),
    )

    /** A link that answered with a web page instead of a file. */
    fun isWebPage(contentType: String?): Boolean {
        val t = contentType?.substringBefore(';')?.trim()?.lowercase() ?: return false
        return t == "text/html" || t == "application/xhtml+xml"
    }

    /** Quality choices for the download window: each resolution once, best first, then sound only. */
    fun choices(formats: List<StreamFormat>, maxChoices: Int = 6): List<VideoChoice> {
        val bestAudio = formats.filter { it.hasAudio && !it.hasVideo }
            .maxByOrNull { (if (it.ext == "m4a") 1L shl 40 else 0L) + (it.size ?: 0) }
        val heights = formats.filter { it.hasVideo && it.height > 0 }.map { it.height }.distinct().sortedDescending()
        val out = mutableListOf<VideoChoice>()
        for (h in heights.take(maxChoices)) {
            val video = formats.filter { it.hasVideo && it.height == h }
                .maxByOrNull { (if (it.ext == "mp4") 1L shl 40 else 0L) + (it.size ?: 0) }
            val size = when {
                video?.size == null -> null
                video.hasAudio -> video.size
                else -> video.size + (bestAudio?.size ?: 0)
            }
            out += VideoChoice(
                label = label(h),
                selector = "bv*[height<=$h][ext=mp4]+ba[ext=m4a]/bv*[height<=$h]+ba/b[height<=$h]/b",
                ext = "mp4",
                size = size,
            )
        }
        if (out.isEmpty()) out += VideoChoice("Best quality", "bv*+ba/b", "mp4", formats.firstOrNull { it.hasVideo && it.hasAudio }?.size)
        if (bestAudio != null || formats.any { it.hasAudio }) {
            val audioExt = if (bestAudio?.ext == "m4a" || bestAudio == null) "m4a" else bestAudio.ext ?: "m4a"
            out += VideoChoice("Sound only (${audioExt.uppercase()})", "ba[ext=m4a]/ba/b", audioExt, bestAudio?.size, audioOnly = true)
        }
        return out
    }

    /**
     * Engine options that fetch several pieces of a video at once. YouTube gives each picture and sound as one long file
     * over one connection: asked for in pieces of 10 MB, several arrive together. The choice itself stays the same (the
     * engine's own order, with pieces before the plain file). A piece that can't be fetched stops the download, which goes
     * on from there later: by default the engine would leave it out and call the broken video finished.
     */
    fun pieces(url: String, audioOnly: Boolean): List<Pair<String, String?>> {
        val host = runCatching { java.net.URI(url).host?.lowercase() }.getOrNull().orEmpty()
        val youTube = listOf("youtube.com", "youtu.be", "youtube-nocookie.com").any { host == it || host.endsWith(".$it") }
        val parallel = listOf<Pair<String, String?>>("--concurrent-fragments" to "8")
        return if (audioOnly || !youTube) parallel else parallel + listOf(
            "--extractor-args" to "youtube:formats=duplicate",
            "-S" to "lang,quality,res,fps,hdr:12,vcodec,channels,acodec,size,br,asr,proto:http_dash_segments",
            "--abort-on-unavailable-fragments" to null,
        )
    }

    fun label(height: Int): String = when {
        height >= 4320 -> "8K (${height}p)"
        height >= 2160 -> "4K (${height}p)"
        height >= 1440 -> "2K (${height}p)"
        height >= 1080 -> "Full HD (${height}p)"
        height >= 720 -> "HD (${height}p)"
        else -> "${height}p"
    }

    /** A file name from the video title, with the right extension. */
    fun fileName(title: String?, ext: String): String {
        val base = FileNames.sanitize((title ?: "video").take(120)).ifBlank { "video" }.removeSuffix(".$ext")
        return "$base.$ext"
    }

    /** Links that only redirect to the real video page (Facebook share links, fb.watch). */
    fun isShareLink(url: String): Boolean {
        val u = runCatching { URI(url.trim()) }.getOrNull() ?: return false
        val h = u.host?.lowercase()?.removePrefix("www.")?.removePrefix("m.") ?: return false
        return h == "fb.watch" || (h == "facebook.com" && (u.path ?: "").startsWith("/share/"))
    }

    fun isLoginPage(url: String): Boolean {
        val p = runCatching { URI(url).path }.getOrNull()?.lowercase() ?: return false
        return p.startsWith("/login") || p.startsWith("/accounts/login") || p.contains("checkpoint")
    }

    /** Browser cookies ("a=1; b=2") as lines of a Netscape cookies file for [domain] (".instagram.com"). */
    fun netscapeCookies(domain: String, header: String): List<String> =
        header.split(';').mapNotNull { part ->
            val i = part.indexOf('=')
            if (i <= 0) return@mapNotNull null
            val name = part.substring(0, i).trim()
            val value = part.substring(i + 1).trim()
            if (name.isEmpty() || name.any { it == '\t' || it == '\n' } || value.any { it == '\t' || it == '\n' }) null
            else "$domain\tTRUE\t/\tTRUE\t0\t$name\t$value"
        }

    /** The video engine itself failed (not the site): a readable message with the technical detail for a report. */
    fun engineError(kind: String, detail: String?): String {
        val d = detail?.trim()?.takeIf { it.isNotEmpty() && it.length < 160 }
        return "The video engine could not start on this phone. Restart the app and try again; if it keeps happening, " +
            "please report it (" + kind + (d?.let { ": $it" } ?: "") + ")."
    }

    private val sizeRe = Regex("""of\s+~?\s*([\d.]+)\s*([KMGT]?i?B)""")
    private val speedRe = Regex("""at\s+~?\s*([\d.]+)\s*([KMGT]?i?B)/s""")

    private fun bytes(n: String, unit: String): Long? {
        val v = n.toDoubleOrNull() ?: return null
        val m = when (unit.uppercase().replace("I", "")) { "B" -> 1.0; "KB" -> 1024.0; "MB" -> 1048576.0; "GB" -> 1073741824.0; "TB" -> 1099511627776.0; else -> return null }
        return (v * m).toLong()
    }

    /** Total size and speed from a yt-dlp progress line ("[download] 45.3% of ~ 12.34MiB at 1.23MiB/s ETA 00:10"). */
    fun parseProgress(line: String): Pair<Long?, Long?> {
        val total = sizeRe.find(line)?.let { bytes(it.groupValues[1], it.groupValues[2]) }
        val speed = speedRe.find(line)?.let { bytes(it.groupValues[1], it.groupValues[2]) }
        return total to speed
    }

    /** yt-dlp's error text, shortened to something useful for the user. */
    fun friendlyError(raw: String?): String {
        val line = raw.orEmpty().lines().map { it.trim() }.lastOrNull { it.startsWith("ERROR:") }?.removePrefix("ERROR:")?.trim()
            ?: raw.orEmpty().lines().lastOrNull { it.isNotBlank() }?.trim().orEmpty()
        val marker = ProfileBatch.MARKER
        if (marker in line) return line.substringAfter(marker).trim()  // Nexonic's own listers: already written for people
        val clean = line.replace(Regex(";?\\s*please report this issue on.*$", RegexOption.IGNORE_CASE), "")
            .replace(Regex("\\s*\\(caused by .*$"), "").trim()
        val l = clean.lowercase()
        return when {
            "unable to extract" in l -> "This site changed its pages, so they can't be read right now. Nexonic updates its video engine automatically; try again later."
            "unable to connect to proxy" in l -> "The site could not be reached. Check the connection (and the proxy, if one is set) and try again."
            "unsupported url" in l -> "No video found on this page."
            "anti-bot" in l || "cloudflare" in l ->
                "This site checks that a real browser is visiting. Open the page in the app's Browser tab, play the video, then download it there."
            "sign in" in l || "login" in l || "log in" in l || "cookies" in l ->
                "This video needs you to be signed in. Open it in the app's Browser tab, sign in, then download it there."
            "private" in l -> "This video is private."
            "not available" in l || "unavailable" in l -> "This video is not available."
            "unable to download webpage" in l || "network" in l || "timed out" in l -> "Could not reach the site. Check the connection and try again."
            line.isEmpty() -> "The video could not be read."
            else -> clean.take(200).replace(Regex("yt[-_]?dlp", RegexOption.IGNORE_CASE), "the video engine")
        }
    }
}

/** Tracks monotonic downloaded bytes across multi-stream video and audio downloads without resetting progress or double-counting data limits. */
class VideoProgressTracker(initialWritten: Long = 0L) {
    private var completedBytes = 0L
    private var streamMax = 0L
    private var lastPercent = -1f
    var maxWritten: Long = initialWritten
        private set
    var totalEstimate: Long? = null
        private set

    fun update(percent: Float, passTotal: Long?): Pair<Long, Long?> {
        val cleanTotal = passTotal?.takeIf { it > 0 }
        if (lastPercent >= 0f && percent + 5f < lastPercent && streamMax > 0L) {
            completedBytes += streamMax
            streamMax = 0L
        }
        if (percent >= 0f) lastPercent = percent
        val passWritten = if (cleanTotal != null) (cleanTotal * percent.coerceIn(0f, 100f) / 100f).toLong() else 0L
        if (passWritten > streamMax) streamMax = passWritten
        maxWritten = maxOf(maxWritten, completedBytes + streamMax)
        if (cleanTotal != null) {
            val est = completedBytes + cleanTotal
            totalEstimate = maxOf(totalEstimate ?: 0L, est).takeIf { it > 0 }
        }
        return maxWritten to totalEstimate
    }
}
