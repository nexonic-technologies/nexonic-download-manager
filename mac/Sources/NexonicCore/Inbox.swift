import Foundation

public struct DownloadJob: Codable, Equatable, Sendable {
    public var url: String
    public var fileName: String?
    public var referrer: String?
    public var cookies: String?
    public var userAgent: String?
    // Optional extras from the command line
    public var folder: String?
    public var queue: String?
    public var start: Bool?
    public var username: String?
    public var password: String?
    public var checksum: String?
    public var speedLimitKBps: Int?
    public var stream: Bool?
    public var site: Bool?
    public var audioOnly: Bool?
    public var maxHeight: Int?  // highest picture quality chosen for a video (nil = best)
    // From the browser extension: the size the browser reported and whether the user clicked the link (shows the download window)
    public var size: Int64?
    public var fromBrowser: Bool?
    public var infoJSON: String?
    // Added in 0.31.0: a whole profile or gallery for the gallery engine, with the browser's cookies (the extension's Download all)
    public var gallery: Bool?
    // Added in 0.31.0: a profile to open in Profile Batch, listed with the browser's cookies (the extension's Download all)
    public var profile: Bool?
    // Added in 0.31.0: with profile, the posts and videos on the page (the extension's Download all)
    public var links: [String]?
    // Added in 0.42.0: the extension's "Convert with Nexonic": download into a temporary folder, convert into this format
    // ("mp4", "mp3", "jpg", "png", "pdf"), keep only the result
    public var convert: String?

    /// What the extension may ask "Convert with Nexonic" for.
    public static let convertFormats = ["mp4", "mp3", "jpg", "png", "pdf"]
    public static func convertFormat(_ requested: String?) -> String? {
        guard let f = requested?.trimmingCharacters(in: .whitespaces).lowercased(), convertFormats.contains(f) else { return nil }
        return f
    }

    public init(url: String, fileName: String? = nil, referrer: String? = nil, cookies: String? = nil, userAgent: String? = nil) {
        self.url = url
        self.fileName = fileName
        self.referrer = referrer
        self.cookies = cookies
        self.userAgent = userAgent
    }

    /// Only plain web links are accepted.
    public var validURL: URL? {
        guard let u = URL(string: url.trimmingCharacters(in: .whitespacesAndNewlines)), let scheme = u.scheme?.lowercased(),
              ["http", "https"].contains(scheme), u.host != nil else {
            return nil
        }
        return Links.unwrap(u)  // e.g. a Google Images result: the picture itself, not Google's page
    }
}

/// A folder where the browser helper drops jobs (one JSON file each, readable only by the user) for the app to collect.
public struct Inbox {
    public let folder: URL

    public init(folder: URL = AppPaths.inbox) { self.folder = folder }

    public func drop(_ job: DownloadJob) throws {
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
        let file = folder.appendingPathComponent("\(UUID().uuidString).json")
        try JSONEncoder().encode(job).write(to: file, options: .atomic)
        try FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
    }

    public func collect() -> [DownloadJob] {
        let files = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: nil)) ?? []
        var jobs: [DownloadJob] = []
        for file in files.filter({ $0.pathExtension == "json" }).sorted(by: { $0.lastPathComponent < $1.lastPathComponent }) {
            if let data = try? Data(contentsOf: file), let job = try? JSONDecoder().decode(DownloadJob.self, from: data) {
                jobs.append(job)
            }
            try? FileManager.default.removeItem(at: file)
        }
        return jobs
    }
}

public enum AppPaths {
    /// The app's own folder; in portable mode (see `Portable`) a "Nexonic Data" folder next to the app.
    public static let support: URL = Portable.root() ?? DataLocation.current(usual)
    /// The usual place, which also keeps the pointer to a folder the user chose (Settings → Backup).
    public static let usual: URL = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        .appendingPathComponent("Nexonic Download Manager", isDirectory: true)
    public static var inbox: URL { support.appendingPathComponent("Inbox", isDirectory: true) }
    public static var parts: URL { support.appendingPathComponent("Parts", isDirectory: true) }
    public static var downloads: URL { support.appendingPathComponent("downloads.json") }
    public static var settings: URL { support.appendingPathComponent("settings.json") }
    public static var queues: URL { support.appendingPathComponent("queues.json") }
}
