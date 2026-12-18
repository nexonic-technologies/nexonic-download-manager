import Foundation
@testable import NexonicCore
import XCTest

/// Real downloads from scripts/bad-server.py, a server that misbehaves the way file hosts do (see the Windows tests of the
/// same name): every download finishes with exactly the right bytes, or keeps its progress and waits for a fresh link.
final class RealWorldServerTests: XCTestCase {
    private static var process: Process?
    private static var base: String?

    override class func setUp() {
        let root = URL(fileURLWithPath: #filePath).deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent().deletingLastPathComponent()
        let script = root.appendingPathComponent("scripts/bad-server.py").path
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/env")
        p.arguments = ["python3", script]
        let out = Pipe(); p.standardOutput = out
        guard (try? p.run()) != nil else { return }
        var line = Data()
        while true {
            let byte = out.fileHandleForReading.readData(ofLength: 1)
            if byte.isEmpty || byte == Data("\n".utf8) { break }
            line.append(byte)
        }
        if let port = Int(String(decoding: line, as: UTF8.self)) { process = p; base = "http://127.0.0.1:\(port)" } else { p.terminate() }
    }
    override class func tearDown() { process?.terminate() }

    private func server() throws -> String {
        guard let base = Self.base else {
            // Skipped without Python, except where the checks require these tests (NDM_REQUIRE_BAD_SERVER=1).
            if ProcessInfo.processInfo.environment["NDM_REQUIRE_BAD_SERVER"] == "1" {
                XCTFail("scripts/bad-server.py could not be started (python3 is missing)")
            }
            throw XCTSkip("python3 is not available")
        }
        _ = try Data(contentsOf: URL(string: base + "/reset")!)
        return base
    }

    private func fresh(_ scenario: String, _ base: String) throws -> DownloadRecord {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent("ndm-badserver/\(scenario)-\(UUID().uuidString.prefix(6))")
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        return DownloadRecord(url: URL(string: "\(base)/s/\(scenario)/file.bin")!, folder: folder, fileName: "file.bin")
    }

    private final class Box: @unchecked Sendable { let lock = NSLock(); var record: DownloadRecord; var changes = 0; init(_ r: DownloadRecord) { record = r } }

    /// Runs the download like the app: automatic retries at once, the list saved and loaded between runs.
    private func drive(_ start: DownloadRecord, auto: Bool, connections: Int = 8, pauseAt: Int64? = nil) throws -> DownloadRecord {
        var r = start
        var pauseAt = pauseAt
        for _ in 0..<12 {
            var options = TransferOptions(); options.readTimeoutSeconds = 5; options.autoConnections = auto
            let t = Transfer(record: r, connections: connections, limiter: SpeedLimiter(), options: options)
            let box = Box(r)
            t.onChange = { rec in box.lock.lock(); box.record = rec; box.changes += 1; box.lock.unlock() }
            t.start()
            let deadline = Date().addingTimeInterval(120)
            var seenActive = false
            while Date() < deadline {
                Thread.sleep(forTimeInterval: 0.05)
                box.lock.lock(); let now = box.record; let changed = box.changes > 0; box.lock.unlock()
                if now.status.isActive { seenActive = true }
                if let at = pauseAt, now.received >= at, now.status.isActive { pauseAt = nil; t.pause() }
                // Only what this run reported counts: the record it started from may already say failed or paused.
                if changed, [.finished, .failed, .paused].contains(now.status), seenActive || now.status != .paused || now.awaitingRefresh == true { r = now; break }
            }
            guard Date() < deadline else {
                box.lock.lock(); let now = box.record; box.lock.unlock()
                t.pause(); XCTFail("Stuck: \(now.status) \(now.received) \(now.error ?? "")"); return now
            }
            if r.status == .failed, r.retryAt != nil {
                r = try JSONDecoder().decode(DownloadRecord.self, from: JSONEncoder().encode(r))
                continue
            }
            break
        }
        return r
    }

    private func payload(_ base: String, _ version: Int) throws -> Data { try Data(contentsOf: URL(string: "\(base)/payload/\(version)")!) }

    private func assertFile(_ r: DownloadRecord, _ expected: Data, _ name: String) {
        XCTAssertEqual(r.status, .finished, "\(name): \(r.error ?? "")")
        guard let path = r.savedPath else { return XCTFail("\(name): no saved file") }
        XCTAssertEqual(try? Data(contentsOf: URL(fileURLWithPath: path)), expected, "\(name): different bytes")
        let others = ((try? FileManager.default.contentsOfDirectory(atPath: r.folder.path)) ?? []).filter { $0 != (path as NSString).lastPathComponent }
        XCTAssertEqual(others, [], "\(name): leftover files")
    }

    func testDownloadsFinishWithTheRightBytes() throws {
        for scenario in ["ok", "noranges", "chunked", "closeend", "redirect", "noetag", "ignorerange", "wrongrange", "earlyclose",
                         "shortlength", "flaky500", "hangheaders", "hangbody", "busy429", "busy503", "busy403", "slow"] {
            for auto in [true, false] {
                let base = try server()
                assertFile(try drive(try fresh(scenario, base), auto: auto), try payload(base, 1), "\(scenario) auto=\(auto)")
            }
        }
    }

    func testExpiredLinksKeepTheirProgressAndContinueWithAFreshOne() throws {
        for scenario in ["expire403", "expire404", "expire410", "expirehtml", "headerhtml"] {
            let base = try server()
            var r = try drive(try fresh(scenario, base), auto: true)
            XCTAssertEqual(r.status, .paused, "\(scenario): \(r.error ?? "")")
            XCTAssertEqual(r.awaitingRefresh, true, scenario)
            XCTAssertGreaterThan(r.received, 0, "\(scenario): progress lost")
            r.url = URL(string: "\(base)/s/ok/file.bin")!; r.awaitingRefresh = nil; r.error = nil
            assertFile(try drive(r, auto: true), try payload(base, 1), "\(scenario) refreshed")
        }
    }

    func testPauseResumeAndChangedFiles() throws {
        var base = try server()
        let paused = try drive(try fresh("slow", base), auto: true, connections: 4, pauseAt: 2 * 1024 * 1024)
        XCTAssertEqual(paused.status, .paused)
        assertFile(try drive(paused, auto: true), try payload(base, 1), "pause-resume")
        for scenario in ["changed", "resized"] {
            base = try server()
            let r = try drive(try fresh(scenario, base), auto: false, connections: 2, pauseAt: 2 * 1024 * 1024)
            _ = try Data(contentsOf: URL(string: "\(base)/s/flipnow/\(scenario)")!)
            let expected = try Data(contentsOf: URL(string: "\(base)/s/\(scenario)/file.bin")!)
            assertFile(try drive(r, auto: true), expected, scenario)
        }
    }

    func testSmallAndEmptyFiles() throws {
        let base = try server()
        assertFile(try drive(try fresh("small", base), auto: true), try Data(contentsOf: URL(string: "\(base)/s/small/x")!), "small")
        assertFile(try drive(try fresh("empty", base), auto: true), Data(), "empty")
    }
}
