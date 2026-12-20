package com.nexonic.downloadmanager.data

import android.content.ContentValues
import android.content.Context
import android.net.Uri
import android.os.Environment
import android.provider.DocumentsContract
import android.provider.MediaStore
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import com.nexonic.downloadmanager.core.FileCategory
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * Writes a file safely: a temporary copy first, flushed to storage, then a rename, so neither a crash nor a phone
 * switching off right after the save leaves half (or an empty) list.
 */
internal fun File.writeAtomically(text: String) {
    parentFile?.mkdirs()
    val tmp = File(parentFile, "$name.tmp")
    java.io.FileOutputStream(tmp).use { out ->
        out.write(text.toByteArray(Charsets.UTF_8))
        out.fd.sync()
    }
    if (!tmp.renameTo(this)) { delete(); tmp.renameTo(this) }
}

/** The download list, kept in the app's private folder. A damaged list is kept as a copy, never silently replaced. */
class ListStore(context: Context) {
    private val file = File(context.filesDir, "downloads.json")

    fun load(): List<DownloadItem> {
        // The rename after a save didn't happen (the app stopped between the two steps): the new list is in the .tmp file.
        val tmp = File(file.parentFile, "${file.name}.tmp")
        if (!file.exists() && tmp.exists()) tmp.renameTo(file)
        if (!file.exists()) return emptyList()
        return try {
            val arr = JSONArray(file.readText())
            (0 until arr.length()).mapNotNull { runCatching { DownloadItem.fromJson(arr.getJSONObject(it)) }.getOrNull() }
        } catch (e: Exception) {
            file.renameTo(File(file.parentFile, "downloads.unreadable-${System.currentTimeMillis()}.json"))
            emptyList()
        }
    }

    fun save(items: List<DownloadItem>) {
        val arr = JSONArray()
        items.forEach { arr.put(it.toJson()) }
        file.writeAtomically(arr.toString())
    }
}

/**
 * Cookies and passwords, encrypted with a key that never leaves the Android Keystore (AES-GCM).
 * If the key can't be used, nothing is saved in plain text: the secrets are simply not kept.
 */
class SecretStore(context: Context) {
    private val file = File(context.filesDir, "secrets.bin")
    private val alias = "nexonic-secrets"
    private var cache: MutableMap<Long, Secrets>? = null

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(alias, null) as? SecretKey)?.let { return it }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(
            KeyGenParameterSpec.Builder(alias, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build()
        )
        return gen.generateKey()
    }

    @Synchronized private fun all(): MutableMap<Long, Secrets> {
        cache?.let { return it }
        val map = mutableMapOf<Long, Secrets>()
        runCatching {
            if (file.exists()) {
                val raw = Base64.decode(file.readText(), Base64.NO_WRAP)
                val cipher = Cipher.getInstance("AES/GCM/NoPadding")
                cipher.init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, raw.copyOfRange(0, 12)))
                val obj = JSONObject(String(cipher.doFinal(raw.copyOfRange(12, raw.size))))
                obj.keys().forEach { k ->
                    val s = obj.getJSONObject(k)
                    map[k.toLong()] = Secrets(s.optString("c").ifEmpty { null }, s.optString("u").ifEmpty { null }, s.optString("p").ifEmpty { null })
                }
            }
        }
        cache = map
        return map
    }

    @Synchronized private fun persist() {
        val obj = JSONObject()
        all().forEach { (id, s) ->
            obj.put(id.toString(), JSONObject().apply { s.cookies?.let { put("c", it) }; s.user?.let { put("u", it) }; s.password?.let { put("p", it) } })
        }
        runCatching {
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.ENCRYPT_MODE, key())
            val out = cipher.iv + cipher.doFinal(obj.toString().toByteArray())
            file.writeAtomically(Base64.encodeToString(out, Base64.NO_WRAP))
        }.onFailure { file.delete() }
    }

    @Synchronized fun get(id: Long): Secrets = all()[id] ?: Secrets()

    @Synchronized fun put(id: Long, secrets: Secrets) {
        if (secrets.isEmpty) all().remove(id) else all()[id] = secrets
        persist()
    }

    @Synchronized fun remove(id: Long) {
        if (all().remove(id) != null) persist()
    }
}

class Settings(context: Context) {
    private val p = context.getSharedPreferences("settings", Context.MODE_PRIVATE)

    var connections: Int get() = p.getInt("connections", 8); set(v) = p.edit().putInt("connections", v.coerceIn(1, 256)).apply()
    /** Seconds a connection may send nothing before it is dropped and tried again (10 to 300). */
    var readTimeout: Int get() = p.getInt("readTimeout", 60).coerceIn(10, 300)
        set(v) { p.edit().putInt("readTimeout", v.coerceIn(10, 300)).apply(); com.nexonic.downloadmanager.core.Http.readTimeoutMs = v.coerceIn(10, 300) * 1000 }
    /** Auto (default): each download starts with a few connections and adds more while the speed rises, up to [connections]. */
    var autoConnections: Boolean get() = p.getBoolean("autoConnections", true); set(v) = p.edit().putBoolean("autoConnections", v).apply()
    var maxActive: Int get() = p.getInt("maxActive", 3); set(v) = p.edit().putInt("maxActive", v.coerceIn(1, 6)).apply()
    var speedLimitKB: Long get() = p.getLong("speedLimitKB", 0); set(v) = p.edit().putLong("speedLimitKB", v.coerceAtLeast(0)).apply()
    /** Speed limits by time of day, one rule per line ("Mon-Fri 09:00-17:00 300"). */
    var speedSchedule: String get() = p.getString("speedSchedule", "") ?: ""; set(v) = p.edit().putString("speedSchedule", v).apply()
    var wifiOnly: Boolean get() = p.getBoolean("wifiOnly", false); set(v) = p.edit().putBoolean("wifiOnly", v).apply()
    /** Added in 0.32.0: download only while the phone charges. */
    var chargingOnly: Boolean get() = p.getBoolean("chargingOnly", false); set(v) = p.edit().putBoolean("chargingOnly", v).apply()
    /** Added in 0.32.0: pause below this battery level while not charging (0 = never). */
    var lowBatteryPercent: Int get() = p.getInt("lowBatteryPercent", 0); set(v) = p.edit().putInt("lowBatteryPercent", v).apply()
    /** Download limit: at most this many MB (0 = no limit) every [dataCapHours] hours. */
    var dataCapMB: Int get() = p.getInt("dataCapMB", 0); set(v) = p.edit().putInt("dataCapMB", v.coerceAtLeast(0)).apply()
    var dataCapHours: Int get() = p.getInt("dataCapHours", 24); set(v) = p.edit().putInt("dataCapHours", v.coerceIn(1, 24 * 31)).apply()
    var dataCap: com.nexonic.downloadmanager.core.DataCap
        get() = com.nexonic.downloadmanager.core.DataCap(p.getLong("dataCapStart", 0), p.getLong("dataCapUsed", 0))
        set(v) = p.edit().putLong("dataCapStart", v.periodStart).putLong("dataCapUsed", v.used).apply()
    /** "system", "light" or "dark". */
    var appearance: String get() = p.getString("appearance", "system") ?: "system"; set(v) = p.edit().putString("appearance", v).apply()
    /** A colour scheme by name (ColorSchemeChoice.builtIn), or "" for the app's own colours. */
    var colorScheme: String get() = p.getString("colorScheme", "") ?: ""; set(v) = p.edit().putString("colorScheme", v).apply()
    var debridService: String get() = p.getString("debridService", "NONE") ?: "NONE"; set(v) = p.edit().putString("debridService", v).apply()
    var debridHosts: String get() = p.getString("debridHosts", "") ?: ""; set(v) = p.edit().putString("debridHosts", v.trim()).apply()
    /** RSS feeds and their rules, as JSON. */
    var feeds: String get() = p.getString("feeds", "[]") ?: "[]"; set(v) = p.edit().putString("feeds", v).apply()
    var torrentBlocklist: String get() = p.getString("torrentBlocklist", "") ?: ""; set(v) = p.edit().putString("torrentBlocklist", v.trim()).apply()
    var vpnOnly: Boolean get() = p.getBoolean("vpnOnly", false); set(v) = p.edit().putBoolean("vpnOnly", v).apply()
    var askBeforeDownload: Boolean get() = p.getBoolean("ask", true); set(v) = p.edit().putBoolean("ask", v).apply()
    /** Links shared from other apps open the download window as a pop-up over that app (added in 0.36.0). */
    var sharePopup: Boolean get() = p.getBoolean("sharePopup", true); set(v) = p.edit().putBoolean("sharePopup", v).apply()
    var categoryFolders: Boolean get() = p.getBoolean("categoryFolders", true); set(v) = p.edit().putBoolean("categoryFolders", v).apply()
    /** The user's own categories (Settings), checked in order before the built-in types. */
    var customCategories: List<com.nexonic.downloadmanager.core.CustomCategory>
        get() = com.nexonic.downloadmanager.core.CustomCategory.parse(p.getString("customCategories", "")).first
        set(v) = p.edit().putString("customCategories", com.nexonic.downloadmanager.core.CustomCategory.toLines(com.nexonic.downloadmanager.core.CustomCategory.clean(v))).apply()
    var scheduleEnabled: Boolean get() = p.getBoolean("scheduleEnabled", false); set(v) = p.edit().putBoolean("scheduleEnabled", v).apply()
    var scheduleMinutes: Int get() = p.getInt("scheduleMinutes", 2 * 60); set(v) = p.edit().putInt("scheduleMinutes", v.coerceIn(0, 24 * 60 - 1)).apply()
    var blockThirdPartyCookies: Boolean get() = p.getBoolean("block3p", true); set(v) = p.edit().putBoolean("block3p", v).apply()
    var adblock: Boolean get() = p.getBoolean("adblock", true); set(v) = p.edit().putBoolean("adblock", v).apply()
    /** Stop pages and downloads from sites known to spread malware. */
    var adblockMalware: Boolean get() = p.getBoolean("adblockMalware", true); set(v) = p.edit().putBoolean("adblockMalware", v).apply()
    /** Parts of pages the user hid with the element picker: site → CSS selectors (JSON). */
    var adblockHidden: Map<String, List<String>>
        get() = runCatching {
            val o = org.json.JSONObject(p.getString("adblockHidden", "{}") ?: "{}")
            o.keys().asSequence().associateWith { k -> o.getJSONArray(k).let { a -> List(a.length()) { a.getString(it) } } }
        }.getOrDefault(emptyMap())
        set(v) = p.edit().putString("adblockHidden", org.json.JSONObject(v.mapValues { org.json.JSONArray(it.value) }).toString()).apply()
    /** Sites where the user turned the ad blocker off. */
    var adblockAllowed: Set<String> get() = p.getStringSet("adblockAllowed", null)?.toSet() ?: emptySet(); set(v) = p.edit().putStringSet("adblockAllowed", v).apply()
    var homePage: String get() = p.getString("home", "https://duckduckgo.com/") ?: "https://duckduckgo.com/"; set(v) = p.edit().putString("home", v).apply()
    var searchEngine: String get() = p.getString("searchEngine", "duckduckgo") ?: "duckduckgo"; set(v) = p.edit().putString("searchEngine", v).apply()
    var notifyFinished: Boolean get() = p.getBoolean("notifyFinished", true); set(v) = p.edit().putBoolean("notifyFinished", v).apply()
    var notifyFailed: Boolean get() = p.getBoolean("notifyFailed", true); set(v) = p.edit().putBoolean("notifyFailed", v).apply()
    /** A folder chosen with the system picker (SD card, USB drive…); null = the phone's Downloads folder. */
    var saveTree: String? get() = p.getString("saveTree", null); set(v) = p.edit().putString("saveTree", v).apply()
    var saveTreeName: String get() = p.getString("saveTreeName", "") ?: ""; set(v) = p.edit().putString("saveTreeName", v).apply()
    /** Torrents stay off until the user turns them on (peers and trackers can see the phone's IP address). */
    /** Keep the site's subtitles (phone language and English) inside saved videos. Off by default. */
    var videoSubtitles: Boolean get() = p.getBoolean("videoSubtitles", false); set(v) = p.edit().putBoolean("videoSubtitles", v).apply()
    // Added in 0.29.0
    var sizeUnits: String get() = p.getString("sizeUnits", "binary") ?: "binary"; set(v) = p.edit().putString("sizeUnits", v).apply()
    var speedUnits: String get() = p.getString("speedUnits", "bytes") ?: "bytes"; set(v) = p.edit().putString("speedUnits", v).apply()
    var dateStyle: String get() = p.getString("dateStyle", "absolute") ?: "absolute"; set(v) = p.edit().putString("dateStyle", v).apply()
    /** The app's font: "system", "sans", "serif" or "mono"; and the text size in percent (85 to 150). */
    var appFont: String get() = p.getString("appFont", "system") ?: "system"; set(v) = p.edit().putString("appFont", v).apply()
    var textScale: Int get() = p.getInt("textScale", 100); set(v) = p.edit().putInt("textScale", v.coerceIn(85, 150)).apply()
    /** Sound-only video downloads: "original", "mp3", "opus" or "flac". */
    var audioFormat: String get() = p.getString("audioFormat", "original") ?: "original"; set(v) = p.edit().putString("audioFormat", v).apply()
    /** Downloads resumed by hand that may run beside the queue (0 = they wait their turn). */
    var maxManualActive: Int get() = p.getInt("maxManualActive", 0); set(v) = p.edit().putInt("maxManualActive", v.coerceIn(0, 6)).apply()
    var removeMissingOnStart: Boolean get() = p.getBoolean("removeMissingOnStart", false); set(v) = p.edit().putBoolean("removeMissingOnStart", v).apply()
    /** Notification sounds: "" = the phone's default, "none" = silent, else a sound's content address. */
    var soundFinished: String get() = p.getString("soundFinished", "") ?: ""; set(v) = p.edit().putString("soundFinished", v).apply()
    var soundFailed: String get() = p.getString("soundFailed", "") ?: ""; set(v) = p.edit().putString("soundFailed", v).apply()
    var notifyVibrate: Boolean get() = p.getBoolean("notifyVibrate", true); set(v) = p.edit().putBoolean("notifyVibrate", v).apply()
    /** Profile Batch: saved profiles (JSON) checked again for new videos while the app runs. */
    var savedProfiles: String get() = p.getString("savedProfiles", "[]") ?: "[]"; set(v) = p.edit().putString("savedProfiles", v).apply()
    var quietHours: String get() = p.getString("quietHours", "") ?: ""; set(v) = p.edit().putString("quietHours", v.trim()).apply()

    fun applyFormats() {
        com.nexonic.downloadmanager.core.Format.sizeStyle = sizeUnits
        com.nexonic.downloadmanager.core.Format.speedStyle = speedUnits
        com.nexonic.downloadmanager.core.Format.dateStyle = dateStyle
    }
    var torrentsEnabled: Boolean get() = p.getBoolean("torrents", false); set(v) = p.edit().putBoolean("torrents", v).apply()
}

/** The browser's bookmarks (bookmarks.txt in the app's private folder). */
class BookmarkStore(context: Context) {
    private val file = File(context.filesDir, "bookmarks.txt")

    fun load(): List<com.nexonic.downloadmanager.core.Bookmarks.Bookmark> =
        runCatching { com.nexonic.downloadmanager.core.Bookmarks.parse(file.readText()) }.getOrDefault(emptyList())

    fun save(list: List<com.nexonic.downloadmanager.core.Bookmarks.Bookmark>) {
        runCatching { file.writeAtomically(com.nexonic.downloadmanager.core.Bookmarks.format(list)) }
    }
}

/** Finished files go to the phone's public Downloads folder (Download/Nexonic/<type>), visible in the Files app. */
object Publisher {
    data class Saved(val uri: Uri, val name: String, val path: String)

    /** Into the folder chosen in Settings (SD card, USB…) when it is still available, else into Downloads. */
    fun publish(context: Context, source: File, fileName: String, mime: String?, categoryFolders: Boolean, tree: String?, url: String? = null): Saved {
        val treeUri = tree?.let { Uri.parse(it) }
        val allowed = treeUri != null && context.contentResolver.persistedUriPermissions.any { it.uri == treeUri && it.isWritePermission }
        val sub = com.nexonic.downloadmanager.core.CustomCategory.subfolderFor(Downloads.settings.customCategories, fileName, url, categoryFolders)
        return if (allowed) publishToTree(context, treeUri!!, source, fileName, mime, sub)
        else publish(context, source, fileName, mime, sub)
    }

    private fun mimeOf(fileName: String, mime: String?): String =
        mime?.substringBefore(';')?.trim()?.takeIf { it.contains('/') && it != "application/octet-stream" }
            ?: android.webkit.MimeTypeMap.getSingleton().getMimeTypeFromExtension(fileName.substringAfterLast('.', "").lowercase())
            ?: "application/octet-stream"

    /** Saves into a folder the user picked with the system file picker (works for SD cards and USB drives). */
    private fun publishToTree(context: Context, tree: Uri, source: File, fileName: String, mime: String?, subfolder: String?): Saved {
        val resolver = context.contentResolver
        var dir = DocumentsContract.buildDocumentUriUsingTree(tree, DocumentsContract.getTreeDocumentId(tree))
        var path = Downloads.settings.saveTreeName.ifEmpty { "Chosen folder" }
        subfolder?.split('/')?.filter { it.isNotEmpty() }?.forEach { sub ->
            dir = childFolder(resolver, tree, dir, sub)
            path += "/$sub"
        }
        val doc = DocumentsContract.createDocument(resolver, dir, mimeOf(fileName, mime), fileName)
            ?: throw IllegalStateException("The chosen folder is not available. Choose it again in Settings.")
        try {
            resolver.openOutputStream(doc, "w")!!.use { out -> source.inputStream().use { it.copyTo(out, 256 * 1024) } }
        } catch (e: Exception) {
            runCatching { DocumentsContract.deleteDocument(resolver, doc) }
            throw e
        }
        var name = fileName
        resolver.query(doc, arrayOf(DocumentsContract.Document.COLUMN_DISPLAY_NAME), null, null, null)?.use { c ->
            if (c.moveToFirst()) name = c.getString(0) ?: fileName
        }
        source.delete()
        return Saved(doc, name, "$path/$name")
    }

    private fun childFolder(resolver: android.content.ContentResolver, tree: Uri, parent: Uri, name: String): Uri {
        val children = DocumentsContract.buildChildDocumentsUriUsingTree(tree, DocumentsContract.getDocumentId(parent))
        val cols = arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME, DocumentsContract.Document.COLUMN_MIME_TYPE)
        resolver.query(children, cols, null, null, null)?.use { c ->
            while (c.moveToNext())
                if (c.getString(1) == name && c.getString(2) == DocumentsContract.Document.MIME_TYPE_DIR)
                    return DocumentsContract.buildDocumentUriUsingTree(tree, c.getString(0))
        }
        return DocumentsContract.createDocument(resolver, parent, DocumentsContract.Document.MIME_TYPE_DIR, name) ?: parent
    }

    private fun publish(context: Context, source: File, fileName: String, mime: String?, subfolder: String?): Saved {
        val folder = buildString {
            append(Environment.DIRECTORY_DOWNLOADS).append("/Nexonic")
            subfolder?.takeIf { it.isNotEmpty() }?.let { append('/').append(it) }
        }
        val resolver = context.contentResolver
        val values = ContentValues().apply {
            put(MediaStore.MediaColumns.DISPLAY_NAME, fileName)
            put(MediaStore.MediaColumns.RELATIVE_PATH, folder)
            put(MediaStore.MediaColumns.IS_PENDING, 1)
            mime?.substringBefore(';')?.trim()?.takeIf { it.contains('/') }?.let { put(MediaStore.MediaColumns.MIME_TYPE, it) }
        }
        val uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, values)
            ?: throw IllegalStateException("The Downloads folder is not available")
        try {
            resolver.openOutputStream(uri, "w")!!.use { out -> source.inputStream().use { it.copyTo(out, 256 * 1024) } }
            resolver.update(uri, ContentValues().apply { put(MediaStore.MediaColumns.IS_PENDING, 0) }, null, null)
        } catch (e: Exception) {
            resolver.delete(uri, null, null)
            throw e
        }
        var name = fileName
        resolver.query(uri, arrayOf(MediaStore.MediaColumns.DISPLAY_NAME), null, null, null)?.use { c ->
            if (c.moveToFirst()) name = c.getString(0) ?: fileName
        }
        source.delete()
        return Saved(uri, name, "$folder/$name")
    }

    fun delete(context: Context, uri: String) {
        val u = Uri.parse(uri)
        runCatching {
            if (DocumentsContract.isDocumentUri(context, u)) DocumentsContract.deleteDocument(context.contentResolver, u)
            else context.contentResolver.delete(u, null, null)
        }
    }
}
