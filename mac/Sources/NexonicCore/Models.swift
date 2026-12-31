import Foundation
import NexonicTorrent

public enum DownloadStatus: String, Codable, Sendable {
    case queued, probing, downloading, paused, finished, failed, seeding

    public var isActive: Bool { self == .probing || self == .downloading || self == .seeding }
}

/// One piece of a video from a video site (the picture or the sound), shown in the progress window.
public struct VideoPart: Codable, Equatable, Sendable {
    public var name: String
    public var done: Int64
    public var total: Int64?

    public init(name: String, done: Int64, total: Int64?) {
        self.name = name
        self.done = done
        self.total = total
    }
}

/// One byte range of a download. `end` is inclusive; -1 means "until the server stops" (size unknown).
public struct Segment: Codable, Equatable, Sendable {
    public var id: Int
    public var start: Int64
    public var end: Int64
    public var written: Int64
    /// Bytes of this part known to be on the disk (synchronized); resuming never trusts more than this. Nil in lists
    /// saved before 0.37, which keep the older rule (fetch the last 256 KB again).
    public var durable: Int64?

    public init(id: Int, start: Int64, end: Int64, written: Int64 = 0, durable: Int64? = 0) {
        self.id = id
        self.start = start
        self.end = end
        self.written = written
        self.durable = durable
    }

    public var length: Int64? { end < 0 ? nil : end - start + 1 }
    public var remaining: Int64 { end < 0 ? Int64.max : max(0, end - start + 1 - written) }
    public var isComplete: Bool { end >= 0 && written >= end - start + 1 }
}

public struct DownloadRecord: Codable, Identifiable, Sendable {
    public var id: UUID
    public var url: URL
    public var referrer: String?
    public var cookies: String?
    public var userAgent: String?
    public var fileName: String
    public var folder: URL
    public var size: Int64?
    public var acceptsRanges: Bool
    public var status: DownloadStatus
    public var segments: [Segment]
    public var added: Date
    public var finished: Date?
    public var error: String?
    public var savedPath: String?
    // Added in 0.42.0: downloaded from the extension's "Convert with Nexonic" into a temporary folder, to be converted
    // into this format and saved in convertFolder (cleared once converted)
    public var convertTo: String?
    public var convertFolder: URL?
    // Added in 0.2.0 (optional so older lists still load)
    public var queueID: String?
    public var username: String?
    public var password: String?
    public var checksum: String?
    public var checksumResult: String?
    public var speedLimitKBps: Int?
    public var awaitingRefresh: Bool?
    // Added in 0.3.0: streamed video
    public var isStream: Bool?
    /// Shown for downloads the user canceled (kept in the list, nothing downloaded).
    public static let canceledMessage = "Canceled"
    public var isCanceled: Bool { status == .failed && error == Self.canceledMessage }
    public var streamDone: Int?
    public var streamTotal: Int?
    public var streamBytes: Int64?
    // Added in 0.4.0: videos from YouTube and other sites
    public var siteVideo: Bool?
    public var audioOnly: Bool?
    // Added in 0.5.5: video details looked up while the download window was open (path of a yt-dlp info file)
    public var infoJSON: String?
    // Added in 0.6.0: the picture and sound pieces of a video, and the step after downloading (joining them)
    public var videoParts: [VideoPart]?
    public var videoStep: String?
    // Added in 0.6.2: the file's ETag or Last-Modified when the download started, so a changed file is never resumed into
    public var validator: String?
    // Added in 0.19.0: the file the download is written into ("name.nxpart" in the save folder), renamed when complete
    public var workFile: String?
    // Added in 0.6.3: the highest picture quality chosen for a video (nil = the best on offer)
    public var torrent: TorrentTask?
    public var maxHeight: Int?
    // Added in 0.26.0: a whole gallery saved by the gallery engine (savedPath is its folder, streamDone counts files)
    public var gallery: Bool?
    // Added in 0.31.0: a Profile Batch search shown in the list (the extension's Download all): streamDone counts what
    // was found; double-clicking it opens Profile Batch with the result
    public var listing: Bool?
    // Added in 0.26.0: Link Grabber packages (saved together, unpacked when every download in the package is done)
    public var package: String?
    public var unpackWhenDone: Bool?
    // Added in 0.31.0: what happens when this download is done (the progress window's Options on completion): open the
    // file, show it in Finder, or quit, sleep or shut down as a queue can
    public var onComplete: String?
    // Added in 0.34.0: keep a finished file in sync with the server (see DownloadSync). Checked every syncHours
    // (nil = off); a changed file is downloaded again and replaces the copy at syncReplace once the new one is complete.
    public var syncHours: Int?
    public var syncChecked: Date?
    public var syncReplace: String?
    // Added in 0.37.0: a download that stopped for a temporary reason is tried again at retryAt (see AutoRetry).
    public var retryAt: Date?
    public var autoRetries: Int?

    public init(url: URL, folder: URL, fileName: String? = nil, referrer: String? = nil, cookies: String? = nil,
                userAgent: String? = nil) {
        id = UUID()
        self.url = url
        self.folder = folder
        self.fileName = fileName.map(FileNames.sanitize) ?? FileNames.fromURL(url)
        self.referrer = referrer
        self.cookies = cookies
        self.userAgent = userAgent
        size = nil
        acceptsRanges = false
        status = .queued
        segments = []
        added = Date()
    }

    public var received: Int64 { if let torrent { return torrent.metadata?.received ?? 0 }; return isStream == true || siteVideo == true || gallery == true ? (streamBytes ?? 0) : segments.reduce(0) { $0 + $1.written } }
    public var progress: Double {
        if isStream == true {
            guard let total = streamTotal, total > 0 else { return 0 }
            return min(1, Double(streamDone ?? 0) / Double(total))
        }
        guard let size, size > 0 else { return 0 }
        return min(1, Double(received) / Double(size))
    }
    public var category: FileCategory { FileCategory(fileName: fileName) }
    public var queue: String { queueID ?? DownloadQueue.mainID }
}

public enum AfterQueue: String, Codable, CaseIterable, Sendable {
    case nothing, quit, sleep, shutDown

    public var title: String {
        switch self {
        case .nothing: return "Do nothing"
        case .quit: return "Quit the app"
        case .sleep: return "Put the computer to sleep"
        case .shutDown: return "Shut down the computer"
        }
    }
}

/// A list of downloads with its own limit and timetable. The main queue starts new downloads straight away.
public struct DownloadQueue: Codable, Identifiable, Equatable, Sendable {
    public static let mainID = "main"

    public var id: String
    public var name: String
    public var running: Bool
    public var maxActive: Int
    public var startEnabled: Bool
    public var startTime: String  // "HH:mm"
    public var stopEnabled: Bool
    public var stopTime: String
    public var days: [Int]  // 1 = Monday … 7 = Sunday
    public var afterDone: AfterQueue
    public var lastStartDay: String?
    /// Wake the Mac from sleep for the start time (an optional so lists saved by older versions still load).
    public var wakeToStart: Bool?

    public init(id: String = UUID().uuidString, name: String, running: Bool = false, maxActive: Int = 3) {
        self.id = id
        self.name = name
        self.running = running
        self.maxActive = maxActive
        startEnabled = false
        startTime = "02:00"
        stopEnabled = false
        stopTime = "08:00"
        days = [1, 2, 3, 4, 5, 6, 7]
        afterDone = .nothing
    }

    public static var main: DownloadQueue { DownloadQueue(id: mainID, name: "Main queue", running: true) }
    public var isMain: Bool { id == DownloadQueue.mainID }
}

/// Decides when a queue's timetable starts or stops it.
public enum QueueClock {
    /// Monday = 1 … Sunday = 7.
    public static func weekday(_ date: Date, calendar: Calendar = .current) -> Int {
        let w = calendar.component(.weekday, from: date)  // Sunday = 1
        return w == 1 ? 7 : w - 1
    }

    public static func hhmm(_ date: Date, calendar: Calendar = .current) -> String {
        let c = calendar.dateComponents([.hour, .minute], from: date)
        return String(format: "%02d:%02d", c.hour ?? 0, c.minute ?? 0)
    }

    public static func dayKey(_ date: Date, calendar: Calendar = .current) -> String {
        let c = calendar.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", c.year ?? 0, c.month ?? 0, c.day ?? 0)
    }

    public static func shouldStart(_ q: DownloadQueue, at date: Date, calendar: Calendar = .current) -> Bool {
        guard q.startEnabled, !q.running, q.days.contains(weekday(date, calendar: calendar)),
              q.lastStartDay != dayKey(date, calendar: calendar) else { return false }
        return hhmm(date, calendar: calendar) == q.startTime
    }

    /// The `pmset` arguments that wake the Mac one minute before the queue starts, on the queue's days; nil when the
    /// queue has no start time or no days. pmset keeps one repeating wake, so this replaces any earlier one.
    public static func wakeArguments(_ q: DownloadQueue) -> [String]? {
        guard q.startEnabled, !q.days.isEmpty else { return nil }
        let p = q.startTime.split(separator: ":").compactMap { Int($0) }
        guard p.count == 2, (0..<24).contains(p[0]), (0..<60).contains(p[1]) else { return nil }
        var minutes = p[0] * 60 + p[1]
        var days = Set(q.days.filter { (1...7).contains($0) })
        if minutes == 0 {  // just before midnight of the day before
            minutes = 24 * 60
            days = Set(days.map { $0 == 1 ? 7 : $0 - 1 })
        }
        minutes -= 1
        let letters = Array("MTWRFSU")
        let code = String(days.sorted().map { letters[$0 - 1] })
        return ["repeat", "wakeorpoweron", code, String(format: "%02d:%02d:00", minutes / 60, minutes % 60)]
    }

    public static func shouldStop(_ q: DownloadQueue, at date: Date, calendar: Calendar = .current) -> Bool {
        q.stopEnabled && q.running && hhmm(date, calendar: calendar) == q.stopTime
    }
}

public enum ProxyMode: String, Codable, CaseIterable, Sendable {
    case system, none, http, socks, pac

    public var title: String {
        switch self {
        case .system: return "Use the system settings"
        case .none: return "No proxy"
        case .http: return "HTTP proxy"
        case .socks: return "SOCKS5 proxy"
        case .pac: return "Automatic configuration script (PAC)"
        }
    }
}

public struct ProxySettings: Codable, Equatable, Sendable {
    public var mode: ProxyMode = .system
    public var host: String = ""
    public var port: Int = 8080
    public var username: String = ""
    public var password: String = ""

    public init() {}
}

public struct AppSettings: Codable, Equatable, Sendable {
    public var torrentsEnabled: Bool = false
    public var connections: Int = 8
    /// Auto (default): each download starts with a few connections and adds more while the speed rises, up to `connections`.
    public var autoConnections: Bool = true
    /// Speed limits by time of day, one rule per line ("Mon-Fri 09:00-17:00 300").
    public var speedSchedule: String = ""
    /// A link that is already in the list: "ask", "skip" or "again" (download a new copy).
    public var duplicateAction: String = "ask"
    public var maxActive: Int = 3
    public var speedLimitKBps: Int = 0
    public var folder: URL = FileManager.default.urls(for: .downloadsDirectory, in: .userDomainMask)[0]
    /// Each type in its own folder (Video, Music, Documents…). On by default since 0.6.6 (saved under a new
    /// name, so earlier installs get it too).
    public var sortIntoCategoryFolders: Bool = true
    public var notifications: Bool = true
    public var monitorClipboard: Bool = true
    public var clipboardTypes: String = FileTypes.defaultList
    public var proxy = ProxySettings()
    public var showCompleteDialog: Bool = true
    public var playSound: Bool = true
    // Added in 0.35.0: no sounds during these hours ("22:00-07:00", may pass midnight); empty = always
    public var quietHours: String = ""
    // Added in 0.35.0: Options → Remote (manage downloads from a phone on this network); off by default
    public var remote = RemoteSettings()
    public var markDownloads: Bool = true
    public var scanEnabled: Bool = false
    public var scanCommand: String = ""
    // Added in 0.5.0: download and progress windows
    /// Since 0.45.2 a click in the browser starts the download at once; the download window comes first only when this is on
    /// (saved under a new name, so earlier installs get it too).
    public var showDownloadDialog: Bool = false
    public var showProgressWindow: Bool = true
    public var bringToFrontOnBrowserDownload: Bool = false
    // Added in 0.6.0: in-app updates
    public var checkForUpdates: Bool = true
    public var skippedVersion: String = ""
    // Added in 0.7.1: advanced connection settings and settings per website
    public var network = NetworkOptions()
    public var hostProfiles: [HostProfile] = []
    // Added in 0.11.2: torrent connection settings
    public var torrentNetwork = TorrentNetwork()
    // Added in 0.26.0
    /// Download limit: at most this many MB (0 = no limit) every `dataCapHours` hours.
    public var dataCapMB: Int = 0
    public var dataCapHours: Int = 24
    /// The Add windows start in the folder used last time (only after another folder was chosen).
    public var rememberLastFolder: Bool = true
    public var lastFolder: String = ""
    /// "system", "light" or "dark".
    public var appearance: String = "system"
    /// A colour scheme by name (ColorSchemes.builtIn), or "" for the system's look.
    public var colorScheme: String = ""
    /// Optional debrid account (off by default). Its key is kept in its own private file, not in the settings.
    public var debrid = DebridSettings()
    /// The user's own categories, in the order they are checked (Settings → General).
    public var customCategories: [CustomCategory] = []
    /// Settings → Extras (added in 0.32.0).
    public var finish = FinishOptions()

    /// The folder the Add windows start in.
    public var startFolder: URL {
        if rememberLastFolder, !lastFolder.isEmpty, FileManager.default.fileExists(atPath: lastFolder) {
            return URL(fileURLWithPath: lastFolder, isDirectory: true)
        }
        return folder
    }

    /// Remembers a folder chosen in an Add window (the default folder clears it).
    public mutating func usedFolder(_ chosen: URL?) {
        guard rememberLastFolder, let chosen else { return }
        lastFolder = chosen.standardizedFileURL.path == folder.standardizedFileURL.path ? "" : chosen.path
    }

    public init() {}

    enum CodingKeys: String, CodingKey {
        case torrentsEnabled, connections, maxActive, speedLimitKBps, folder, sortIntoCategoryFolders = "categoryFolders", notifications, monitorClipboard,
             clipboardTypes, proxy, showCompleteDialog, playSound, quietHours, markDownloads, scanEnabled, scanCommand,
             showDownloadDialog = "askBeforeDownload", showProgressWindow, bringToFrontOnBrowserDownload, checkForUpdates, skippedVersion, network, hostProfiles, torrentNetwork,
             dataCapMB, dataCapHours, rememberLastFolder, lastFolder, appearance, customCategories, autoConnections, speedSchedule, duplicateAction, colorScheme, debrid, finish, remote
    }

    /// Missing keys keep their defaults, so settings from older versions still load.
    public init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        let d = AppSettings()
        torrentsEnabled = try c.decodeIfPresent(Bool.self, forKey: .torrentsEnabled) ?? false
        connections = try c.decodeIfPresent(Int.self, forKey: .connections) ?? d.connections
        autoConnections = try c.decodeIfPresent(Bool.self, forKey: .autoConnections) ?? d.autoConnections
        speedSchedule = try c.decodeIfPresent(String.self, forKey: .speedSchedule) ?? d.speedSchedule
        duplicateAction = try c.decodeIfPresent(String.self, forKey: .duplicateAction) ?? d.duplicateAction
        maxActive = try c.decodeIfPresent(Int.self, forKey: .maxActive) ?? d.maxActive
        speedLimitKBps = try c.decodeIfPresent(Int.self, forKey: .speedLimitKBps) ?? d.speedLimitKBps
        folder = try c.decodeIfPresent(URL.self, forKey: .folder) ?? d.folder
        sortIntoCategoryFolders = try c.decodeIfPresent(Bool.self, forKey: .sortIntoCategoryFolders) ?? d.sortIntoCategoryFolders
        notifications = try c.decodeIfPresent(Bool.self, forKey: .notifications) ?? d.notifications
        monitorClipboard = try c.decodeIfPresent(Bool.self, forKey: .monitorClipboard) ?? d.monitorClipboard
        clipboardTypes = try c.decodeIfPresent(String.self, forKey: .clipboardTypes) ?? d.clipboardTypes
        proxy = try c.decodeIfPresent(ProxySettings.self, forKey: .proxy) ?? d.proxy
        showCompleteDialog = try c.decodeIfPresent(Bool.self, forKey: .showCompleteDialog) ?? d.showCompleteDialog
        playSound = try c.decodeIfPresent(Bool.self, forKey: .playSound) ?? d.playSound
        quietHours = try c.decodeIfPresent(String.self, forKey: .quietHours) ?? d.quietHours
        remote = try c.decodeIfPresent(RemoteSettings.self, forKey: .remote) ?? d.remote
        markDownloads = try c.decodeIfPresent(Bool.self, forKey: .markDownloads) ?? d.markDownloads
        scanEnabled = try c.decodeIfPresent(Bool.self, forKey: .scanEnabled) ?? d.scanEnabled
        scanCommand = try c.decodeIfPresent(String.self, forKey: .scanCommand) ?? d.scanCommand
        showDownloadDialog = try c.decodeIfPresent(Bool.self, forKey: .showDownloadDialog) ?? d.showDownloadDialog
        showProgressWindow = try c.decodeIfPresent(Bool.self, forKey: .showProgressWindow) ?? d.showProgressWindow
        bringToFrontOnBrowserDownload = try c.decodeIfPresent(Bool.self, forKey: .bringToFrontOnBrowserDownload)
            ?? d.bringToFrontOnBrowserDownload
        checkForUpdates = try c.decodeIfPresent(Bool.self, forKey: .checkForUpdates) ?? d.checkForUpdates
        skippedVersion = try c.decodeIfPresent(String.self, forKey: .skippedVersion) ?? d.skippedVersion
        network = try c.decodeIfPresent(NetworkOptions.self, forKey: .network) ?? d.network
        hostProfiles = try c.decodeIfPresent([HostProfile].self, forKey: .hostProfiles) ?? d.hostProfiles
        torrentNetwork = (try? c.decodeIfPresent(TorrentNetwork.self, forKey: .torrentNetwork)) ?? d.torrentNetwork
        dataCapMB = try c.decodeIfPresent(Int.self, forKey: .dataCapMB) ?? d.dataCapMB
        dataCapHours = try c.decodeIfPresent(Int.self, forKey: .dataCapHours) ?? d.dataCapHours
        rememberLastFolder = try c.decodeIfPresent(Bool.self, forKey: .rememberLastFolder) ?? d.rememberLastFolder
        lastFolder = try c.decodeIfPresent(String.self, forKey: .lastFolder) ?? d.lastFolder
        appearance = try c.decodeIfPresent(String.self, forKey: .appearance) ?? d.appearance
        colorScheme = try c.decodeIfPresent(String.self, forKey: .colorScheme) ?? d.colorScheme
        finish = (try? c.decodeIfPresent(FinishOptions.self, forKey: .finish)) ?? d.finish
        debrid = (try? c.decodeIfPresent(DebridSettings.self, forKey: .debrid)) ?? d.debrid
        customCategories = CustomCategory.clean((try? c.decodeIfPresent([CustomCategory].self, forKey: .customCategories)) ?? [])
    }
}

/// File types that count as downloads when a link is copied.
public enum FileTypes {
    public static let defaultList =
        "zip rar 7z gz tgz bz2 xz tar iso dmg pkg exe msi apk deb rpm mp3 m4a aac flac wav ogg mp4 mkv mov avi webm m4v wmv flv pdf epub doc docx xls xlsx ppt pptx"

    public static func parse(_ text: String) -> Set<String> {
        Set(text.lowercased().split(whereSeparator: { " ,;\n\t".contains($0) }).map { $0.hasPrefix(".") ? String($0.dropFirst()) : String($0) })
    }

    /// A copied text counts when it is one web link to a file of a listed type.
    public static func downloadLink(in text: String, types: Set<String>) -> URL? {
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.contains(where: \.isWhitespace), let job = DownloadJob(url: t).validURL else { return nil }
        let ext = (job.path as NSString).pathExtension.lowercased()
        return types.contains(ext) ? job : nil
    }
}
