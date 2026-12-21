package com.nexonic.downloadmanager.browser

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Built-in ad blocker for the in-app browser. Reads the rule file made by adblock/build.mjs (assets/adblock/engine.json):
 * host sets answer most requests in constant time; the remaining filter patterns are indexed by a literal token so each
 * request is checked against only a handful of them. Element hiding returns CSS for one site.
 */
class AdBlocker(engineJson: String) {
    enum class Verdict { BLOCK, ALLOW, NONE }

    private class Pattern(
        val source: String, val allow: Boolean, val important: Boolean, val types: Set<String>, val notTypes: Set<String>,
        val thirdParty: Boolean?, val domains: List<String>, val notDomains: List<String>, val matchCase: Boolean,
    ) {
        val regex: Regex? by lazy { toRegex(source, matchCase) }
    }

    private val block = HashSet<String>()
    private val block3p = HashSet<String>()
    private val allowHosts = HashSet<String>()
    private val allowSites = HashSet<String>()
    private val byToken = HashMap<String, MutableList<Pattern>>()
    private val untokened = ArrayList<Pattern>()
    private val generic: List<String>
    private val sites = HashMap<String, List<String>>()
    private val exceptions = HashMap<String, Set<String>>()
    private val malware = HashSet<String>()
    val filterCount: Int

    init {
        val root = JSONObject(engineJson)
        val hosts = root.getJSONObject("hosts")
        fun fill(set: HashSet<String>, key: String) { val a = hosts.optJSONArray(key) ?: return; for (i in 0 until a.length()) set += a.getString(i) }
        fill(block, "block"); fill(block3p, "block3p"); fill(allowHosts, "allow"); fill(allowSites, "allowSite")
        val pats = root.getJSONArray("patterns")
        for (i in 0 until pats.length()) {
            val o = pats.getJSONObject(i)
            val p = Pattern(
                o.getString("p"), o.optInt("a") == 1, o.optInt("i") == 1, strings(o.optJSONArray("t")).toSet(), strings(o.optJSONArray("nt")).toSet(),
                if (o.has("tp")) o.getInt("tp") == 1 else null, strings(o.optJSONArray("d")), strings(o.optJSONArray("nd")), o.optInt("mc") == 1,
            )
            val token = bestToken(p.source)
            if (token == null) untokened += p else byToken.getOrPut(token) { ArrayList() } += p
        }
        val cos = root.getJSONObject("cosmetic")
        generic = strings(cos.optJSONArray("generic"))
        cos.optJSONObject("sites")?.let { s -> for (k in s.keys()) sites[k] = strings(s.getJSONArray(k)) }
        cos.optJSONObject("exceptions")?.let { s -> for (k in s.keys()) exceptions[k] = strings(s.getJSONArray(k)).toSet() }
        root.optJSONArray("malware")?.let { a -> for (i in 0 until a.length()) malware += a.getString(i) }
        filterCount = block.size + block3p.size + allowHosts.size + pats.length()
    }

    /** Whether [url] is on a site known to spread malware (the site or one of its parent domains). */
    fun isDangerous(url: String): Boolean {
        if (malware.isEmpty()) return false
        // "evil.com." (a fully written name) is the same site as "evil.com".
        val host = runCatching { java.net.URI(url).host?.lowercase()?.trimEnd('.') }.getOrNull() ?: return false
        val p = host.split('.')
        return (0 until p.size - 1).any { p.drop(it).joinToString(".") in malware }
    }

    /** Should the browser load [url], requested by the page at [pageUrl] as [type] (script, image, stylesheet, …)? */
    fun check(url: String, pageUrl: String, type: String): Verdict {
        val host = hostOf(url) ?: return Verdict.NONE
        val page = hostOf(pageUrl) ?: ""
        if (page.isNotEmpty() && parents(page).any { it in allowSites }) return Verdict.ALLOW
        val third = page.isNotEmpty() && site(host) != site(page)
        var blocked = false
        var allowed = parents(host).any { it in allowHosts }
        val names = parents(host)
        if (names.any { it in block } || (third && names.any { it in block3p })) blocked = true
        val lower = url.lowercase()
        val candidates = ArrayList<Pattern>(8)
        for (t in tokens(lower)) byToken[t]?.let { candidates += it }
        candidates += untokened
        for (p in candidates) {
            if (p.allow) { if (!allowed && applies(p, url, page, type, third)) allowed = true; continue }
            if (p.important && applies(p, url, page, type, third)) return Verdict.BLOCK
            if (!blocked && applies(p, url, page, type, third)) blocked = true
        }
        return when { allowed -> Verdict.ALLOW; blocked -> Verdict.BLOCK; else -> Verdict.NONE }
    }

    private fun applies(p: Pattern, url: String, page: String, type: String, third: Boolean): Boolean {
        if (p.types.isNotEmpty() && type !in p.types) return false
        if (type in p.notTypes) return false
        if (p.thirdParty != null && p.thirdParty != third) return false
        if (p.domains.isNotEmpty() && parents(page).none { it in p.domains }) return false
        if (p.notDomains.isNotEmpty() && parents(page).any { it in p.notDomains }) return false
        return p.regex?.containsMatchIn(url) == true
    }

    /** Selectors of leftover ad boxes to hide on [pageUrl]; empty when nothing applies. */
    fun hidingSelectors(pageUrl: String): List<String> {
        val host = hostOf(pageUrl) ?: return emptyList()
        val names = parents(host)
        if (names.any { it in allowSites }) return emptyList()
        val out = LinkedHashSet<String>(generic)
        for (n in names) sites[n]?.let { out += it }
        for (n in names + "*") exceptions[n]?.let { out -= it }
        return out.toList()
    }

    /** CSS that hides leftover ad boxes on [pageUrl], or "" when nothing applies. */
    fun hidingCss(pageUrl: String): String {
        val out = hidingSelectors(pageUrl)
        if (out.isEmpty()) return ""
        return out.chunked(800).joinToString("\n") { it.joinToString(",\n") + "{display:none!important}" }
    }

    companion object {
        private val TOKEN = Regex("[a-z0-9%]{3,}")
        private val SECOND_LEVEL = setOf("co", "com", "net", "org", "gov", "ac", "edu", "ne", "or", "go")

        private fun strings(a: JSONArray?): List<String> = if (a == null) emptyList() else List(a.length()) { a.getString(it) }

        fun hostOf(url: String): String? = runCatching { java.net.URI(url).host?.lowercase()?.trimEnd('.')?.removePrefix("www.") }.getOrNull()?.takeIf { it.isNotEmpty() }

        /** example.co.uk for shop.example.co.uk; close enough to decide first or third party without a full suffix list. */
        fun site(host: String): String {
            val p = host.split('.')
            if (p.size <= 2) return host
            val n = if (p[p.size - 2] in SECOND_LEVEL && p.last().length == 2) 3 else 2
            return p.takeLast(n).joinToString(".")
        }

        fun parents(host: String): List<String> { val p = host.split('.'); return (0 until p.size - 1).map { p.drop(it).joinToString(".") } }

        /**
         * The longest word in a filter that is complete on both sides (so it appears as a whole word in every address the
         * filter matches), used to find candidate filters quickly; null when the filter has none.
         */
        fun bestToken(pattern: String): String? {
            val anchoredStart = pattern.startsWith("|")
            val body = pattern.lowercase().removePrefix("||").removePrefix("|")
            val anchoredEnd = body.endsWith("|")
            val b = body.removeSuffix("|")
            fun isWord(c: Char) = c.isLetterOrDigit() || c == '%'
            return TOKEN.findAll(b).filter { m ->
                val start = m.range.first; val end = m.range.last + 1
                val leftOk = if (start == 0) anchoredStart else !isWord(b[start - 1]) && b[start - 1] != '*'
                val rightOk = if (end == b.length) anchoredEnd else !isWord(b[end]) && b[end] != '*'
                leftOk && rightOk
            }.map { it.value }.maxByOrNull { it.length }
        }
        fun tokens(url: String): Set<String> = TOKEN.findAll(url).map { it.value }.toHashSet()

        /** The filter pattern as a regular expression: || anchors a host, ^ a separator, * anything, | an end. */
        fun toRegex(pattern: String, matchCase: Boolean): Regex? {
            var p = pattern; var prefix = ""; var suffix = ""
            if (p.startsWith("||")) { prefix = "^[a-z][a-z0-9.+-]*://([^/:]+\\.)?"; p = p.drop(2) }
            else if (p.startsWith("|")) { prefix = "^"; p = p.drop(1) }
            if (p.endsWith("|")) { suffix = "$"; p = p.dropLast(1) }
            if (p.isEmpty() || p == "*") return null
            val body = p.split('*').joinToString(".*") { part -> part.split('^').joinToString("(?:[^a-zA-Z0-9_.%-]|$)") { if (it.isEmpty()) "" else Regex.escape(it) } }
            return runCatching { if (matchCase) Regex(prefix + body + suffix) else Regex(prefix + body + suffix, RegexOption.IGNORE_CASE) }.getOrNull()
        }

        /** The request's type from its address, as far as a web view lets us know it. */
        fun typeOf(url: String, isMainFrame: Boolean, accept: String?): String {
            if (isMainFrame) return "main_frame"
            val path = url.substringBefore('?').substringBefore('#').lowercase()
            return when {
                path.endsWith(".js") || path.endsWith(".mjs") -> "script"
                path.endsWith(".css") -> "stylesheet"
                Regex("\\.(png|jpe?g|gif|webp|svg|ico|avif|bmp)$").containsMatchIn(path) || accept?.startsWith("image/") == true -> "image"
                Regex("\\.(woff2?|ttf|otf|eot)$").containsMatchIn(path) -> "font"
                Regex("\\.(mp4|webm|m3u8|mp3|m4a|ogg|ts)$").containsMatchIn(path) -> "media"
                accept?.contains("text/html") == true -> "sub_frame"
                else -> "other"
            }
        }
    }
}

/**
 * The app's ad-block engines: the main rules plus the list for the phone's language's sites, read on a background thread
 * the first time a browser opens. Each file is taken from the rules downloaded between releases when that copy is
 * complete (see [AdBlockUpdates]), else from the app itself.
 */
object AdBlock {
    @Volatile private var engine: AdBlocker? = null
    @Volatile private var regional: AdBlocker? = null
    private val ready = CountDownLatch(1)
    private val started = AtomicBoolean(false)
    /** Regional lists by language (built by adblock/build.mjs). */
    val REGIONS = mapOf("de" to "region-de", "fr" to "region-fr", "nl" to "region-nl", "it" to "region-it", "es" to "region-es",
        "pt" to "region-pt", "zh" to "region-zh", "ru" to "region-ru", "uk" to "region-ru", "be" to "region-ru", "kk" to "region-ru")

    fun regionFor(language: String): String? = REGIONS[language.lowercase().substringBefore('-').substringBefore('_')]

    fun load(context: Context) {
        if (!started.compareAndSet(false, true)) return
        val app = context.applicationContext
        Thread({
            engine = read(app, "engine.json")
            regionFor(java.util.Locale.getDefault().language)?.let { regional = read(app, "engine-$it.json") }
            ready.countDown()
            AdBlockUpdates.maybeUpdate(app)
        }, "adblock-load").apply { isDaemon = true; start() }
    }

    /** Reads one rule file: the downloaded copy if it is there and readable, else the one inside the app. */
    private fun read(app: Context, name: String): AdBlocker? {
        AdBlockUpdates.file(app, name)?.let { f -> runCatching { AdBlocker(f.readText()) }.getOrNull()?.let { return it } }
        return runCatching { app.assets.open("adblock/$name").bufferedReader().use { AdBlocker(it.readText()) } }.getOrNull()
    }

    /** Loads the files again (after an update), keeping the old engines until the new ones are read. */
    fun reload(app: Context) {
        Thread({
            read(app, "engine.json")?.let { engine = it }
            regionFor(java.util.Locale.getDefault().language)?.let { r -> read(app, "engine-$r.json")?.let { regional = it } }
        }, "adblock-reload").apply { isDaemon = true; start() }
    }

    /** The main engine, waiting up to [waitMs] for it to finish loading; null if it isn't ready or couldn't be read. */
    fun get(waitMs: Long = 0): AdBlocker? {
        if (engine == null && waitMs > 0 && started.get()) ready.await(waitMs, TimeUnit.MILLISECONDS)
        return engine
    }

    /** Both engines' answer: an exception in either wins, then a block in either. */
    fun check(url: String, pageUrl: String, type: String, waitMs: Long = 0): AdBlocker.Verdict {
        val main = get(waitMs) ?: return AdBlocker.Verdict.NONE
        val a = main.check(url, pageUrl, type)
        val b = regional?.check(url, pageUrl, type) ?: AdBlocker.Verdict.NONE
        return when {
            a == AdBlocker.Verdict.ALLOW || b == AdBlocker.Verdict.ALLOW -> AdBlocker.Verdict.ALLOW
            a == AdBlocker.Verdict.BLOCK || b == AdBlocker.Verdict.BLOCK -> AdBlocker.Verdict.BLOCK
            else -> AdBlocker.Verdict.NONE
        }
    }

    fun hidingSelectors(pageUrl: String): List<String> {
        val main = get() ?: return emptyList()
        val out = LinkedHashSet(main.hidingSelectors(pageUrl))
        regional?.let { out += it.hidingSelectors(pageUrl) }
        return out.toList()
    }

    /** Dangerous sites (known to spread malware); false while the rules are still loading. */
    fun isDangerous(url: String): Boolean = get()?.isDangerous(url) == true

    /** Page script that adds the hiding rules once; a selector the browser doesn't understand is skipped, not the whole group. */
    fun hideScript(selectors: List<String>): String =
        "(function(s){var id='nexonic-adblock';if(document.getElementById(id))return;var st=document.createElement('style');st.id=id;" +
            "(document.head||document.documentElement).appendChild(st);var sh=st.sheet;if(!sh)return;" +
            "for(var i=0;i<s.length;i+=400){var c=s.slice(i,i+400);try{sh.insertRule(c.join(',')+'{display:none!important}',sh.cssRules.length)}" +
            "catch(e){for(var j=0;j<c.length;j++){try{sh.insertRule(c[j]+'{display:none!important}',sh.cssRules.length)}catch(e2){}}}}})(" +
            JSONArray(selectors).toString() + ");"

    /** The page shown instead of a site known to spread malware. */
    fun dangerPage(host: String, title: String, text: String): String {
        fun esc(s: String) = s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
        return "<!doctype html><meta name=viewport content='width=device-width'><title>${esc(title)}</title>" +
            "<body style='font:16px system-ui,sans-serif;margin:0;padding:32px 20px;background:#fff7f7;color:#1f1f1f'>" +
            "<h1 style='font-size:22px;color:#b3261e'>${esc(title)}</h1><p>${esc(text)}</p><p style='color:#666'>${esc(host)}</p></body>"
    }
}
