import Foundation
import NexonicTorrent
import XCTest

/// Runs only when NDM_LIVE_TORRENT names a .torrent file (a free Linux image): joins the real swarm for a minute the
/// way the app does (default settings) and prints what each network connection got from each tracker.
final class LiveTrackerProbe: XCTestCase {
    func testLiveSwarm() async throws {
        guard let path = ProcessInfo.processInfo.environment["NDM_LIVE_TORRENT"], !path.isEmpty else { throw XCTSkip("Set NDM_LIVE_TORRENT to run.") }
        let temporary = FileManager.default.temporaryDirectory.path
        let base = URL(fileURLWithPath: temporary.hasPrefix("/var/") ? "/private" + temporary : temporary)
        let root = base.appendingPathComponent("ndm-live-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(at: root) }
        let preview = try await TorrentSource.preview(path, stateDirectory: root.appendingPathComponent("preview"))
        let metainfo = try XCTUnwrap(preview.metainfo)
        let engine = try NativeTorrentSession(stateDirectory: root.appendingPathComponent("state"))
        defer { engine.close() }
        _ = try engine.call(["action": "add", "id": "live", "preview": false, "source": path, "metainfo": metainfo,
                             "destination": root.appendingPathComponent("data").path, "trackers": preview.trackers + ["udp://tracker.opentrackr.org:1337/announce", "udp://open.demonii.com:1337/announce"], "download_limit": 512 * 1024])
        _ = try engine.call(["action": "resume", "id": "live"])
        var best = 0
        for second in stride(from: 0, through: 90, by: 15) {
            if second > 0 { try await Task.sleep(nanoseconds: 15_000_000_000) }
            let s = try engine.call(["action": "status", "id": "live"])
            best = max(best, s["peers"] as? Int ?? 0)
            print("LIVE t=\(second)s state=\(s["state"] ?? "") peers=\(s["peers"] ?? 0) seeds=\(s["seeds"] ?? 0) received=\(s["received"] ?? 0)")
        }
        let list = try engine.call(["action": "list"])
        print("LIVE listening=\(list["listening"] ?? []) error=\(list["listen_error"] ?? "")")
        for t in (try engine.call(["action": "status", "id": "live"])["tracker_status"] as? [[String: Any]]) ?? [] {
            print("LIVE tracker \(t["url"] ?? "") working=\(t["working"] ?? false) message=\(t["message"] ?? "")")
            for e in (t["endpoints"] as? [[String: Any]]) ?? [] { print("LIVE    via \(e["local"] ?? "") working=\(e["working"] ?? false) fails=\(e["fails"] ?? 0) \(e["message"] ?? "")") }
        }
        XCTAssertGreaterThan(best, 0, "No peers in 90 seconds")
    }
}
