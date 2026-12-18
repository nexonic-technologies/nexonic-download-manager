package com.nexonic.downloadmanager.core

import org.junit.AfterClass
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Assume.assumeTrue
import org.junit.BeforeClass
import org.junit.Test
import java.io.File
import java.net.URL
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit

/**
 * Real downloads from scripts/bad-server.py, a server that misbehaves the way file hosts do (see the desktop tests of the
 * same name): every download finishes with exactly the right bytes, or keeps its progress and waits for a fresh link.
 */
class RealWorldServerTest {
    companion object {
        private var process: Process? = null
        private var base: String? = null

        @BeforeClass @JvmStatic fun start() {
            var dir: File? = File("").absoluteFile
            while (dir != null && !File(dir, "scripts/bad-server.py").exists()) dir = dir.parentFile
            val script = dir?.let { File(it, "scripts/bad-server.py") } ?: return
            val p = runCatching { ProcessBuilder("python3", script.path).start() }.getOrNull() ?: return
            val port = p.inputStream.bufferedReader().readLine()?.toIntOrNull()
            if (port == null) { p.destroy(); return }
            process = p; base = "http://127.0.0.1:$port"
        }

        @AfterClass @JvmStatic fun stop() { process?.destroy() }
    }

    private fun server(): String {
        val b = base
        // Skipped without Python, except where the checks require these tests (NDM_REQUIRE_BAD_SERVER=1).
        if (b == null && System.getenv("NDM_REQUIRE_BAD_SERVER") == "1") throw AssertionError("scripts/bad-server.py could not be started (python3 is missing)")
        assumeTrue("python3 is not available", b != null)
        URL("$b/reset").readBytes()
        return b!!
    }

    private class Outcome(val kind: String, val message: String?, val state: TransferState)

    /** One run until it finishes, fails, waits for a fresh link or is paused at [pauseAt] bytes. */
    private fun once(url: String, file: File, state: TransferState?, auto: Boolean, connections: Int, pauseAt: Long?): Outcome {
        val done = CountDownLatch(1)
        var outcome: Outcome? = null
        lateinit var t: Transfer
        val listener = object : TransferListener {
            override fun progress(state: TransferState, bytesPerSecond: Long) {
                if (pauseAt != null && state.written >= pauseAt) t.pause()
            }
            override fun finished(state: TransferState) { outcome = Outcome("finished", null, state); done.countDown() }
            override fun failed(message: String, state: TransferState) { outcome = Outcome("failed", message, state); done.countDown() }
            override fun retryLater(message: String, state: TransferState) { outcome = Outcome("retry", message, state); done.countDown() }
            override fun expired(message: String, state: TransferState) { outcome = Outcome("expired", message, state); done.countDown() }
            override fun paused(state: TransferState) { outcome = Outcome("paused", null, state); done.countDown() }
        }
        t = Transfer(DownloadRequest(url), file, connections, state, listener, auto = auto, copiedAfter = false)
        t.start()
        assertTrue("stuck: $url", done.await(150, TimeUnit.SECONDS))
        return outcome!!
    }

    /** Like the app: automatic retries at once, and a link refused part-way tried again a few times before it counts as expired. */
    private fun drive(url: String, file: File, state: TransferState? = null, auto: Boolean = true, connections: Int = 8, pauseAt: Long? = null): Outcome {
        var s = state
        var expiredTries = 0
        repeat(12) {
            val o = once(url, file, s, auto, connections, if (it == 0) pauseAt else null)
            s = o.state
            when {
                o.kind == "retry" -> {}
                o.kind == "expired" && ++expiredTries <= AutoRetry.EXPIRY_CHECKS -> {}
                else -> return o
            }
        }
        error("too many runs")
    }

    private fun fresh(name: String): File = File.createTempFile("ndm-$name", ".bin.part").also { it.delete() }

    private fun payload(b: String, v: Int) = URL("$b/payload/$v").readBytes()

    @Test fun downloadsFinishWithTheRightBytes() {
        val readTimeout = Http.readTimeoutMs
        Http.readTimeoutMs = 5_000
        try {
            for (scenario in listOf("ok", "noranges", "chunked", "closeend", "redirect", "noetag", "ignorerange", "wrongrange", "earlyclose",
                "shortlength", "flaky500", "hangheaders", "hangbody", "busy429", "busy503", "busy403", "slow")) {
                for (auto in listOf(true, false)) {
                    val b = server()
                    val f = fresh(scenario)
                    val o = drive("$b/s/$scenario/file.bin", f, auto = auto)
                    assertEquals("$scenario auto=$auto: ${o.message}", "finished", o.kind)
                    assertArrayEquals("$scenario auto=$auto: different bytes", payload(b, 1), f.readBytes())
                    f.delete()
                }
            }
        } finally { Http.readTimeoutMs = readTimeout }
    }

    @Test fun expiredLinksKeepTheirProgressAndContinueWithAFreshOne() {
        for (scenario in listOf("expire403", "expire404", "expire410", "expirehtml", "headerhtml")) {
            val b = server()
            val f = fresh(scenario)
            val o = drive("$b/s/$scenario/file.bin", f)
            assertEquals("$scenario: ${o.message}", "expired", o.kind)
            assertTrue("$scenario: progress lost", o.state.written > 0)
            val again = drive("$b/s/ok/file.bin", f, o.state)
            assertEquals("$scenario refreshed: ${again.message}", "finished", again.kind)
            assertArrayEquals("$scenario refreshed: different bytes", payload(b, 1), f.readBytes())
            f.delete()
        }
    }

    @Test fun pauseResumeAndChangedFiles() {
        var b = server()
        val f = fresh("pause")
        val paused = drive("$b/s/slow/file.bin", f, connections = 4, pauseAt = 2L * 1024 * 1024)
        assertEquals("paused", paused.kind)
        val resumed = drive("$b/s/slow/file.bin", f, paused.state)
        assertEquals("pause-resume: ${resumed.message}", "finished", resumed.kind)
        assertArrayEquals(payload(b, 1), f.readBytes())
        f.delete()
        for (scenario in listOf("changed", "resized")) {
            b = server()
            val g = fresh(scenario)
            val p = drive("$b/s/$scenario/file.bin", g, auto = false, connections = 2, pauseAt = 2L * 1024 * 1024)
            URL("$b/s/flipnow/$scenario").readBytes()
            val expected = URL("$b/s/$scenario/file.bin").readBytes()
            val r = drive("$b/s/$scenario/file.bin", g, p.state)
            assertEquals("$scenario: ${r.message}", "finished", r.kind)
            assertArrayEquals("$scenario: different bytes", expected, g.readBytes())
            g.delete()
        }
    }
}
