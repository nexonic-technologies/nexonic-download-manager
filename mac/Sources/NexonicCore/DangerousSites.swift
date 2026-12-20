import CryptoKit
import Foundation

/// Sites known to spread malware (built by adblock/build.mjs from the dangerous-sites list). A download from one never
/// starts. The list ships inside the app (DangerousSitesList.swift); a newer copy, downloaded about once a day from the
/// project's main branch when its size and SHA-256 match the rules index, is kept in the app's folder and used then.
public enum DangerousSites {
    static let base = URL(string: "https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/")!
    static let listPath = "extension/rules/malware-hosts.json"
    private static let lock = NSLock()
    private static var hosts: Set<String>?

    /// On unless turned off (defaults key "blockDangerousSites").
    public static var enabled: Bool {
        get { UserDefaults.standard.object(forKey: "blockDangerousSites") as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: "blockDangerousSites") }
    }

    public static var updatedFile: URL { AppPaths.support.appendingPathComponent("Ad-block/malware-hosts.json") }

    /// Uses this list instead of the bundled one (tests); nil goes back to the bundled or downloaded one.
    public static func use(_ list: [String]?) { lock.lock(); hosts = list.map(Set.init); lock.unlock() }

    private static func current() -> Set<String> {
        lock.lock(); defer { lock.unlock() }
        if let hosts { return hosts }
        let downloaded = (try? Data(contentsOf: updatedFile)).flatMap { try? JSONDecoder().decode([String].self, from: $0) }
        let list = downloaded ?? DangerousSitesList.bundled.split(separator: "\n").map(String.init)
        hosts = Set(list)
        return hosts!
    }

    /// Whether the address is on a dangerous site (the site or one of its parent domains).
    public static func contains(_ url: URL) -> Bool {
        guard enabled, let host = url.host?.lowercased() else { return false }
        let set = current()
        if set.isEmpty { return false }
        let parts = host.split(separator: ".")
        return (0..<max(parts.count - 1, 0)).contains { set.contains(parts[$0...].joined(separator: ".")) }
    }

    /// Checks the rules index at most once a day and downloads a newer list when its size and SHA-256 match.
    public static func update() async {
        let stamp = AppPaths.support.appendingPathComponent("Ad-block/checked")
        if let date = (try? stamp.resourceValues(forKeys: [.contentModificationDateKey]))?.contentModificationDate,
           Date().timeIntervalSince(date) < 24 * 3600 { return }
        try? FileManager.default.createDirectory(at: stamp.deletingLastPathComponent(), withIntermediateDirectories: true)
        try? Data().write(to: stamp)
        guard let index = try? await URLSession.shared.data(from: base.appendingPathComponent("adblock/index.json")),
              let root = try? JSONSerialization.jsonObject(with: index.0) as? [String: Any],
              let meta = (root["files"] as? [String: [String: Any]])?[listPath],
              let sha = meta["sha256"] as? String, let size = meta["size"] as? Int, size > 0, size < 30_000_000 else { return }
        let have = (try? Data(contentsOf: updatedFile)) ?? Data(bundledJSON().utf8)
        if hex(have) == sha { return }
        guard let got = try? await URLSession.shared.data(from: base.appendingPathComponent(listPath)),
              got.0.count == size, hex(got.0) == sha, (try? JSONDecoder().decode([String].self, from: got.0)) != nil,
              (try? got.0.write(to: updatedFile, options: .atomic)) != nil else { return }
        use(nil)
    }

    /// The bundled list as the JSON the build writes, to compare with the index.
    static func bundledJSON() -> String {
        let list = DangerousSitesList.bundled.split(separator: "\n").map(String.init)
        return (try? String(data: JSONEncoder().encode(list), encoding: .utf8)) ?? "[]"
    }

    public static func hex(_ data: Data) -> String { SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined() }
}
