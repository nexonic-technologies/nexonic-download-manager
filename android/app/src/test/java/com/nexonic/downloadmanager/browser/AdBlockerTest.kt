package com.nexonic.downloadmanager.browser

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class AdBlockerTest {
    private val engine = AdBlocker(
        """
        {"version":1,
         "hosts":{"block":["ads.test"],"block3p":["tracker.test"],"allow":["ok.ads.test"],"allowSite":["safe.test"]},
         "patterns":[{"p":"/banner/*/ad.","t":["image"]},{"p":"||cdn.test/promo^","tp":1},{"p":"||cdn.test/promo/keep^","a":1},
                     {"p":"/popunder.js","i":1},{"p":"/sponsor-","d":["news.test"]}],
         "cosmetic":{"generic":[".ad",".promo"],"sites":{"news.test":[".side-ad"]},"exceptions":{"news.test":[".promo"]}}}
        """.trimIndent(),
    )

    @Test fun hostsAndSubdomains() {
        assertEquals(AdBlocker.Verdict.BLOCK, engine.check("https://x.ads.test/a.js", "https://news.test/", "script"))
        assertEquals(AdBlocker.Verdict.ALLOW, engine.check("https://ok.ads.test/a.js", "https://news.test/", "script"))
        assertEquals(AdBlocker.Verdict.NONE, engine.check("https://badads.test/a.js", "https://news.test/", "script"))
    }

    @Test fun thirdPartyOnlyHosts() {
        assertEquals(AdBlocker.Verdict.BLOCK, engine.check("https://tracker.test/p.gif", "https://news.test/", "image"))
        assertEquals(AdBlocker.Verdict.NONE, engine.check("https://tracker.test/p.gif", "https://www.tracker.test/", "image"))
    }

    @Test fun patternsTypesExceptionsAndImportant() {
        assertEquals(AdBlocker.Verdict.BLOCK, engine.check("https://img.test/banner/300x250/ad.png", "https://news.test/", "image"))
        assertEquals(AdBlocker.Verdict.NONE, engine.check("https://img.test/banner/300x250/ad.png", "https://news.test/", "script"))
        assertEquals(AdBlocker.Verdict.BLOCK, engine.check("https://cdn.test/promo/x.js", "https://news.test/", "script"))
        assertEquals(AdBlocker.Verdict.ALLOW, engine.check("https://cdn.test/promo/keep/x.js", "https://news.test/", "script"))
        assertEquals(AdBlocker.Verdict.BLOCK, engine.check("https://any.test/popunder.js", "https://news.test/", "script"))
        assertEquals(AdBlocker.Verdict.BLOCK, engine.check("https://news.test/sponsor-box.js", "https://news.test/", "script"))
        assertEquals(AdBlocker.Verdict.NONE, engine.check("https://other.test/sponsor-box.js", "https://other.test/", "script"))
    }

    @Test fun allowedSitesSkipEverything() {
        assertEquals(AdBlocker.Verdict.ALLOW, engine.check("https://ads.test/a.js", "https://www.safe.test/page", "script"))
        assertTrue(engine.hidingSelectors("https://safe.test/").isEmpty())
    }

    @Test fun elementHiding() {
        val hidden = engine.hidingSelectors("https://www.news.test/story")
        assertTrue(".ad" in hidden && ".side-ad" in hidden); assertFalse(".promo" in hidden)
        assertTrue(".promo" in engine.hidingSelectors("https://other.test/"))
    }

    @Test fun helpers() {
        assertEquals("example.co.uk", AdBlocker.site("shop.example.co.uk"))
        assertEquals("example.com", AdBlocker.site("a.b.example.com"))
        assertEquals("banner", AdBlocker.bestToken("/banner/*/ad."))
        assertNull(AdBlocker.bestToken("/ban*"))
        assertEquals("script", AdBlocker.typeOf("https://x.test/a.js?v=1", false, null))
        assertEquals("main_frame", AdBlocker.typeOf("https://x.test/", true, null))
        assertTrue(AdBlocker.toRegex("||ads.test^", false)!!.containsMatchIn("https://cdn.ads.test/x"))
        assertFalse(AdBlocker.toRegex("||ads.test^", false)!!.containsMatchIn("https://badads.test/x"))
    }

    @Test fun realRulesFromTheApp() {
        val file = java.io.File("src/main/assets/adblock/engine.json")
        val real = AdBlocker(file.readText())
        assertTrue(real.filterCount > 50_000)
        val page = "https://www.example-news.com/article"
        assertEquals(AdBlocker.Verdict.BLOCK, real.check("https://securepubads.g.doubleclick.net/tag/js/gpt.js", page, "script"))
        assertEquals(AdBlocker.Verdict.BLOCK, real.check("https://www.google-analytics.com/analytics.js", page, "script"))
        assertEquals(AdBlocker.Verdict.NONE, real.check("https://cdn.jsdelivr.net/npm/vue@3/dist/vue.global.js", page, "script"))
        assertEquals(AdBlocker.Verdict.NONE, real.check("https://www.example-news.com/static/app.css", page, "stylesheet"))
        assertTrue(real.hidingSelectors(page).size > 1000)
        val start = System.nanoTime()
        repeat(5000) { real.check("https://static.example-cdn.com/assets/img/photo-$it.jpg?w=640", page, "image") }
        assertTrue("checks are fast", (System.nanoTime() - start) / 1_000_000 < 5000)
    }

    @Test fun dangerousSites() {
        val e = AdBlocker("""{"version":1,"hosts":{},"patterns":[],"cosmetic":{"generic":[]},"malware":["evil.test"]}""")
        assertTrue(e.isDangerous("https://evil.test/setup.exe"))
        assertTrue(e.isDangerous("http://cdn.evil.test/a.zip"))
        assertFalse(e.isDangerous("https://notevil.test/"))
        assertFalse(engine.isDangerous("https://evil.test/"))
    }

    @Test fun regionsByLanguage() {
        assertEquals("region-de", AdBlock.regionFor("de"))
        assertEquals("region-ru", AdBlock.regionFor("uk-UA"))
        assertNull(AdBlock.regionFor("en"))
    }

    @Test fun regionalRulesRead() {
        val files = java.io.File("src/main/assets/adblock").listFiles { f -> f.name.startsWith("engine-region-") }.orEmpty()
        assertEquals(8, files.size)
        for (f in files) assertTrue(f.name, AdBlocker(f.readText()).filterCount > 100)
    }
}
