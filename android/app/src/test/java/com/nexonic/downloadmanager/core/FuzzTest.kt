package com.nexonic.downloadmanager.core

import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import kotlin.random.Random

/**
 * Random-input tests: every parser that reads text from outside (servers, feeds, shared text, the video engine, curl
 * commands, file names) gets thousands of damaged versions of real examples. None may throw an error it doesn't promise
 * or take more than two seconds. Pull requests use a fixed seed; the nightly Fuzz workflow sets NDM_FUZZ_SEED and
 * NDM_FUZZ_ROUNDS to try new inputs. A failure names the seed, so it can be run again.
 */
class FuzzTest {
    private val seeds = listOf(
        "curl 'https://example.com/a.zip' -H 'Cookie: a=b' -H 'Referer: https://x' --compressed -o out.zip -u user:pw --data-raw 'x=1'",
        "<rss><channel><item><title>Show S01E02 1080p</title><enclosure url=\"https://x/a.torrent\" length=\"123\"/><link>https://x</link><guid>1</guid><pubDate>Mon, 01 Jan 2024 00:00:00 GMT</pubDate></item></channel></rss>",
        "<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><title>a</title><link href=\"https://x/b.zip\"/><id>q</id></entry></feed>",
        "https://a.com/x.zip\nhttps://b.com/y.zip\thttp://c/d e https://x/[01-10].jpg",
        "{\"_type\":\"playlist\",\"title\":\"t\",\"entries\":[{\"url\":\"https://y/1\",\"title\":\"a\",\"id\":\"1\",\"ie_key\":\"Youtube\"},{\"id\":\"2\"}]}",
        "{\"id\":\"1\",\"url\":\"https://www.youtube.com/watch?v=1\",\"title\":\"x\",\"duration\":12.5,\"playlist_uploader\":\"me\",\"timestamp\":1700000000}",
        "Some org:1.2.3.4-1.2.3.255\n001.002.003.004 - 001.002.003.010 , 000 , x\n# c\n::1-::ff",
        "attachment; filename*=UTF-8''%E2%82%AC%20rates.pdf; filename=\"=?UTF-8?B?w6kudHh0?=\"",
        "Mon-Fri 09:00-17:00 300\nDaily 23:00-07:00 0\nweekends 10:00-12:00 50",
        "nexonic://add?url=https%3A%2F%2Fx%2Fa.zip&url=https%3A%2F%2Fy%2Fb.iso",
        "22:00-07:00",
    )

    private val pieces = listOf(
        "\"", "'", "\\", "\n", "\r", "%", "%%", "=:", ":", "@", "-", "--", "<", ">", "&", "&#x0;", "]]>", "\u202E", "\u0000",
        "99999999999999999999", "-1", "\u0663", "\uD83C\uDF89", "\t", " ", "0x", "\${", "{", "}", "[", "]", "\uD800", "1e308",
        "NaN", "-0", "=?", "?=", "''",
    )

    private fun mutate(rng: Random, s: String): String {
        val sb = StringBuilder(s)
        repeat(rng.nextInt(1, 8)) {
            val at = if (sb.isEmpty()) 0 else rng.nextInt(sb.length)
            when (rng.nextInt(5)) {
                0 -> if (sb.isNotEmpty()) sb.delete(at, minOf(sb.length, at + rng.nextInt(1, 6)))
                1 -> sb.insert(at, pieces[rng.nextInt(pieces.size)])
                2 -> sb.insert(at, rng.nextInt(0, 0x3000).toChar())
                3 -> if (sb.isNotEmpty()) sb.setCharAt(at, rng.nextInt(32, 127).toChar())
                else -> sb.insert(at, sb.substring(at, minOf(sb.length, at + rng.nextInt(1, 30))))
            }
        }
        return sb.toString()
    }

    /** Each parser, with the names of the errors it may throw for broken input. */
    private val parsers: List<Triple<String, (String) -> Any?, Set<String>>> = listOf(
        Triple("curl", { s -> CurlCommand.parse(s) }, emptySet()),
        Triple("curl split", { s -> CurlCommand.split(s) }, setOf("Problem")),  // "A quote is not closed."
        Triple("feeds", { s -> Feeds.parse(s.toByteArray()) }, setOf("IOException", "SAXParseException", "SAXException")),
        Triple("feed size", { s -> Feeds.parseSize(s) }, emptySet()),
        Triple("episode", { s -> Feeds.episodeKey(s) }, emptySet()),
        Triple("links", { s -> Links.split(s) }, emptySet()),
        Triple("unwrap", { s -> Links.unwrap(s) }, emptySet()),
        Triple("direct", { s -> Links.direct(s) }, emptySet()),
        Triple("playlists", { s -> Playlists.parse(s) }, emptySet()),
        Triple("profile batch line", { s -> ProfileBatch.parseLine(s) }, emptySet()),
        Triple("instagram page", { s -> InstagramPage.read(s) }, emptySet()),
        Triple("blocklist", { s -> TorrentBlocklist.parse(ByteArrayInputStream(s.toByteArray())) }, setOf("IOException")),
        Triple("content disposition", { s -> FileNames.fromContentDisposition(s) }, emptySet()),
        Triple("name from link", { s -> FileNames.fromUrl(s) }, emptySet()),
        Triple("sanitize", { s -> FileNames.sanitize(s) }, emptySet()),
        Triple("batch pattern", { s -> BatchPattern.expand(s, 2000) }, emptySet()),
        Triple("speed schedule", { s -> SpeedSchedule.parse(s) }, emptySet()),
        Triple("quiet hours", { s -> QuietHours.parse(s) }, emptySet()),
        Triple("bookmarks", { s -> Bookmarks.parse(s) }, emptySet()),
        Triple("shared link", { s -> DownloadPopup.qrLinks(s) }, emptySet()),
        Triple("file link", { s -> DownloadPopup.fileLink(s) }, emptySet()),
    )

    @Test fun parsersSurviveDamagedInput() {
        val seed = System.getenv("NDM_FUZZ_SEED")?.toIntOrNull() ?: 20261218
        val rounds = System.getenv("NDM_FUZZ_ROUNDS")?.toIntOrNull() ?: 1000
        val rng = Random(seed)
        // One example per parser and error: the first input that showed it.
        val problems = linkedMapOf<String, String>()
        for (round in 0 until rounds) {
            if (problems.size >= 20) break
            for (example in seeds) {
                val input = mutate(rng, example)
                for ((name, run, allowed) in parsers) {
                    val start = System.nanoTime()
                    try { run(input) } catch (e: Throwable) {
                        if (e.javaClass.simpleName !in allowed) problems.putIfAbsent("$name: ${e.javaClass.name}", "${e.message} — input ${escape(input)}")
                    }
                    val ms = (System.nanoTime() - start) / 1_000_000
                    if (ms > 2000) problems.putIfAbsent("$name: slow", "$ms ms — input ${escape(input)}")
                }
            }
        }
        assertTrue("NDM_FUZZ_SEED=$seed NDM_FUZZ_ROUNDS=$rounds\n" + problems.entries.joinToString("\n") { "${it.key}: ${it.value}" }, problems.isEmpty())
    }

    /** The input as a Kotlin string literal, exactly (also lone surrogates and control characters), for a new test. */
    private fun escape(s: String): String = buildString {
        append('"')
        for (c in s.take(400)) append(
            when {
                c == '"' || c == '\\' || c == '$' -> "\\$c"
                c < ' ' || c > '~' -> "\\u%04X".format(c.code)
                else -> c.toString()
            }
        )
        append('"')
    }
}
