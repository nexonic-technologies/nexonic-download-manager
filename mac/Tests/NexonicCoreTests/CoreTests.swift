import XCTest
@testable import NexonicCore

final class CoreTests: XCTestCase {
    func testPlanCoversWholeFile() {
        let segs = SegmentPlanner.plan(size: 10_000_000, connections: 8)
        XCTAssertEqual(segs.count, 8)
        XCTAssertEqual(segs.first?.start, 0)
        XCTAssertEqual(segs.last?.end, 9_999_999)
        for (a, b) in zip(segs, segs.dropFirst()) { XCTAssertEqual(a.end + 1, b.start) }
    }

    func testSmallFilesUseFewerSegments() {
        XCTAssertEqual(SegmentPlanner.plan(size: 600_000, connections: 8).count, 1)
        XCTAssertEqual(SegmentPlanner.plan(size: nil, connections: 8), [Segment(id: 0, start: 0, end: -1)])
    }

    func testSplitHalvesTheLargestRemainingRange() {
        var segs = SegmentPlanner.plan(size: 8_000_000, connections: 2)
        segs[0].written = segs[0].length!
        segs[1].written = 1_000_000
        let split = SegmentPlanner.splitLargest(segs, nextID: 2)!
        XCTAssertEqual(split.index, 1)
        XCTAssertEqual(split.added.end, 7_999_999)
        XCTAssertEqual(split.newEnd + 1, split.added.start)
        XCTAssertEqual(split.added.start - (segs[1].start + segs[1].written), (segs[1].remaining) / 2)
        segs[1].written = segs[1].length! - 100
        XCTAssertNil(SegmentPlanner.splitLargest(segs, nextID: 2))
    }

    func testFileNames() {
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"report.pdf\""), "report.pdf")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=a.txt; filename*=UTF-8''r%C3%A9sum%C3%A9.pdf"), "résumé.pdf")
        // A ';' inside a quoted name is part of the name; ISO-8859-1 names are read as such.
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"Report; final.pdf\""), "Report; final.pdf")
        // Names as servers really send them: UTF-8 read as Latin-1, %-escapes and MIME encoded words.
        let garbled = String("گزارش.pdf".utf8.map { Character(Unicode.Scalar($0)) })
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"\(garbled)\""), "گزارش.pdf")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"%D0%BE%D1%82%D1%87%D1%91%D1%82%202026.zip\""), "отчёт 2026.zip")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"=?UTF-8?B?5oql5ZGKLmRvY3g=?=\""), "报告.docx")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"=?ISO-8859-1?Q?caf=E9.txt?=\""), "café.txt")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"résumé.pdf\""), "résumé.pdf")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"100% done.txt\""), "100% done.txt")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename*=ISO-8859-1''r%E9sum%E9.pdf"), "résumé.pdf")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename*=\"UTF-8''q%20d.txt\""), "q d.txt")
        XCTAssertEqual(FileNames.fromContentDisposition("attachment; filename=\"\"; filename=good.bin"), "good.bin")
        XCTAssertNil(FileNames.fromContentDisposition("attachment"))
        XCTAssertEqual(FileNames.sanitize("../../etc/passwd"), "_.._etc_passwd")
        // Multi-byte names fit the 255-byte file-system limit and keep their extension (no character cut in half).
        let cjk = FileNames.sanitize(String(repeating: "\u{4E2D}", count: 150) + ".mp4")
        XCTAssertLessThanOrEqual(cjk.utf8.count, FileNames.maxNameBytes)
        XCTAssertTrue(cjk.hasSuffix(".mp4"))
        let emoji = FileNames.sanitize(String(repeating: "\u{1F600}", count: 80) + ".zip")
        XCTAssertLessThanOrEqual(emoji.utf8.count, FileNames.maxNameBytes)
        XCTAssertTrue(emoji.hasSuffix(".zip") && !emoji.contains("\u{FFFD}"))
        XCTAssertEqual(FileNames.sanitize("short.pdf"), "short.pdf")
        XCTAssertEqual(FileNames.fromURL(URL(string: "https://example.com/files/My%20File.zip?x=1")!), "My File.zip")
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        FileManager.default.createFile(atPath: dir.appendingPathComponent("a.zip").path, contents: Data())
        XCTAssertEqual(FileNames.unique("a.zip", in: dir).lastPathComponent, "a (1).zip")
    }

    func testCategories() {
        XCTAssertEqual(FileCategory(fileName: "x.MKV"), .video)
        XCTAssertEqual(FileCategory(fileName: "setup.dmg"), .programs)
        XCTAssertEqual(FileCategory(fileName: "noext"), .other)
    }

    func testSpeedLimiter() {
        let l = SpeedLimiter(bytesPerSecond: 1000)
        let t = Date()
        XCTAssertEqual(l.consume(1000, now: t), 0)
        XCTAssertEqual(l.consume(500, now: t), 0.5, accuracy: 0.01)
        XCTAssertEqual(SpeedLimiter().consume(1 << 30), 0)
    }

    func testAChangedLimitEndsTheWait() async throws {
        let shared = SpeedLimiter(bytesPerSecond: 1000), own = SpeedLimiter()
        XCTAssertEqual(SpeedLimiter(bytesPerSecond: 1000).consume(100_000), 99, accuracy: 0.5)
        let start = Date()
        DispatchQueue.global().asyncAfter(deadline: .now() + 0.3) { shared.setLimit(bytesPerSecond: 0) }
        try await SpeedLimiter.pace(100_000, shared, own)  // 99 seconds at this limit
        XCTAssertLessThan(Date().timeIntervalSince(start), 5)
        shared.setLimit(bytesPerSecond: 1000)
        SpeedLimiter.hold(100_000, shared, own, longest: 0.5) { true }
        SpeedLimiter.hold(100_000, shared, own, longest: 60) { false }
        XCTAssertLessThan(Date().timeIntervalSince(start), 10)
    }

    func testNativeMessageRoundTrip() throws {
        let data = try NativeMessaging.encode(["type": "ping"])
        XCTAssertEqual(data.prefix(4), Data([15, 0, 0, 0]))
        let pipe = Pipe()
        pipe.fileHandleForWriting.write(data)
        try pipe.fileHandleForWriting.close()
        let msg = try NativeMessaging.read(from: pipe.fileHandleForReading)
        XCTAssertEqual(msg?["type"] as? String, "ping")
    }

    func testInboxAcceptsOnlyWebLinks() throws {
        XCTAssertNil(DownloadJob(url: "file:///etc/passwd").validURL)
        XCTAssertNil(DownloadJob(url: "javascript:alert(1)").validURL)
        XCTAssertNotNil(DownloadJob(url: "https://example.com/a.zip").validURL)
        let inbox = Inbox(folder: FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString))
        try inbox.drop(DownloadJob(url: "https://example.com/a.zip", cookies: "s=1"))
        let jobs = inbox.collect()
        XCTAssertEqual(jobs.first?.cookies, "s=1")
        XCTAssertTrue(inbox.collect().isEmpty)
    }
}
