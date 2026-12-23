import Foundation

/// Token bucket shared by every transfer. `bytesPerSecond == 0` means no limit.
public final class SpeedLimiter: @unchecked Sendable {
    private let lock = NSLock()
    private var rate: Double = 0
    private var tokens: Double = 0
    private var last = Date()
    private var changes = 0  // counts setLimit calls: a changed limit ends every wait

    public init(bytesPerSecond: Int = 0) { setLimit(bytesPerSecond: bytesPerSecond) }

    public func setLimit(bytesPerSecond: Int) {
        lock.lock(); defer { lock.unlock() }
        rate = Double(max(0, bytesPerSecond))
        tokens = rate
        last = Date()
        changes += 1
    }

    /// Takes `bytes` from the bucket and returns how long the caller should wait before reading more.
    public func consume(_ bytes: Int, now: Date = Date()) -> TimeInterval {
        lock.lock(); defer { lock.unlock() }
        guard rate > 0 else { return 0 }
        tokens = min(rate, tokens + now.timeIntervalSince(last) * rate)
        last = now
        tokens -= Double(bytes)
        return tokens >= 0 ? 0 : min(300, -tokens / rate)
    }

    private var version: Int { lock.lock(); defer { lock.unlock() }; return changes }

    private static let slice: TimeInterval = 0.25

    /// Counts `bytes` against both limits and blocks the caller as long as the slower one asks, at most `longest`
    /// seconds (the rest is waited after the next bytes). A changed limit, or `going` saying no, ends the wait at once.
    static func hold(_ bytes: Int, _ a: SpeedLimiter, _ b: SpeedLimiter, longest: TimeInterval, going: () -> Bool) {
        let seen = (a.version, b.version)
        var left = min(longest, max(a.consume(bytes), b.consume(bytes)))
        while left > 0, going(), a.version == seen.0, b.version == seen.1 {
            Thread.sleep(forTimeInterval: min(left, slice))
            left -= slice
        }
    }

    /// The same for a task: the whole wait, ended by a changed limit or a cancelled task.
    static func pace(_ bytes: Int, _ a: SpeedLimiter, _ b: SpeedLimiter) async throws {
        let seen = (a.version, b.version)
        var left = max(a.consume(bytes), b.consume(bytes))
        while left > 0, a.version == seen.0, b.version == seen.1 {
            try await Task.sleep(nanoseconds: UInt64(min(left, slice) * 1_000_000_000))
            left -= slice
        }
    }
}
