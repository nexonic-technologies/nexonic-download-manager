import CryptoKit
import Foundation
import NexonicKit
import SafariServices

/// New ad-block rules between app releases. About once a day, while the ad blocker or the dangerous-site protection is
/// on, the app reads the rules index on the project's main branch (adblock/index.json, a few kilobytes) and downloads a
/// rule file only when its SHA-256 differs from the one in use. A file is kept only when its size and SHA-256 match the
/// index; otherwise the app keeps what it has. The files go to the App Group folder, where the Safari content blockers
/// read them too. Nothing about the user is sent.
enum AdBlockUpdates {
    static let base = URL(string: "https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/")!
    static var folder: URL { AppGroup.folder.appendingPathComponent("adblock", isDirectory: true) }
    private static let maxFile = 30 * 1024 * 1024

    static func maybeUpdate() async {
        let defaults = UserDefaults.standard
        let now = Date().timeIntervalSince1970
        guard now - defaults.double(forKey: "adblockChecked") > 24 * 3600, AdBlock.enabled || SharedSettings.blockDangerous else { return }
        defaults.set(now, forKey: "adblockChecked")
        guard let fetched = try? await URLSession.shared.data(from: base.appendingPathComponent("adblock/index.json")),
              let index = try? JSONSerialization.jsonObject(with: fetched.0) as? [String: Any],
              let files = index["files"] as? [String: [String: Any]] else { return }
        var names = AdBlock.mainLists.map { "\($0).json" } + ["malware-hosts.json"]
        if let region = AdBlock.regionList { names.append("\(region).json") }
        var changed = false
        for name in names {
            guard let meta = files["ios/AdBlock/\(name)"], let sha = meta["sha256"] as? String, let size = meta["size"] as? Int,
                  size > 0, size <= maxFile, sha != current(name) else { continue }
            guard let got = try? await URLSession.shared.data(from: base.appendingPathComponent("ios/AdBlock/\(name)")),
                  (got.1 as? HTTPURLResponse)?.statusCode == 200, got.0.count == size, hex(got.0) == sha,
                  (try? JSONSerialization.jsonObject(with: got.0)) is [Any] else { continue }
            let data = got.0
            try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
            if (try? data.write(to: folder.appendingPathComponent(name), options: .atomic)) != nil { changed = true }
        }
        guard changed else { return }
        DangerousSites.reload()
        await MainActor.run { AdBlock.reset() }
        for id in AdBlock.safariExtensions { SFContentBlockerManager.reloadContentBlocker(withIdentifier: id) { _ in } }
    }

    private static func current(_ name: String) -> String? {
        let base = (name as NSString).deletingPathExtension
        let url = name == "malware-hosts.json"
            ? (FileManager.default.fileExists(atPath: folder.appendingPathComponent(name).path) ? folder.appendingPathComponent(name) : nil)
            : AdBlock.file(base)
        return url.flatMap { try? Data(contentsOf: $0) }.map(hex)
    }

    private static func hex(_ data: Data) -> String { SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined() }
}
