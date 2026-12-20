import Foundation

/// Sites known to spread malware (built by adblock/build.mjs from the dangerous-sites list). A download from one never
/// starts, in the app and in the Share extension. The list ships inside this framework; a newer copy the app downloads
/// between releases (see AdBlockUpdates in the app) is kept in the App Group folder and used when it is there.
public enum DangerousSites {
    private static let lock = NSLock()
    private static var cached: Set<String>?

    public static var updatedFile: URL { AppGroup.folder.appendingPathComponent("adblock/malware-hosts.json") }

    private static func hosts() -> Set<String> {
        lock.lock(); defer { lock.unlock() }
        if let cached { return cached }
        let bundled = Bundle(for: Marker.self).url(forResource: "malware-hosts", withExtension: "json")
        let file = FileManager.default.fileExists(atPath: updatedFile.path) ? updatedFile : bundled
        let list = file.flatMap { try? Data(contentsOf: $0) }.flatMap { try? JSONDecoder().decode([String].self, from: $0) } ?? []
        cached = Set(list)
        return cached!
    }

    /// Forgets the loaded list, so the next check reads a newly downloaded one.
    public static func reload() { lock.lock(); cached = nil; lock.unlock() }

    /// Whether the address is on a dangerous site (the site or one of its parent domains), with the protection on.
    public static func contains(_ url: URL) -> Bool {
        guard SharedSettings.blockDangerous, let host = url.host?.lowercased() else { return false }
        let set = hosts()
        if set.isEmpty { return false }
        let parts = host.split(separator: ".")
        return (0..<max(parts.count - 1, 0)).contains { set.contains(parts[$0...].joined(separator: ".")) }
    }

    private final class Marker {}
}
