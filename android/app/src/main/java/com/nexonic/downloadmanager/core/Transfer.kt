package com.nexonic.downloadmanager.core

import java.io.File
import java.io.IOException
import java.io.InputStream
import java.io.RandomAccessFile
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.util.Base64
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong

/** What the app knows about a download request. Cookies and logins are only ever sent to the origin's own server. */
data class DownloadRequest(
    val url: String,
    val cookies: String? = null,
    val referer: String? = null,
    val userAgent: String? = null,
    val user: String? = null,
    val password: String? = null,
)

data class ProbeResult(
    val finalUrl: String,
    val size: Long?,
    val resumable: Boolean,
    val validator: String?,
    val fileName: String,
    val contentType: String?,
)

/** Saved progress of a download, enough to continue after the app or the phone restarts. */
data class TransferState(
    var size: Long? = null,
    var resumable: Boolean = false,
    var validator: String? = null,
    var segments: MutableList<Segment> = mutableListOf(),
) {
    val written: Long get() = segments.sumOf { it.written }
    fun copy(): TransferState = TransferState(size, resumable, validator, segments.map { it.copy() }.toMutableList())
}

class HttpStatusException(val code: Int) : IOException("The server answered $code")

/** Checked before a download starts: the storage can't hold it. */
class NotEnoughSpace(message: String) : IOException(message)

object Http {
    const val TIMEOUT_MS = 20_000
    /** A connection that sends nothing for this long is dropped and tried again (the desktop apps' default). */
    const val READ_TIMEOUT_MS = 60_000
    /** Settings → Wait for a silent connection (set by the app). */
    @Volatile var readTimeoutMs = READ_TIMEOUT_MS
    private const val MAX_REDIRECTS = 10

    /**
     * Opens [request]'s URL (or [url]), following redirects by hand: a redirect to another server, or from https to http,
     * loses the cookies, the login and the referrer. Only http and https are followed.
     */
    fun open(request: DownloadRequest, url: String = request.url, range: String? = null, ifRange: String? = null,
             register: (HttpURLConnection) -> Unit = {}): HttpURLConnection {
        var current = url
        repeat(MAX_REDIRECTS + 1) {
            if (!Links.isWebLink(current)) throw IOException("Only web links can be downloaded")
            val target = URL(current)
            val conn = (Net.opener?.invoke(target) ?: target.openConnection()) as HttpURLConnection
            conn.instanceFollowRedirects = false
            conn.connectTimeout = TIMEOUT_MS
            conn.readTimeout = readTimeoutMs
            conn.setRequestProperty("Accept-Encoding", "identity")
            request.userAgent?.let { conn.setRequestProperty("User-Agent", it) }
            if (Net.sameSite(current, request.url)) {
                request.cookies?.takeIf { it.isNotBlank() }?.let { conn.setRequestProperty("Cookie", it) }
                request.referer?.takeIf { Links.isWebLink(it) }?.let { conn.setRequestProperty("Referer", it) }
                if (!request.user.isNullOrEmpty()) {
                    val token = Base64.getEncoder().encodeToString("${request.user}:${request.password.orEmpty()}".toByteArray())
                    conn.setRequestProperty("Authorization", "Basic $token")
                }
            }
            if (range != null) {
                conn.setRequestProperty("Range", range)
                if (!ifRange.isNullOrEmpty()) conn.setRequestProperty("If-Range", ifRange)
            }
            register(conn)
            val code = conn.responseCode
            if (code in 300..399 && code != 304) {
                val location = conn.getHeaderField("Location")
                conn.disconnect()
                if (location.isNullOrEmpty()) throw IOException("Redirect without a location")
                // A malformed Location (brackets, bad %-escapes) is a network error like any other, not a crash.
                current = runCatching { URI(current).resolve(location.trim().replace(" ", "%20")).toString() }
                    .getOrElse { throw IOException("The server sent an invalid redirect") }
                return@repeat
            }
            return conn
        }
        throw IOException("Too many redirects")
    }

    /** Asks for the first byte to learn the size, whether ranges work, the file's version and its name. */
    fun probe(request: DownloadRequest): ProbeResult {
        val initial = open(request, range = "bytes=0-0")
        val conn = if (initial.responseCode == 416 &&
            initial.getHeaderField("Content-Range")?.trim().equals("bytes */0", ignoreCase = true)
        ) {
            initial.disconnect()
            open(request)
        } else initial
        try {
            val code = conn.responseCode
            val cr = conn.getHeaderField("Content-Range")
            if (code >= 400) throw HttpStatusException(code)
            val finalUrl = conn.url.toString()
            val ranged = code == 206 && cr != null
            val size = if (ranged) Net.totalFromContentRange(cr) else conn.getHeaderField("Content-Length")?.toLongOrNull()
            val type = conn.contentType
            var name = FileNames.fromContentDisposition(conn.getHeaderField("Content-Disposition")) ?: FileNames.fromUrl(finalUrl)
            if (FileNames.extensionOf(name).isEmpty()) MimeExt.forType(type)?.let { name = "$name.$it" }
            return ProbeResult(finalUrl, size?.takeIf { it >= 0 }, ranged && size != null,
                Net.validator(conn.getHeaderField("ETag"), conn.getHeaderField("Last-Modified")), name, type)
        } finally {
            conn.disconnect()
        }
    }
}

object MimeExt {
    private val map = mapOf(
        "application/pdf" to "pdf", "application/zip" to "zip", "video/mp4" to "mp4", "audio/mpeg" to "mp3",
        "audio/mp4" to "m4a", "video/webm" to "webm", "image/jpeg" to "jpg", "image/png" to "png", "image/gif" to "gif",
        "image/webp" to "webp", "application/vnd.android.package-archive" to "apk", "text/plain" to "txt",
        "application/x-7z-compressed" to "7z", "application/x-rar-compressed" to "rar", "application/epub+zip" to "epub",
    )
    fun forType(type: String?): String? = type?.substringBefore(';')?.trim()?.lowercase()?.let { map[it] }
}

/** Shared speed limit in bytes per second (0 = no limit). */
class SpeedLimiter(@Volatile var bytesPerSecond: Long = 0) {
    private var available = 0.0
    private var last = 0L
    private var ratedAt = 0L

    /**
     * Counts [bytes] and waits as long as the limit asks: what one connection takes too early, all of them wait for, so many
     * connections together stay at the limit. The wait ends early when the limit changes or [goOn] says stop.
     */
    fun take(bytes: Int, goOn: () -> Boolean = { true }) {
        val limit = bytesPerSecond
        if (limit <= 0) return
        var left = synchronized(this) {
            val now = System.nanoTime()
            if (ratedAt != limit) { ratedAt = limit; available = limit.toDouble(); last = now }
            available = minOf(limit.toDouble(), available + (now - last) / 1e9 * limit) - bytes
            last = now
            if (available >= 0) 0L else (-available / limit * 1000).toLong()
        }
        while (left > 0 && bytesPerSecond == limit && goOn()) {
            val part = minOf(left, 200L)
            Thread.sleep(part)
            left -= part
        }
    }

    /** How much to read before the next pause: small steps when the limit is low, so no connection stays silent for long. */
    fun step(wanted: Int): Int {
        val limit = bytesPerSecond
        return if (limit <= 0) wanted else minOf(wanted.toLong(), maxOf(4096L, limit / 8)).toInt()
    }
}

interface TransferListener {
    /** About twice a second while running. */
    fun progress(state: TransferState, bytesPerSecond: Long)
    /** Saved progress (every few seconds and when stopping). */
    fun checkpoint(state: TransferState) {}
    fun finished(state: TransferState)
    fun failed(message: String, state: TransferState)
    fun paused(state: TransferState) {}
    /** Stopped for a temporary reason (network, timeout, busy server): the app tries again later from [state]. */
    fun retryLater(message: String, state: TransferState) = failed(message, state)
    /** The address stopped working after part of the file arrived: a fresh link continues from [state]. */
    fun expired(message: String, state: TransferState) = failed(message, state)
}

/**
 * Which problems are worth trying again later, and plain messages for them (the same rules as the desktop apps):
 * after 30 seconds, then 1, 2, 4 and every 5 minutes, and at once when the network comes back.
 */
object AutoRetry {
    fun delayMs(n: Int): Long = if (n <= 1) 30_000L else minOf(300_000L, 30_000L shl minOf(n - 1, 4))

    fun isTemporaryStatus(code: Int): Boolean = code == 408 || code == 425 || code == 429 || code in 500..599

    fun isDiskFull(e: Throwable): Boolean {
        var x: Throwable? = e
        while (x != null) {
            val m = x.message.orEmpty()
            if (m.contains("ENOSPC") || m.contains("No space left", true) || m.contains("EDQUOT")) return true
            x = x.cause
        }
        return false
    }

    fun isTemporary(e: Throwable): Boolean = when {
        e is NotEnoughSpace || isDiskFull(e) -> false
        e is HttpStatusException -> isTemporaryStatus(e.code)
        e is java.io.FileNotFoundException -> false
        e is IOException -> true  // lost connection, timeout, unknown host while offline, TLS cut off
        else -> false
    }

    fun describe(e: Throwable): String = when {
        e is NotEnoughSpace -> e.message.orEmpty()
        isDiskFull(e) -> "The storage is full. Free up some space, then resume: nothing downloaded so far is lost"
        e is HttpStatusException -> status(e.code)
        e is java.net.UnknownHostException -> "The server's name could not be found (no internet connection?)"
        e is java.net.SocketTimeoutException -> "The server did not answer"
        e is java.net.ConnectException -> "Could not connect to the server"
        e is javax.net.ssl.SSLException -> "The secure connection to the server failed"
        else -> e.message ?: "Network error"
    }

    fun status(code: Int): String = when (code) {
        401 -> "The server asks for a user name and password"
        403 -> "The server refused the download (403)"
        404, 410 -> "The file is no longer on the server ($code)"
        429 -> "The server is busy (429)"
        in 500..599 -> "The server had a problem ($code)"
        else -> "The server answered $code"
    }

    fun waitingMessage(reason: String, startsOver: Boolean): String =
        if (startsOver) "$reason. Trying again automatically; this server can't resume, so the file starts over"
        else "$reason. Trying again automatically from where it stopped"

    /** Automatic tries before a link refused part-way (403/404/410) counts as expired. */
    const val EXPIRY_CHECKS = 3
    const val EXPIRED = "The link has expired. Open the page again and start the download, or use Refresh link: it continues from where it stopped"
}

/** A running download that can be started and paused (a file [Transfer] or a video download). */
interface Job {
    fun start()
    fun pause()
}

/**
 * Downloads [request] into [file] with up to [connections] ranges at the same time, like the desktop apps:
 * a connection that finishes takes over half of the largest remaining range; a range that fails is retried and
 * progress that is kept earns fresh retries; a file that changed on the server is downloaded again from the start.
 */
class Transfer(
    private val request: DownloadRequest,
    private val file: File,
    private val connections: Int,
    initial: TransferState?,
    private val listener: TransferListener,
    private val limiter: SpeedLimiter = SpeedLimiter(),
    private val maxRetries: Int = 6,
    /** Auto: start with a few connections and add more while the speed keeps rising, up to [connections]. */
    private val auto: Boolean = false,
    /** The finished file is copied to its place on the same storage, so it needs room twice for a moment. */
    private val copiedAfter: Boolean = true,
) : Job {
    private val governor = ConnectionGovernor(auto, connections, System.currentTimeMillis())
    private val lock = Any()
    private var state = initial?.copy() ?: TransferState()
    private val stopped = AtomicBoolean(false)
    private val done = AtomicBoolean(false)
    private val open = mutableSetOf<HttpURLConnection>()
    private val running = mutableSetOf<Int>()
    private var pool: ExecutorService? = null
    private var raf: RandomAccessFile? = null
    private var nextId = 0
    private val total = AtomicLong(0)
    private var ticker: Thread? = null
    @Volatile private var gen = 0

    private fun alive(g: Int) = !stopped.get() && g == gen

    override fun start() {
        Thread({
            runCatching { begin() }.onFailure { e ->
                when {
                    e is HttpStatusException && e.code in listOf(403, 404, 410) && state.written > 0 -> fail(AutoRetry.EXPIRED, expired = true)
                    else -> fail(AutoRetry.describe(e), temporary = AutoRetry.isTemporary(e))
                }
            }
        }, "nexonic-probe").start()
    }

    /** Stops every connection and keeps the progress. */
    override fun pause() {
        if (!stopped.compareAndSet(false, true)) return
        closeAll()
        listener.paused(snapshot())
    }

    fun snapshot(): TransferState = synchronized(lock) { state.copy() }

    private fun begin() {
        val probe = Http.probe(request)
        if (stopped.get()) return
        // An expired link that sends you back to the site's web page: keep what was downloaded and wait for a fresh
        // link, instead of deleting it and saving the page as the file.
        val page = probe.contentType?.lowercase()?.startsWith("text/html") == true &&
            !file.name.lowercase().let { it.endsWith(".html") || it.endsWith(".htm") || it.endsWith(".html.part") || it.endsWith(".htm.part") }
        val known = synchronized(lock) { state.size }
        val wrongSize = probe.size != null && known != null && known > 0 && probe.size != known
        if (synchronized(lock) { state.written } > 0 && state.resumable && !probe.resumable && (page || wrongSize)) {
            fail(AutoRetry.EXPIRED, expired = true)
            return
        }
        synchronized(lock) {
            val same = state.segments.isNotEmpty() && state.resumable && probe.resumable &&
                state.size == probe.size && Net.sameVersion(state.validator, probe.validator) && file.exists()
            if (!same) {
                // Room for the whole file (and its copy into Downloads at the end), checked before anything is written.
                probe.size?.let { size ->
                    val dir = file.parentFile ?: file.absoluteFile.parentFile
                    dir?.mkdirs()
                    val free = dir?.usableSpace ?: 0L
                    val need = size * (if (copiedAfter) 2 else 1) + 64L * 1024 * 1024
                    if (free in 1 until need) throw NotEnoughSpace(
                        "Not enough free space: this ${Format.size(size)} download needs ${Format.size(need)} free" +
                            (if (copiedAfter) " (it is copied into Downloads when it finishes)" else "") + ", ${Format.size(free)} is free")
                }
                state = TransferState(probe.size, probe.resumable, probe.validator,
                    SegmentPlanner.plan(if (probe.resumable) probe.size else null, if (probe.resumable) governor.allowedNow else 1).toMutableList())
                file.parentFile?.mkdirs()
                file.delete()
            } else {
                state.validator = probe.validator ?: state.validator
                // Never trust more progress than the file holds.
                val len = file.length()
                state.segments.forEach { s -> if (s.start + s.written > len) s.written = maxOf(0L, len - s.start) }
            }
            nextId = (state.segments.maxOfOrNull { it.id } ?: -1) + 1
            raf = RandomAccessFile(file, "rw").also { r -> state.size?.let { if (r.length() < it) r.setLength(it) } }
            total.set(state.written)
        }
        startTicker()
        val workers = state.segments.filter { !it.isComplete }
        if (probe.size == 0L || workers.isEmpty()) { finishIfDone(); return }
        pool = Executors.newFixedThreadPool(SegmentPlanner.MAX_CONNECTIONS)
        workers.take(governor.allowedNow).forEach { launch(it) }
    }

    /** Opens connections up to what the governor allows now: parts waiting after a refusal first, then halves of the
     *  largest remaining parts. */
    private fun fill() {
        if (stopped.get() || done.get() || System.currentTimeMillis() < governor.quietUntilMs) return
        while (true) {
            val seg = synchronized(lock) {
                if (pool == null || running.size >= governor.allowedNow) return
                state.segments.firstOrNull { !it.isComplete && it.id !in running }
            } ?: break
            launch(seg)
        }
        while (synchronized(lock) { pool != null && state.resumable && running.size < governor.allowedNow }) {
            val before = synchronized(lock) { running.size }
            splitAndLaunch()
            if (synchronized(lock) { running.size } == before) break
        }
    }

    private fun launch(seg: Segment) {
        val g = gen
        val executor = synchronized(lock) {
            val p = pool ?: return
            running.add(seg.id)
            p
        }
        runCatching { executor.execute { runSegment(seg, g) } }.onFailure {
            synchronized(lock) { running.remove(seg.id) }
        }
    }

    private fun runSegment(seg: Segment, g: Int) {
        var attempts = 0
        val buf = ByteArray(64 * 1024)
        while (alive(g)) {
            var conn: HttpURLConnection? = null
            var out: RandomAccessFile? = null
            var progressed = false
            try {
                val (from, end, resumable, validator) = synchronized(lock) {
                    if (seg.isComplete) Quad(-1L, 0L, false, null) else Quad(seg.start + seg.written, seg.end, state.resumable, state.validator)
                }
                if (from < 0) break
                if (!resumable && from > 0) {
                    // Without ranges every try starts over.
                    synchronized(lock) { total.addAndGet(-seg.written); seg.written = 0 }
                }
                val range = if (resumable) "bytes=$from-${if (end >= 0) end.toString() else ""}" else null
                conn = Http.open(request, range = range, ifRange = validator) { c -> synchronized(lock) { open.add(c) } }
                val code = conn.responseCode
                if (ConnectionGovernor.isRefusal(code)) {
                    throw RefusedException(ConnectionGovernor.retryAfterMs(conn.getHeaderField("Retry-After"), System.currentTimeMillis()), code)
                }
                // 403 on an extra connection while others download: the server allows fewer connections (mail.ru and
                // others answer 403, not 429). The part waits; when the link really ran out the last one counts as expired.
                if (code == 403 && resumable && synchronized(lock) { running.size > 1 }) throw RefusedException(null, 403)
                if (resumable && code == 200) {
                    val type = conn.contentType?.lowercase() ?: ""
                    val name = file.name.lowercase()
                    val page = type.startsWith("text/html") && !name.contains(".htm")
                    val length = conn.contentLengthLong
                    val wrongSize = length > 0 && state.size != null && length != state.size
                    // A web page (an expired link sends you back to the site) or another length: keep everything and
                    // wait for a fresh link, never "the file changed".
                    if ((page || wrongSize) && synchronized(lock) { state.written } > 0) { fail(AutoRetry.EXPIRED, expired = true); return }
                    // The same version sent whole: this connection ignored the range; the part is asked for again.
                    if (!validator.isNullOrEmpty() && Net.sameVersion(validator, Net.validator(conn.getHeaderField("ETag"), conn.getHeaderField("Last-Modified"))))
                        throw IOException("The server sent the whole file instead of the part asked for")
                }
                if (resumable) {
                    if (code == 200 && !validator.isNullOrEmpty()) { fileChanged(); return }
                    if (code != 206 || !Net.rangeMatches(conn.getHeaderField("Content-Range"), from, state.size)) {
                        throw if (code >= 400) HttpStatusException(code) else IOException("The server sent the wrong part of the file")
                    }
                } else if (code !in 200..299) throw HttpStatusException(code)
                val input: InputStream = conn.inputStream
                var finished = false
                // Each connection writes through its own handle, outside the shared lock, so connections never wait for
                // each other (or for a flush of the whole file). Where to write is still decided under the lock.
                val handle = RandomAccessFile(file, "rw").also { out = it }
                while (alive(g)) {
                    val n = input.read(buf, 0, limiter.step(buf.size))
                    if (n < 0) break
                    val (pos, count) = synchronized(lock) {
                        if (!alive(g) || raf == null) {
                            finished = true
                            -1L to 0
                        } else {
                            val at = seg.start + seg.written
                            val limitEnd = if (seg.end >= 0) seg.end else (state.size?.let { it - 1 } ?: -1L)
                            val allowed = if (limitEnd < 0) Long.MAX_VALUE else maxOf(0L, limitEnd - at + 1)
                            if (allowed <= n) finished = true
                            at to minOf(n.toLong(), allowed).toInt()
                        }
                    }
                    if (count > 0) {
                        handle.seek(pos)
                        handle.write(buf, 0, count)
                        // Counted only after the bytes are written, so a checkpoint never claims bytes not yet handed over.
                        synchronized(lock) { seg.written += count }
                    }
                    val w = count
                    if (w > 0) { total.addAndGet(w.toLong()); governor.received(w.toLong()); progressed = true; attempts = 0; limiter.take(w) { alive(g) } }
                    if (finished) break
                }
                if (!alive(g)) return
                synchronized(lock) {
                    if (seg.end < 0) {
                        val known = state.size
                        if (known != null && seg.written < known) throw IOException("The connection closed early")
                        seg.end = seg.start + seg.written - 1
                        if (known == null) state.size = seg.written
                    }
                }
                if (synchronized(lock) { seg.isComplete || state.size == 0L }) break
                throw IOException("The connection closed early")
            } catch (e: Exception) {
                if (!alive(g)) return
                // Too many connections for this server: this part waits (nothing is lost) and the rest slow down.
                if (e is RefusedException && synchronized(lock) { state.resumable && running.size > 1 }) {
                    governor.refused(System.currentTimeMillis(), e.retryAfterMs)
                    synchronized(lock) { running.remove(seg.id) }
                    return
                }
                if (e is RefusedException) {
                    governor.refused(System.currentTimeMillis(), e.retryAfterMs)
                    Thread.sleep(maxOf(1_000L, governor.quietUntilMs - System.currentTimeMillis()))
                    continue
                }
                if (e is HttpStatusException && e.code in listOf(403, 404, 410) && !progressed && synchronized(lock) { state.written } > 0) {
                    // A signed address that ran out after part of the file arrived: a fresh link continues it.
                    fail(AutoRetry.EXPIRED, expired = true)
                    return
                }
                if (e is HttpStatusException && !AutoRetry.isTemporaryStatus(e.code) && !progressed) {
                    fail(AutoRetry.status(e.code) + if (e.code == 401) "" else ". Try again from the page, or refresh the link.")
                    return
                }
                if (AutoRetry.isDiskFull(e)) { fail(AutoRetry.describe(e)); return }
                if (!progressed) attempts++
                if (attempts > maxRetries) { fail(AutoRetry.describe(e), temporary = AutoRetry.isTemporary(e)); return }
                Thread.sleep(minOf(30_000L, 1000L shl minOf(attempts, 5)))
            } finally {
                runCatching { out?.close() }
                conn?.let { c -> synchronized(lock) { open.remove(c) }; c.disconnect() }
            }
        }
        if (!alive(g)) return
        synchronized(lock) { running.remove(seg.id) }
        splitAndLaunch()
        finishIfDone()
    }

    private data class Quad(val from: Long, val end: Long, val resumable: Boolean, val validator: String?)

    private fun splitAndLaunch() {
        if (stopped.get()) return
        val added = synchronized(lock) {
            if (!state.resumable || running.size >= governor.allowedNow) return
            val split = SegmentPlanner.splitLargest(state.segments, nextId) ?: return
            nextId++
            state.segments[split.first].end = split.second
            state.segments.add(split.third)
            split.third
        }
        launch(added)
    }

    private fun finishIfDone() {
        val complete = synchronized(lock) { running.isEmpty() && (state.size == 0L || state.segments.all { it.isComplete }) }
        if (!complete || stopped.get() || !done.compareAndSet(false, true)) return
        closeAll()
        Thread.interrupted()
        val s = snapshot()
        val size = s.size
        if (size != null && (file.length() != size || s.written != size)) {
            if (file.length() > size && s.written == size) RandomAccessFile(file, "rw").use { it.setLength(size) }
            else { listener.failed("The downloaded size does not match", s); return }
        }
        listener.finished(s)
    }

    private fun fileChanged() {
        if (!stopped.compareAndSet(false, true)) return
        gen++
        val oldPool = closeAll()
        runCatching { oldPool?.awaitTermination(500, java.util.concurrent.TimeUnit.MILLISECONDS) }
        Thread.interrupted()
        synchronized(lock) { state = TransferState() }
        file.delete()
        stopped.set(false)
        done.set(false)
        start()
    }

    private fun fail(message: String, temporary: Boolean = false, expired: Boolean = false) {
        if (!stopped.compareAndSet(false, true)) return
        closeAll()
        Thread.interrupted()
        val s = snapshot()
        when {
            expired -> listener.expired(message, s)
            temporary -> listener.retryLater(AutoRetry.waitingMessage(message, !s.resumable), s)
            else -> listener.failed(message, s)
        }
    }

    private fun closeAll(): ExecutorService? {
        val conns = synchronized(lock) { open.toList().also { open.clear() } }
        conns.forEach { runCatching { it.disconnect() } }
        val oldPool = synchronized(lock) { pool.also { pool = null } }
        oldPool?.shutdownNow()
        ticker?.interrupt()
        // What is saved was written before the flush: never more than the disk holds.
        val saved = snapshot()
        synchronized(lock) {
            runCatching { raf?.fd?.sync() }
            runCatching { raf?.close() }
            raf = null
            running.clear()
        }
        listener.checkpoint(saved)
        return oldPool
    }

    private fun startTicker() {
        ticker = Thread({
            var last = total.get()
            var lastTime = System.nanoTime()
            var speed = 0.0
            var ticks = 0
            try {
                while (!stopped.get() && !done.get()) {
                    Thread.sleep(500)
                    val now = System.nanoTime()
                    val t = total.get()
                    val inst = (t - last) * 1e9 / (now - lastTime).coerceAtLeast(1)
                    speed = if (speed == 0.0) inst else speed * 0.7 + inst * 0.3
                    last = t; lastTime = now
                    if (!stopped.get() && !done.get()) {
                        governor.tick(System.currentTimeMillis(), synchronized(lock) { running.size })
                        fill()
                        listener.progress(snapshot(), speed.toLong())
                        if (++ticks % 6 == 0) {
                            // Snapshot first, then flush (outside the lock: connections keep writing), then save it.
                            val saved = snapshot()
                            val handle = synchronized(lock) { raf }
                            if (handle != null && runCatching { handle.fd.sync() }.isSuccess) listener.checkpoint(saved)
                        }
                    }
                }
            } catch (_: InterruptedException) {
            }
        }, "nexonic-ticker").apply { isDaemon = true; start() }
    }
}
