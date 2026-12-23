package com.nexonic.downloadmanager.core

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import kotlin.concurrent.thread

class SpeedLimiterTest {
    /** Many connections together stay at the limit: the parts one takes too early, all of them wait for. */
    @Test fun manyConnectionsStayAtTheLimit() {
        val limiter = SpeedLimiter(200_000)
        val taken = java.util.concurrent.atomic.AtomicLong()
        val end = System.nanoTime() + 3_000_000_000
        List(16) {
            thread {
                while (System.nanoTime() < end) {
                    val n = limiter.step(65536)
                    taken.addAndGet(n.toLong())
                    limiter.take(n) { System.nanoTime() < end }
                }
            }
        }.forEach { it.join() }
        // One second's worth at the start, three seconds at the limit and one last step for each connection.
        assertTrue("${taken.get()}", taken.get() <= 200_000L * 4 + 16 * 25_000)
        assertTrue("${taken.get()}", taken.get() >= 200_000L * 2)
    }

    @Test fun aNewLimitEndsTheWait() {
        val limiter = SpeedLimiter(1000)
        limiter.take(1000)
        val start = System.nanoTime()
        thread { Thread.sleep(300); limiter.bytesPerSecond = 0 }
        limiter.take(20_000)
        assertTrue((System.nanoTime() - start) / 1e9 < 2)
    }

    @Test fun smallStepsOnlyWhenTheLimitIsLow() {
        assertEquals(65536, SpeedLimiter().step(65536))
        assertEquals(4096, SpeedLimiter(1000).step(65536))
        assertEquals(65536, SpeedLimiter(10_000_000).step(65536))
    }
}
