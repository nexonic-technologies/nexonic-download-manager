import Foundation

/// Advanced connection settings (Settings → Connection). The defaults are the values the app always used.
public struct NetworkOptions: Codable, Equatable, Sendable {
    /// Smallest part a file is split into, in KB.
    public var minSegmentKB: Int = 512
    /// Tries per part before the download stops with an error (progress that keeps arriving resets the count).
    public var retries: Int = 6
    /// A part that receives nothing for this long is reconnected.
    public var readTimeoutSeconds: Int = 30
    /// Network adapter every download must use (a VPN, for example); empty = any. When it is down, downloads stop
    /// instead of using another adapter (kill switch).
    public var bindAdapter: String = ""
    /// Torrent blocklist: a local file or an https:// address (P2P, DAT or CIDR lines); empty = none.
    public var torrentBlocklist: String = ""

    public init() {}

    enum CodingKeys: String, CodingKey { case minSegmentKB, retries, readTimeoutSeconds, bindAdapter, torrentBlocklist }

    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        minSegmentKB = try c.decodeIfPresent(Int.self, forKey: .minSegmentKB) ?? 512
        retries = try c.decodeIfPresent(Int.self, forKey: .retries) ?? 6
        readTimeoutSeconds = try c.decodeIfPresent(Int.self, forKey: .readTimeoutSeconds) ?? 30
        bindAdapter = try c.decodeIfPresent(String.self, forKey: .bindAdapter) ?? ""
        torrentBlocklist = try c.decodeIfPresent(String.self, forKey: .torrentBlocklist) ?? ""
    }

    public var clamped: NetworkOptions {
        var o = self
        o.minSegmentKB = min(max(minSegmentKB, 64), 1024 * 1024)
        o.retries = min(max(retries, 1), 50)
        o.readTimeoutSeconds = min(max(readTimeoutSeconds, 5), 3600)
        o.bindAdapter = bindAdapter.trimmingCharacters(in: .whitespaces)
        o.torrentBlocklist = torrentBlocklist.trimmingCharacters(in: .whitespaces)
        return o
    }
}

/// Settings used for every download from one website (Settings → Sites). Nil fields keep the general setting.
public struct HostProfile: Codable, Equatable, Sendable, Identifiable {
    public var id = UUID()
    /// example.com (also matches www.example.com and other subdomains).
    public var host: String = ""
    public var enabled: Bool = true
    public var maxConnections: Int?
    public var speedLimitKBps: Int?
    public var retries: Int?
    public var timeoutSeconds: Int?
    public var userAgent: String?
    public var folder: String?
    public var queueName: String?
    /// False: downloads from this site are added stopped.
    public var startAtOnce: Bool?
    /// Login sent only to this website (never to a site it redirects to). Kept with the app's other secrets, not in settings.json.
    public var username: String?
    public var password: String?
    /// Nil = the proxy from Settings.
    public var proxy: ProxySettings?

    public init(host: String = "") { self.host = host }
}

public enum HostProfiles {
    /// "https://www.Example.com/x" → "www.example.com"; "*.example.com" → "example.com".
    public static func normalize(_ host: String) -> String {
        var h = host.trimmingCharacters(in: .whitespaces).lowercased()
        if h.contains("://"), let u = URL(string: h), let uh = u.host { h = uh }
        h = String(h.split(separator: "/", omittingEmptySubsequences: false).first ?? "")
        if h.hasPrefix("*.") { h = String(h.dropFirst(2)) }
        if let colon = h.lastIndex(of: ":"), !h.contains("]"), Int(h[h.index(after: colon)...]) != nil { h = String(h[..<colon]) }
        return h.trimmingCharacters(in: CharacterSet(charactersIn: "."))
    }

    /// The most specific enabled profile whose host is the link's host or a parent domain of it.
    public static func match(_ profiles: [HostProfile], _ url: URL) -> HostProfile? {
        guard let host = url.host?.lowercased().trimmingCharacters(in: CharacterSet(charactersIn: ".")) else { return nil }
        var best: HostProfile?
        var bestLength = -1
        for p in profiles where p.enabled {
            let h = normalize(p.host)
            guard !h.isEmpty else { continue }
            if (host == h || host.hasSuffix("." + h)) && h.count > bestLength { best = p; bestLength = h.count }
        }
        return best
    }
}

/// Per-download engine settings, from Settings and the site's profile.
public struct TransferOptions: Equatable, Sendable {
    public var minSegment: Int64 = SegmentPlanner.minSegment
    public var retries: Int = 6
    public var readTimeoutSeconds: Int = 30
    /// Auto: start with a few connections and add more while the speed keeps rising, up to the connection setting.
    public var autoConnections = false

    public init() {}

    public static func from(_ n: NetworkOptions, _ p: HostProfile?) -> TransferOptions {
        var o = TransferOptions()
        o.minSegment = Int64(min(max(n.minSegmentKB, 64), 1024 * 1024)) * 1024
        o.retries = min(max(p?.retries ?? n.retries, 1), 50)
        o.readTimeoutSeconds = min(max(p?.timeoutSeconds ?? n.readTimeoutSeconds, 5), 3600)
        return o
    }
}

/// Backup of settings, queues and the downloads list (versioned JSON). Passwords, proxy passwords and cookies are never
/// written into a backup.
public enum Backup {
    public static let format = "nexonic-backup-mac"
    public static let version = 1

    public struct File: Codable {
        public var format: String
        public var version: Int
        public var app: String
        public var created: Date
        public var settings: AppSettings?
        public var queues: [DownloadQueue]?
        public var downloads: [DownloadRecord]?
    }

    public enum Problem: Error, LocalizedError {
        case notABackup, newer
        public var errorDescription: String? {
            switch self {
            case .notABackup: return "This is not a Nexonic Download Manager backup for Mac."
            case .newer: return "This backup was made by a newer version of the app. Update the app first."
            }
        }
    }

    public static func export(settings: AppSettings, queues: [DownloadQueue], downloads: [DownloadRecord], app: String) throws -> Data {
        var s = Secrets.stripped(settings)
        for i in s.hostProfiles.indices {
            s.hostProfiles[i].password = nil
            s.hostProfiles[i].proxy?.password = ""
        }
        let list = Secrets.stripped(downloads)
        let file = File(format: format, version: version, app: app, created: Date(), settings: s, queues: queues, downloads: list)
        let e = JSONEncoder()
        e.outputFormatting = [.prettyPrinted, .sortedKeys]
        return try e.encode(file)
    }

    /// Reads a backup; unfinished downloads start again from the beginning (their parts are not in the backup).
    public static func parse(_ data: Data) throws -> File {
        guard var file = try? JSONDecoder().decode(File.self, from: data), file.format == format else { throw Problem.notABackup }
        guard file.version <= version else { throw Problem.newer }
        // A backup is a file from somewhere else: web links only, plain file names, local folders, no secrets.
        file.downloads = Secrets.stripped(file.downloads ?? []).filter { ["http", "https"].contains($0.url.scheme?.lowercased() ?? "") }.map { r in
            var r = r
            r.fileName = FileNames.sanitize(r.fileName)
            if !r.folder.isFileURL { r.folder = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask)[0] }
            // Files and actions from another computer are never acted on here: work files, video-engine data, the
            // copy a sync replaces, and what happens when the download is done.
            r.workFile = nil
            r.infoJSON = nil
            r.videoParts = nil
            r.videoStep = nil
            r.syncReplace = nil
            r.onComplete = nil
            if r.status != .finished { r.savedPath = nil }
            if r.status != .finished {
                r.status = .paused
                r.segments = []
                r.validator = nil
                r.error = nil
            }
            return r
        }
        if var settings = file.settings {
            settings = Secrets.stripped(settings)
            // Programs to run are never taken from a file: the virus scanner stays as set on this Mac.
            settings.scanEnabled = false
            settings.scanCommand = AppSettings().scanCommand
            settings.torrentsEnabled = false
            for i in settings.hostProfiles.indices {
                settings.hostProfiles[i].password = nil
                settings.hostProfiles[i].proxy?.password = ""
            }
            file.settings = settings
        }
        return file
    }

    /// Before imported settings replace this Mac's: the virus-scan command and torrents stay as set here, and a saved
    /// password is kept only for the same proxy (or the same site login), never handed to a server named in the file.
    public static func keepLocal(_ imported: inout AppSettings, from local: AppSettings) {
        imported.scanEnabled = local.scanEnabled
        imported.scanCommand = local.scanCommand
        imported.torrentsEnabled = local.torrentsEnabled
        imported.proxy.password = sameProxy(imported.proxy, local.proxy) ? local.proxy.password : ""
        for i in imported.hostProfiles.indices {
            let p = imported.hostProfiles[i]
            let mine = local.hostProfiles.first { HostProfiles.normalize($0.host) == HostProfiles.normalize(p.host) }
            imported.hostProfiles[i].password = mine != nil && (mine?.username ?? "") == (p.username ?? "") ? mine?.password : nil
            if let proxy = p.proxy {
                imported.hostProfiles[i].proxy?.password = mine?.proxy.map { sameProxy(proxy, $0) } == true ? (mine?.proxy?.password ?? "") : ""
            }
        }
    }

    static func sameProxy(_ a: ProxySettings, _ b: ProxySettings) -> Bool {
        a.mode == b.mode && a.port == b.port && a.username == b.username
            && a.host.trimmingCharacters(in: .whitespaces).lowercased() == b.host.trimmingCharacters(in: .whitespaces).lowercased()
    }

    /// Downloads from the backup that are not in the list yet (same id, or same link and file name).
    public static func newDownloads(_ file: File, existing: [DownloadRecord]) -> [DownloadRecord] {
        let ids = Set(existing.map(\.id))
        let keys = Set(existing.map { "\($0.url.absoluteString)\n\($0.fileName)" })
        return (file.downloads ?? []).filter { !ids.contains($0.id) && !keys.contains("\($0.url.absoluteString)\n\($0.fileName)") }
    }
}

/// Speed limits offered in the menu bar's quick menu.
public enum SpeedLimits {
    public static let presets = [0, 128, 256, 512, 1024, 2048, 5120, 10240]

    public static func title(_ kb: Int) -> String {
        kb <= 0 ? "No Limit" : kb >= 1024 && kb % 1024 == 0 ? "\(kb / 1024) MB/s" : "\(kb) KB/s"
    }
}
