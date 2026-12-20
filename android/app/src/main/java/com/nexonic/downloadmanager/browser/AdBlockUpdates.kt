package com.nexonic.downloadmanager.browser

import android.content.Context
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.security.MessageDigest

/**
 * New ad-block rules between app releases. About once a day, while the ad blocker is on, the app reads the rules index
 * on the project's main branch (adblock/index.json, a few kilobytes) and downloads a rule file only when its SHA-256
 * differs from the file the app uses. A download is kept only when its size and SHA-256 match the index and the rules
 * read correctly; otherwise the app keeps what it has. Nothing about the user is sent.
 */
object AdBlockUpdates {
    private const val BASE = "https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/"
    private const val ASSETS = "android/app/src/main/assets/adblock/"
    private const val DAY = 24L * 60 * 60 * 1000
    private const val MAX_FILE = 30L * 1024 * 1024

    private fun dir(app: Context) = File(app.filesDir, "adblock")

    /** The downloaded copy of a rule file, if there is one. */
    fun file(app: Context, name: String): File? = File(dir(app), name).takeIf { it.isFile && it.length() > 0 }

    fun maybeUpdate(app: Context) {
        val prefs = app.getSharedPreferences("adblock-updates", Context.MODE_PRIVATE)
        val now = System.currentTimeMillis()
        if (now - prefs.getLong("checked", 0) < DAY) return
        if (runCatching { com.nexonic.downloadmanager.data.Downloads.settings.adblock }.getOrDefault(true) == false) return
        prefs.edit().putLong("checked", now).apply()
        runCatching {
            val files = JSONObject(fetch(BASE + "adblock/index.json", 1_000_000).decodeToString()).getJSONObject("files")
            val names = listOf("engine.json") + listOfNotNull(AdBlock.regionFor(java.util.Locale.getDefault().language)?.let { "engine-$it.json" })
            var changed = false
            for (name in names) {
                val meta = files.optJSONObject(ASSETS + name) ?: continue
                val sha = meta.getString("sha256")
                val size = meta.getLong("size")
                if (size <= 0 || size > MAX_FILE || sha == currentSha(app, name)) continue
                val data = fetch(BASE + ASSETS + name, size)
                if (data.size.toLong() != size || sha256(data) != sha) continue
                if (runCatching { AdBlocker(data.decodeToString()) }.isFailure) continue
                val folder = dir(app).apply { mkdirs() }
                val tmp = File(folder, "$name.part")
                tmp.writeBytes(data)
                if (!tmp.renameTo(File(folder, name))) { tmp.delete(); continue }
                changed = true
            }
            if (changed) AdBlock.reload(app)
        }
    }

    private fun currentSha(app: Context, name: String): String? = runCatching {
        file(app, name)?.let { return@runCatching sha256(it.readBytes()) }
        app.assets.open("adblock/$name").use { sha256(it.readBytes()) }
    }.getOrNull()

    fun sha256(data: ByteArray): String = MessageDigest.getInstance("SHA-256").digest(data).joinToString("") { "%02x".format(it) }

    private fun fetch(url: String, limit: Long): ByteArray {
        val c = URL(url).openConnection() as HttpURLConnection
        c.connectTimeout = 15_000
        c.readTimeout = 30_000
        c.setRequestProperty("User-Agent", "NexonicDownloadManager-Android")
        try {
            if (c.responseCode != 200) error("HTTP ${c.responseCode}")
            c.inputStream.use { input ->
                val out = java.io.ByteArrayOutputStream()
                val buf = ByteArray(64 * 1024)
                while (true) {
                    val n = input.read(buf)
                    if (n < 0) break
                    out.write(buf, 0, n)
                    if (out.size() > limit) error("too large")
                }
                return out.toByteArray()
            }
        } finally {
            c.disconnect()
        }
    }
}
