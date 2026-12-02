package com.nexonic.downloadmanager.core

import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.io.File
import java.io.IOException
import java.util.Random
import java.util.concurrent.CountDownLatch
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicInteger

/** 0.37: temporary problems are tried again later, and an expired link waits for a fresh one, keeping what arrived. */
class AutoRetryTest {
    private val content = ByteArray(2 * 1024 * 1024).also { Random(3).nextBytes(it) }
    private val ranged = AtomicInteger()
    /** Per ranged request (from 1): 0 = the part, -1 = close at once, -2 = half the part then close, else a status. */
    @Volatile private var answer: (Int) -> Int = { 0 }
    private lateinit var server: MiniHttpServer
    private lateinit var dir: File

    @Before fun setUp() {
        dir = kotlin.io.path.createTempDirectory("ndm-retry").toFile()
        server = MiniHttpServer()
        server.createContext("/f.bin") { ex ->
            val range = ex.requestHeaders.getFirst("Range")
            val what = if (range == null) 0 else answer(ranged.incrementAndGet())
            when {
                what == -1 -> ex.close()
                what > 0 -> { ex.sendResponseHeaders(what, -1); ex.close() }
                else -> {
                    var start = 0; var end = content.size - 1; var code = 200
                    ex.responseHeaders.add("ETag", "\"v1\"")
                    if (range != null) {
                        val m = Regex("bytes=(\\d+)-(\\d*)").find(range)!!
                        start = m.groupValues[1].toInt()
                        if (m.groupValues[2].isNotEmpty()) end = minOf(end, m.groupValues[2].toInt())
                        code = 206
                        ex.responseHeaders.add("Content-Range", "bytes $start-$end/${content.size}")
                    }
                    val len = end - start + 1
                    ex.sendResponseHeaders(code, len.toLong())
                    runCatching { ex.responseBody.write(content, start, if (what == -2) len / 2 else len); ex.responseBody.flush() }
                    ex.close()
                }
            }
        }
        server.start()
    }

    @After fun tearDown() { server.stop(); dir.deleteRecursively() }

    private class Outcome : TransferListener {
        val latch = CountDownLatch(1)
        @Volatile var kind = ""
        @Volatile var message = ""
        @Volatile var state: TransferState? = null
        override fun progress(state: TransferState, bytesPerSecond: Long) {}
        override fun finished(state: TransferState) { kind = "finished"; this.state = state; latch.countDown() }
        override fun failed(message: String, state: TransferState) { kind = "failed"; this.message = message; this.state = state; latch.countDown() }
        override fun retryLater(message: String, state: TransferState) { kind = "retry"; this.message = message; this.state = state; latch.countDown() }
        override fun expired(message: String, state: TransferState) { kind = "expired"; this.message = message; this.state = state; latch.countDown() }
    }

    private fun run(file: File, initial: TransferState? = null): Outcome {
        val o = Outcome()
        Transfer(DownloadRequest("http://127.0.0.1:${server.port}/f.bin"), file, 1, initial, o, maxRetries = 1, copiedAfter = false).start()
        assertTrue("timed out", o.latch.await(60, TimeUnit.SECONDS))
        return o
    }

    @Test fun waitsGrowUpToFiveMinutes() {
        assertEquals(30_000L, AutoRetry.delayMs(1))
        assertEquals(60_000L, AutoRetry.delayMs(2))
        assertEquals(240_000L, AutoRetry.delayMs(4))
        assertEquals(300_000L, AutoRetry.delayMs(5))
        assertEquals(300_000L, AutoRetry.delayMs(50))
    }

    @Test fun onlyTemporaryProblemsAreRetried() {
        assertTrue(AutoRetry.isTemporary(IOException("The connection closed early")))
        assertTrue(AutoRetry.isTemporary(java.net.SocketTimeoutException("read timed out")))
        assertTrue(AutoRetry.isTemporary(HttpStatusException(503)))
        assertFalse(AutoRetry.isTemporary(HttpStatusException(404)))
        assertFalse(AutoRetry.isTemporary(IOException("write failed: ENOSPC (No space left on device)")))
        assertFalse(AutoRetry.isTemporary(NotEnoughSpace("Not enough free space")))
        assertTrue(AutoRetry.describe(java.net.UnknownHostException("x")).contains("could not be found"))
    }

    @Test fun anExpiredLinkKeepsWhatArrived() {
        answer = { n -> when (n) { 1 -> 0; 2 -> -2; else -> 403 } }  // check, half a part, then the address stops working
        val o = run(File(dir, "a.bin"))
        assertEquals("expired", o.kind)
        assertTrue(o.message.contains("expired"))
        assertTrue(o.state!!.written > 0)
    }

    @Test fun aLostConnectionIsRetriedLaterAndThenFinishes() {
        answer = { n -> when (n) { 1 -> 0; 2 -> -2; else -> -1 } }
        val f = File(dir, "b.bin")
        val first = run(f)
        assertEquals("retry", first.kind)
        assertTrue(first.message.contains("Trying again automatically"))
        val kept = first.state!!
        assertTrue(kept.written > 0)
        answer = { 0 }
        val second = run(f, kept)
        assertEquals("finished", second.kind)
        assertNotNull(second.state)
        assertTrue(content.contentEquals(f.readBytes()))
    }

    @Test fun aMissingFileIsFinal() {
        answer = { 404 }
        val o = run(File(dir, "c.bin"))
        assertEquals("failed", o.kind)
        assertTrue(o.message.contains("404"))
    }
}
