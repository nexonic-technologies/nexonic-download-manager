import AppKit
import SwiftUI
import CoreServices
import Foundation
import NexonicCore
import NexonicTorrent
import UserNotifications

/// What the Add window opens with (from the toolbar, the clipboard or a batch).
struct AddRequest: Identifiable {
    let id = UUID()
    var links: String
    var queueID: String = DownloadQueue.mainID
}

@MainActor
final class DownloadManager: ObservableObject {
    static let shared = DownloadManager()
    /// Opens and fronts the main window (set by the app once its scene exists).
    static var showMainWindow: (() -> Void)?

    @Published private(set) var items: [DownloadRecord] = []
    @Published private(set) var speeds: [UUID: Double] = [:]  // bytes per second
    @Published var queues: [DownloadQueue] = [] {
        didSet { save(queues, to: AppPaths.queues) }
    }
    @Published var addRequest: AddRequest?
    @Published var settings: AppSettings {
        didSet {
            applySpeedLimit()
            SiteVideo.extraArguments = settings.finish.videoArguments
            if settings.finish.dropTarget != oldValue.finish.dropTarget { DropTarget.update(settings.finish.dropTarget) }
            Adapters.required = settings.network.bindAdapter
            CategoryRules.list = settings.customCategories
            if settings.network.torrentBlocklist != oldValue.network.torrentBlocklist {
                let list = settings.network.torrentBlocklist
                Task.detached { await TorrentBlocklist.refresh(list) }
            }
            if TorrentPolicy.unavailable(settings) != nil {
                for item in items where item.torrent != nil && item.status.isActive { pause(item.id) }
            }
            if settings.appearance != oldValue.appearance || settings.colorScheme != oldValue.colorScheme {
                Self.applyAppearance(settings.appearance, scheme: settings.colorScheme)
            }
            if settings.debrid.key != oldValue.debrid.key { Debrid.saveKey(settings.debrid.key) }
            Debrid.settings = settings.debrid
            if settings.remote != oldValue.remote { applyRemote() }
            saveSettings()
            schedule()
        }
    }

    // Options → Remote: the server for phones on this network, running while it is turned on.
    private var remoteServer: RemoteServer?
    @Published private(set) var remoteProblem: String?

    func applyRemote() {
        let r = settings.remote
        guard r.enabled else {
            remoteServer?.stop(); remoteServer = nil; remoteProblem = nil
            return
        }
        if r.key.count < 16 { settings.remote.key = RemoteHTTP.newKey(); return }  // saved, and started again by didSet
        if let s = remoteServer, s.port == r.port, s.key == r.key { return }
        remoteServer?.stop()
        let server = RemoteServer(port: r.port, key: r.key, control: self)
        do {
            try server.start()
            remoteServer = server
            remoteProblem = nil
        } catch {
            remoteServer = nil
            remoteProblem = String(format: String(localized: "Port %d could not be opened. Choose another port."), r.port)
        }
    }

    /// Unpairs every phone: a new key, so the old QR code no longer works.
    func newRemoteKey() { settings.remote.key = RemoteHTTP.newKey() }

    /// Settings → General → Appearance: the same as macOS, light or dark.
    static func applyAppearance(_ choice: String, scheme: String = "") {
        // A colour scheme decides light or dark itself.
        let choice = ColorSchemeChoice.named(scheme).map { $0.dark ? "dark" : "light" } ?? choice
        NSApplication.shared.appearance = choice == "light" ? NSAppearance(named: .aqua) : choice == "dark" ? NSAppearance(named: .darkAqua) : nil
    }

    /// The accent of the chosen colour scheme, or the app's own.
    var accent: Color {
        guard let s = ColorSchemeChoice.named(settings.colorScheme), let (r, g, b) = ColorSchemeChoice.rgb(s.accent) else { return brand }
        return Color(red: r, green: g, blue: b)
    }

    /// The background of the chosen colour scheme (the window behind the list and the sidebar), or nil for the system's.
    var schemeBackground: Color? {
        guard let s = ColorSchemeChoice.named(settings.colorScheme), let (r, g, b) = ColorSchemeChoice.rgb(s.background) else { return nil }
        return Color(red: r, green: g, blue: b)
    }

    // MARK: RSS feeds

    @Published var feeds: [FeedSubscription] = Feeds.load()
    private var checkingFeeds = false

    func saveFeeds() { Feeds.save(feeds) }

    /// Checks the feeds that are due (or `all`), adding each new item that matches: files and videos, and torrents through
    /// the Add Torrent window when torrents are on.
    func checkFeeds(all: Bool = false) {
        guard !checkingFeeds else { return }
        let due = feeds.indices.filter { feeds[$0].enabled && (all || Feeds.due(feeds[$0])) }
        guard !due.isEmpty else { return }
        checkingFeeds = true
        let session = URLSession(configuration: Network.configuration(proxy: settings.proxy))
        Task { @MainActor in
            defer { checkingFeeds = false; session.finishTasksAndInvalidate(); saveFeeds() }
            for i in due where i < feeds.count {
                var feed = feeds[i]
                do {
                    let items = try await Feeds.check(&feed, session: session)
                    for item in items {
                        let folder = feed.folder.isEmpty ? nil : URL(fileURLWithPath: feed.folder)
                        if item.link.lowercased().hasPrefix("magnet:") || item.link.lowercased().hasSuffix(".torrent") {
                            // Torrents open in the Torrents window to choose their files (one at a time).
                            if TorrentInbox.shared.source == nil { TorrentInbox.shared.source = item.link }
                        } else {
                            add(links: item.link, options: AddOptions(folder: folder))
                        }
                    }
                } catch {
                    feed.lastChecked = Date()
                    feed.lastResult = "Check failed: " + error.localizedDescription
                }
                if i < feeds.count, feeds[i].id == feed.id { feeds[i] = feed }
            }
        }
    }

    /// Cookies and passwords are kept in a private file (see FileStore); `stored` is what it holds now.
    private static let vault: SecretStore = FileStore()
    private var vaultReadable = false
    private var stored: [String: String] = [:]
    /// Plain-text secrets found in files saved by 0.6.1, kept there (never added to) until the secrets file takes them.
    private var legacySecrets: [String: String] = [:]
    /// The download list could not be read: its saved secrets are kept, not pruned (see SavedFile).
    private var listDamaged = false

    private var transfers: [UUID: Downloader] = [:]
    private var recent: [UUID: [Int64]] = [:]  // received bytes at each of the last ticks
    private var requeue: Set<UUID> = []
    private var pendingRefresh: [UUID: String?] = [:]
    private var queuesWithWork: Set<String> = []
    /// Profile Batch: profiles saved to be checked again, and the ones being checked now.
    @Published var profiles: [SavedProfile] = SavedProfiles.load()
    var checkingProfiles: Set<String> = []
    /// The browser's cookies for profiles the extension opened in Profile Batch (Download all), by profile address; kept in
    /// memory only, for listing that profile as the user sees it.
    var profileCookies: [String: (cookies: String?, userAgent: String?)] = [:]
    /// Profiles being listed (or listed) with those cookies, by profile address (see startListing).
    @Published var listings: [String: ProfileListing] = [:]
    private var lastMinute = ""
    private var clipboardCount = NSPasteboard.general.changeCount
    private let limiter = SpeedLimiter()
    private var timer: Timer?
    private var ticks = 0
    /// Waiting downloads (see AutoRetry) are tried at once when the network comes back or the Mac wakes.
    private var networkWatch: NetworkWatch?
    private var lastTick = Date()
    private var dataCap = DataCap.load()
    private var heldByCap: Set<UUID> = []
    private var lastReceived: [UUID: Int64] = [:]
    private var capHolding = false

    init() {
        try? FileManager.default.createDirectory(at: AppPaths.support, withIntermediateDirectories: true)
        if DangerousSites.enabled { Task.detached(priority: .background) { await DangerousSites.update() } }
        var loadedSettings = Self.load(AppSettings.self, from: AppPaths.settings) ?? AppSettings()
        let list = SavedFile.read([DownloadRecord].self, from: AppPaths.downloads)
        var loadedItems = list.value ?? []
        listDamaged = list.damaged
        legacySecrets = Secrets.collect(loadedItems, loadedSettings)
        if let saved = Self.vault.read() {
            vaultReadable = true
            stored = saved
            Secrets.fill(&loadedItems, &loadedSettings, from: saved)
        }
        settings = loadedSettings
        Adapters.required = loadedSettings.network.bindAdapter
        CategoryRules.list = loadedSettings.customCategories
        SiteVideo.extraArguments = loadedSettings.finish.videoArguments
        if loadedSettings.finish.dropTarget { DispatchQueue.main.async { DropTarget.update(true) } }
        let blocklist = loadedSettings.network.torrentBlocklist
        Task.detached { await TorrentBlocklist.refresh(blocklist) }
        if UserDefaults.standard.bool(forKey: MissingFiles.removeOnStartKey) { loadedItems.removeAll(where: MissingFiles.isMissing) }
        items = loadedItems
        var qs = Self.load([DownloadQueue].self, from: AppPaths.queues) ?? []
        if !qs.contains(where: \.isMain) { qs.insert(.main, at: 0) }
        queues = qs
        for i in items.indices where items[i].status.isActive {
            if items[i].listing == true {  // a Profile Batch search interrupted by quit: double-click searches again
                items[i].status = .failed; items[i].error = "Interrupted. Double-click to search again."
            } else { items[i].status = .queued }  // interrupted by quit
        }
        applySpeedLimit()
        Self.applyAppearance(settings.appearance, scheme: settings.colorScheme)
        settings.debrid.key = Debrid.loadKey()
        Debrid.settings = settings.debrid
        timer = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { [weak self] _ in
            Task { @MainActor in self?.tick() }
        }
        networkWatch = NetworkWatch { [weak self] in Task { @MainActor in self?.retryWaitingNow() } }
        NSWorkspace.shared.notificationCenter.addObserver(forName: NSWorkspace.didWakeNotification, object: nil, queue: .main) { [weak self] _ in
            Task { @MainActor in self?.retryWaitingNow() }
        }
        if settings.notifications {
            UNUserNotificationCenter.current().requestAuthorization(options: [.alert, .sound]) { _, _ in }
        }
        // Lists saved by 0.6.1 or older hold cookies and passwords in the file: move them into the secrets file now.
        persist()
        saveSettings()
        collectInbox()
        schedule()
        applyRemote()
        DispatchQueue.global(qos: .utility).async {
            Leftovers.clear(parts: AppPaths.parts)
            SiteVideoTools.prepare()  // keeps the video engine current
        }
    }

    /// Sample list for the README screenshots (only used when the app is started with NDM_DEMO=1).
    func loadDemo(_ records: [DownloadRecord], queues extra: [DownloadQueue]) {
        items = records
        queues = [.main] + extra
        schedule()
    }

    // MARK: adding

    struct AddOptions {
        var folder: URL?
        var fileName: String?
        var queueID: String = DownloadQueue.mainID
        var start = true
        var username = ""
        var password = ""
        var checksum = ""
        var speedLimitKBps = 0
        var audioOnly = false
        var maxHeight: Int?  // a single video link's highest picture quality (nil = best)
        var infoJSON: String?  // a single video link's details, already looked up in the Add window
        var gallery = false    // the whole gallery with the gallery engine
        var rememberFolder = true  // false for Profile Batch: its per-profile folder is not "the last folder used"
        var package: String?   // Link Grabber package name
        var unpack = false     // unpack the package's archives when all of it is done
    }

    func add(links text: String, options: AddOptions = AddOptions()) {
        // A browser's "Copy as cURL": the address with its referrer, cookies, browser name and login.
        if CurlCommand.looks(text) {
            switch CurlCommand.parse(text) {
            case .success(let r):
                var job = DownloadJob(url: r.url.absoluteString)
                job.referrer = r.referrer; job.cookies = r.cookies; job.userAgent = r.userAgent
                job.username = r.username; job.password = r.password
                if let n = options.fileName, !n.isEmpty { job.fileName = n }
                add(job, options: options)
                if !r.ignored.isEmpty { post("Added from cURL", "Not repeated: \(r.ignored.joined(separator: ", ")).") }
            case .failure(let f):
                post("Could not add the cURL command", f.description)
            }
            return
        }
        let lines = Links.split(text)
        for line in lines {
            var job = DownloadJob(url: line)
            if lines.count == 1, let n = options.fileName, !n.isEmpty { job.fileName = n }
            if lines.count == 1 { job.infoJSON = options.infoJSON; job.maxHeight = options.maxHeight }
            if job.validURL != nil { add(job, options: options) }
        }
    }

    /// Adds the downloads of a list saved by another download manager (see DownloadLists), waiting in the queue,
    /// without the ones already in the list.
    func addImported(_ text: String, queueID: String) -> (added: Int, skipped: Int) {
        var options = AddOptions()
        options.queueID = queueID
        options.start = false
        var added = 0
        var skipped = 0
        for job in DownloadLists.read(text).jobs {
            guard let url = job.validURL, Duplicates.find(items, url) == nil else { skipped += 1; continue }
            if add(job, options: options) != nil { added += 1 } else { skipped += 1 }
        }
        return (added, skipped)
    }

    /// A link to an account, channel or playlist opens Profile Batch, where the videos are chosen: added like a video,
    /// everything on it would be downloaded. False for all other links.
    func openList(_ job: DownloadJob) -> Bool {
        guard job.gallery != true, job.stream != true, let url = job.validURL, Playlists.isPlaylist(url.absoluteString) else { return false }
        MediaWindows.showPlaylist(url.absoluteString)
        return true
    }

    @discardableResult
    func add(_ job: DownloadJob, options o: AddOptions = AddOptions()) -> UUID? {
        guard let url = job.validURL else { return nil }
        if !o.gallery, openList(job) { return nil }
        let site = !o.gallery && (job.site == true || (SiteVideo.isSupported(url) && job.stream != true))
        let stream = !o.gallery && !site && (job.stream == true || HLS.isPlaylistURL(url))
        var name = job.fileName.map(FileNames.sanitize) ?? FileNames.fromURL(url)
        if stream { name = (name as NSString).deletingPathExtension + ".mp4" }
        if site && job.fileName == nil { name = "Video from \(url.host ?? "site")" }
        if o.gallery && job.fileName == nil { name = "Gallery from \(url.host ?? "site")" }
        // A link the user asked to refresh: keep what is downloaded and continue from the new address.
        if let i = items.firstIndex(where: { $0.awaitingRefresh == true && $0.fileName == name }) {
            items[i].url = url
            items[i].cookies = job.cookies ?? items[i].cookies
            items[i].referrer = job.referrer ?? items[i].referrer
            items[i].awaitingRefresh = nil
            items[i].status = .queued
            items[i].error = nil
            persist()
            schedule()
            return items[i].id
        }
        // The same link is already in the list (or was downloaded and the file is still there): ask, skip or add again.
        if !o.gallery, let existing = Duplicates.find(items, url) {
            switch settings.duplicateAction {
            case "skip":
                post("Already in the list", existing.fileName)
                return nil
            case "again":
                break
            default:
                let alert = NSAlert()
                alert.messageText = existing.status == .finished ? "This file was downloaded before" : "This link is already in the list"
                alert.informativeText = "\(existing.fileName)\n\nDownloading it again saves a new copy; nothing is written over."
                alert.addButton(withTitle: "Skip")
                alert.addButton(withTitle: "Download Again")
                if alert.runModal() == .alertFirstButtonReturn { return nil }
            }
        }
        // Settings for this website (Settings → Sites): its folder unless another one was chosen, its login, user agent and limit.
        let profile = HostProfiles.match(settings.hostProfiles, url)
        var folder = job.folder.map { URL(fileURLWithPath: $0, isDirectory: true) } ?? o.folder ?? settings.folder
        if let siteFolder = profile?.folder, !siteFolder.isEmpty, job.folder == nil, o.folder == nil || o.folder == settings.folder {
            folder = URL(fileURLWithPath: siteFolder, isDirectory: true)
        }
        let agent = (profile?.userAgent).flatMap { $0.isEmpty ? nil : $0 } ?? job.userAgent
        var record = DownloadRecord(url: url, folder: folder, fileName: name, referrer: job.referrer,
                                    cookies: job.cookies, userAgent: agent)
        if !o.gallery, TorrentSource.isTorrent(url.absoluteString) { record.torrent = TorrentTask(source: url.absoluteString) }
        if o.gallery { record.gallery = true }
        if let p = o.package, !p.isEmpty { record.package = p; record.unpackWhenDone = o.unpack ? true : nil }
        if let f = o.folder, o.package == nil, o.rememberFolder, settings.rememberLastFolder,
           f.standardizedFileURL.path != settings.startFolder.standardizedFileURL.path { settings.usedFolder(f) }
        if stream { record.isStream = true }
        if site {
            record.siteVideo = true
            record.audioOnly = (job.audioOnly ?? o.audioOnly) ? true : nil
            record.maxHeight = record.audioOnly == true ? nil : job.maxHeight
            record.infoJSON = job.infoJSON
        }
        record.queueID = job.queue.map(queueID(named:))
            ?? (o.queueID == DownloadQueue.mainID ? (profile?.queueName).flatMap { $0.isEmpty ? nil : queueID(named: $0) } : nil)
            ?? o.queueID
        record.username = job.username ?? (o.username.isEmpty ? nil : o.username) ?? (profile?.username).flatMap { $0.isEmpty ? nil : $0 }
        let ownLogin = job.username != nil || !o.username.isEmpty
        record.password = job.password ?? (o.password.isEmpty ? nil : o.password) ?? (ownLogin ? nil : (profile?.password).flatMap { $0.isEmpty ? nil : $0 })
        record.checksum = job.checksum ?? (o.checksum.isEmpty ? nil : o.checksum)
        let limit = job.speedLimitKBps ?? (o.speedLimitKBps > 0 ? o.speedLimitKBps : profile?.speedLimitKBps ?? 0)
        record.speedLimitKBps = limit > 0 ? limit : nil
        if !(job.start ?? (profile?.startAtOnce == false ? false : o.start)) { record.status = .paused }
        // A site known to spread malware: listed as stopped, never fetched.
        if DangerousSites.contains(url) { record.status = .failed; record.error = String(localized: "Stopped: this site is known to spread malware") }
        items.append(record)
        schedule()
        persist()
        return record.id
    }

    func addBatch(links: [String], options: AddOptions) -> Int {
        add(links: links.joined(separator: "\n"), options: options)
        return links.count
    }

    func addBatch(_ pattern: String, options: AddOptions) throws -> Int {
        let links = try BatchPattern.expand(pattern)
        add(links: links.joined(separator: "\n"), options: options)
        return links.count
    }

    /// Downloads handed over by the browser extension and the ndm command.
    /// A link the user clicked in the browser opens the download window (unless turned off); the same link
    /// already downloading is never added twice, its progress window is shown instead.
    func collectInbox() {
        let jobs = Inbox().collect()
        guard !jobs.isEmpty else { return }
        var browserJob = false
        for job in jobs {
            if job.fromBrowser == true { browserJob = true }
            if addForConversion(job) { continue }  // the extension's "Convert with Nexonic"
            if let dup = items.first(where: { $0.url.absoluteString == job.url && ($0.status.isActive || $0.status == .queued) }) {
                if settings.showProgressWindow && job.fromBrowser == true { ProgressWindow.show(dup.id, manager: self) }
                continue
            }
            if job.profile == true {
                // The extension's Download all: Profile Batch lists the profile with the browser's cookies, then the user
                // picks Download Now or Add to Queue.
                profileCookies[ProfileBatch.key(job.url)] = (job.cookies, job.userAgent)
                // Download all: Profile Batch opens with the page's own posts listed while the rest is found in the background
                // (a row shows the count); the user picks the folder and quality, and what is found later follows that choice.
                startListing(job.url, max: ProfileBatch.limit, seed: ProfileBatch.pageEntries(job.links ?? []))
                MediaWindows.showPlaylist(job.url)
                continue
            }
            if DownloadInfoWindow.isOpen(for: job.url) { continue }
            if job.gallery == true && !(job.fromBrowser == true && settings.showDownloadDialog) {
                // An Instagram post from the extension, without the download window: its video or photos, straight away.
                var o = AddOptions(); o.gallery = true
                add(job, options: o)
                continue
            }
            if job.fromBrowser == true && settings.showDownloadDialog {
                DownloadInfoWindow.show(job, manager: self)
                continue
            }
            let id = add(job)
            if let id, job.fromBrowser == true, job.start != false, settings.showProgressWindow {
                ProgressWindow.show(id, manager: self)
            }
        }
        if browserJob && settings.bringToFrontOnBrowserDownload { Self.showMainWindow?() }
    }

    // MARK: control

    /// Downloads canceled while their transfer was still stopping.
    private var canceled = Set<UUID>()
    /// Downloads a site refused for a while (Instagram's "redirect to home page"), and how often they were tried again.
    private var siteRetries: [UUID: Int] = [:]
    private var warnedNoResume: Set<UUID> = []

    /// Downloads whose wait after a temporary problem is over start again, from where they stopped.
    private func retryDue() {
        let now = Date()
        var any = false
        for i in items.indices where AutoRetry.due(items[i], now: now) && transfers[items[i].id] == nil {
            items[i].status = .queued
            items[i].retryAt = nil  // the count stays, so the next wait is longer if it fails again
            items[i].error = nil
            any = true
        }
        if any { persist(); schedule() }
    }

    /// The network is back or the Mac woke up: no need to sit out the rest of the waits.
    private func retryWaitingNow() {
        let now = Date()
        for i in items.indices where AutoRetry.waiting(items[i]) && (items[i].retryAt ?? now) > now { items[i].retryAt = now }
        retryDue()
    }

    func pause(_ id: UUID) {
        if let r = items.first(where: { $0.id == id }), r.listing == true { listings[ProfileBatch.key(r.url.absoluteString)]?.stop.set(); return }
        manual.remove(id)
        if let t = transfers[id] { t.pause() } else { update(id) { if $0.status != .finished { $0.status = .paused }; AutoRetry.clear(&$0) } }
    }

    func resume(_ id: UUID) {
        if let r = items.first(where: { $0.id == id }), r.listing == true { MediaWindows.showPlaylist(r.url.absoluteString); return }
        canceled.remove(id)
        update(id) { if [.paused, .failed].contains($0.status) { $0.status = .queued; $0.error = nil }; AutoRetry.clear(&$0) }
        if UserDefaults.standard.integer(forKey: Self.manualKey) > 0 { manual.insert(id); schedule(); return }
        if let q = items.first(where: { $0.id == id })?.queue, let i = queues.firstIndex(where: { $0.id == q }), !queues[i].running {
            queues[i].running = true  // resuming a download starts its queue
        }
        schedule()
    }

    /// Stops a download and deletes what was downloaded so far, keeping it in the list as Canceled.
    /// Resume or Try Again starts it again from the beginning.
    func cancel(_ id: UUID) {
        canceled.insert(id)  // late updates from the stopped transfer are ignored
        transfers.removeValue(forKey: id)?.discard()
        update(id) { r in
            guard r.status != .finished else { return }
            Transfer.deleteTemporaryFiles(&r)
            r.status = .failed
            r.error = DownloadRecord.canceledMessage
            r.segments = []
            r.videoParts = nil; r.videoStep = nil
            r.streamDone = nil; r.streamBytes = nil
        }
        schedule()
    }

    /// A Profile Batch search's row (ProfileBatchManager): at the top of the list, replacing an earlier one of that profile.
    func putListingRow(_ r: DownloadRecord) {
        let key = ProfileBatch.key(r.url.absoluteString)
        items.removeAll { $0.listing == true && ProfileBatch.key($0.url.absoluteString) == key }
        items.insert(r, at: 0)
        persist()
    }

    func remove(_ id: UUID, deleteFile: Bool = false) {
        if let r = items.first(where: { $0.id == id }), r.listing == true {  // a Profile Batch search: stop it, nothing to delete
            listings[ProfileBatch.key(r.url.absoluteString)]?.stop.set()
            items.removeAll { $0.id == id }
            persist()
            return
        }
        transfers.removeValue(forKey: id)?.discard()
        if deleteFile, let path = items.first(where: { $0.id == id })?.savedPath {
            try? FileManager.default.trashItem(at: URL(fileURLWithPath: path), resultingItemURL: nil)
        }
        if var r = items.first(where: { $0.id == id }) { Transfer.deleteTemporaryFiles(&r) }
        if let info = items.first(where: { $0.id == id })?.infoJSON { try? FileManager.default.removeItem(atPath: info) }
        items.removeAll { $0.id == id }
        persist()
        schedule()
    }

    func pauseAll() { for i in items where i.status.isActive || i.status == .queued { pause(i.id) } }
    func resumeAll() { for i in items where i.status == .paused || i.status == .failed { resume(i.id) } }
    /// Removes finished downloads whose file was deleted or moved outside the app; returns how many.
    @discardableResult func removeMissing() -> Int {
        let gone = items.filter(MissingFiles.isMissing).map(\.id)
        items.removeAll { gone.contains($0.id) }
        if !gone.isEmpty { persist() }
        return gone.count
    }

    func clearFinished() { for i in items where i.status == .finished { remove(i.id) } }

    func reveal(_ id: UUID) {
        guard let path = items.first(where: { $0.id == id })?.savedPath else { return }
        NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: path)])
    }

    func open(_ id: UUID) {
        guard let path = items.first(where: { $0.id == id })?.savedPath else { return }
        NSWorkspace.shared.open(URL(fileURLWithPath: path))
    }

    /// Continues from a new address, keeping what is already downloaded.
    func refresh(_ id: UUID, with link: String?) {
        if let t = transfers[id] {
            pendingRefresh[id] = .some(link)  // applied once the transfer has stopped
            t.pause()
            return
        }
        var fresh = false
        update(id) { r in
            if let link, let u = DownloadJob(url: link).validURL {
                r.url = u
                r.awaitingRefresh = nil
                r.status = .queued
                r.error = nil
                AutoRetry.clear(&r)  // a fresh link starts with fresh retries
                fresh = true
            } else {
                r.awaitingRefresh = true  // the next browser download with this file name continues it
                r.status = .paused
                r.error = "Waiting for a fresh link from the browser"
            }
        }
        if fresh {
            // Like Resume: it starts even when its queue is stopped.
            if UserDefaults.standard.integer(forKey: Self.manualKey) > 0 { manual.insert(id) }
            else if let q = items.first(where: { $0.id == id })?.queue, let i = queues.firstIndex(where: { $0.id == q }), !queues[i].running {
                queues[i].running = true
            }
        }
        schedule()
    }

    func setDetails(_ id: UUID, username: String, password: String, checksum: String, speedLimitKBps: Int, queueID: String) {
        update(id) { r in
            r.username = username.isEmpty ? nil : username
            r.password = password.isEmpty ? nil : password
            r.checksum = checksum.isEmpty ? nil : checksum
            r.speedLimitKBps = speedLimitKBps > 0 ? speedLimitKBps : nil
            r.queueID = queueID
        }
        transfers[id]?.ownLimiter.setLimit(bytesPerSecond: max(0, speedLimitKBps) * 1024)
        schedule()
    }

    func verify(_ id: UUID, expected: String) -> String {
        guard let r = items.first(where: { $0.id == id }), let path = r.savedPath else { return "The file is not downloaded yet" }
        guard let (algorithm, hex) = Checksum.parse(expected) else { return "Paste an MD5, SHA-1, SHA-256 or SHA-512 value" }
        guard let actual = try? Checksum.compute(algorithm, file: URL(fileURLWithPath: path)) else { return "The file could not be read" }
        let result = actual == hex ? "\(algorithm.rawValue) matches" : "\(algorithm.rawValue) does not match (got \(actual))"
        update(id) { $0.checksum = expected; $0.checksumResult = result }
        return result
    }

    // MARK: queues and scheduler

    func queueName(_ id: String) -> String { queues.first { $0.id == id }?.name ?? "Main queue" }

    func queueID(named name: String) -> String {
        if let q = queues.first(where: { $0.name.caseInsensitiveCompare(name) == .orderedSame }) { return q.id }
        let q = DownloadQueue(name: name, running: true)
        queues.append(q)
        return q.id
    }

    func newQueue() -> String {
        var n = queues.count + 1
        while queues.contains(where: { $0.name == "Queue \(n)" }) { n += 1 }
        let q = DownloadQueue(name: "Queue \(n)")
        queues.append(q)
        return q.id
    }

    func deleteQueue(_ id: String) {
        guard id != DownloadQueue.mainID else { return }
        for i in items.indices where items[i].queueID == id { items[i].queueID = nil }
        queues.removeAll { $0.id == id }
        persist()
        schedule()
    }

    func startQueue(_ id: String) {
        guard let i = queues.firstIndex(where: { $0.id == id }) else { return }
        queues[i].running = true
        for j in items.indices where items[j].queue == id && [.paused, .failed].contains(items[j].status) && items[j].awaitingRefresh != true {
            items[j].status = .queued
            items[j].error = nil
        }
        persist()
        schedule()
    }

    func stopQueue(_ id: String) {
        guard let i = queues.firstIndex(where: { $0.id == id }) else { return }
        queues[i].running = false
        for item in items where item.queue == id && item.status.isActive {
            requeue.insert(item.id)
            transfers[item.id]?.pause()
        }
    }

    private func runTimetable() {
        let now = Date()
        let minute = QueueClock.hhmm(now)
        guard minute != lastMinute else { return }
        lastMinute = minute
        for q in queues {
            if QueueClock.shouldStart(q, at: now) {
                startQueue(q.id)
                if let i = queues.firstIndex(where: { $0.id == q.id }) { queues[i].lastStartDay = QueueClock.dayKey(now) }
            } else if QueueClock.shouldStop(q, at: now) {
                stopQueue(q.id)
            }
        }
    }

    private func checkQueuesDone() {
        for q in queues where q.running {
            let busy = items.contains { $0.queue == q.id && ($0.status.isActive || $0.status == .queued) }
            if busy { queuesWithWork.insert(q.id); continue }
            guard queuesWithWork.remove(q.id) != nil else { continue }
            if !q.isMain, let i = queues.firstIndex(where: { $0.id == q.id }) { queues[i].running = false }
            afterQueue(q)
        }
    }

    private func afterQueue(_ q: DownloadQueue) { perform(q.afterDone, done: q.name) }

    /// Quit, sleep or shut down once something is done (a queue, or a download's Options on completion).
    private func perform(_ action: AfterQueue, done name: String) {
        switch action {
        case .nothing:
            return
        case .quit:
            persist()
            NSApp.terminate(nil)
        case .sleep:
            post("Finished", "\(name) is done. The Mac will sleep now.")
            run("/usr/bin/pmset", ["sleepnow"])
        case .shutDown:
            persist()
            post("Finished", "\(name) is done. Shutting down.")
            var error: NSDictionary?
            NSAppleScript(source: "tell application \"System Events\" to shut down")?.executeAndReturnError(&error)
        }
    }

    private func schedule() {
        if capHolding { return }  // the download limit is reached: nothing starts until the next period
        for q in queues where q.running {
            let limit = q.isMain ? settings.maxActive : q.maxActive
            var slots = max(1, limit) - items.filter { $0.queue == q.id && $0.status.isActive && $0.status != .seeding }.count
            for item in items where item.queue == q.id && item.status == .queued && slots > 0 && transfers[item.id] == nil && !manual.contains(item.id) && item.listing != true {
                slots -= 1
                startTransfer(item)
            }
        }
        // Downloads resumed by hand: their own slots (Settings → Connection), whether or not their queue runs.
        var free = UserDefaults.standard.integer(forKey: Self.manualKey) - items.filter { manual.contains($0.id) && $0.status.isActive && $0.status != .seeding }.count
        for item in items where manual.contains(item.id) && item.status == .queued && free > 0 && transfers[item.id] == nil {
            free -= 1
            startTransfer(item)
        }
    }

    /// Settings key: downloads resumed by hand that may run beside the queues (0 = they wait for a queue slot).
    static let manualKey = "maxManualActive"
    private var manual = Set<UUID>()

    private func startTransfer(_ item: DownloadRecord) {
        if DangerousSites.contains(item.url), let i = items.firstIndex(where: { $0.id == item.id }) {
            items[i].status = .failed
            items[i].error = String(localized: "Stopped: this site is known to spread malware")
            persist()
            return
        }
        let t: Downloader
        let profile = HostProfiles.match(settings.hostProfiles, item.url)
        let proxy = profile?.proxy ?? settings.proxy
        let connections = max(1, min(256, profile?.maxConnections ?? settings.connections))
        if item.gallery == true {
            t = GalleryTransfer(record: item, sortIntoCategories: settings.sortIntoCategoryFolders,
                                speedLimitKBps: settings.speedLimitKBps, proxy: proxy)
        } else if item.torrent != nil {
            t = TorrentTransfer(record: item, settings: settings)
        } else if item.siteVideo == true {
            t = SiteVideoTransfer(record: item, sortIntoCategories: settings.sortIntoCategoryFolders,
                                  speedLimitKBps: settings.speedLimitKBps, proxy: proxy)
        } else if item.isStream == true {
            t = StreamTransfer(record: item, connections: connections, limiter: limiter,
                               sortIntoCategories: settings.sortIntoCategoryFolders, proxy: proxy)
        } else {
            t = Transfer(record: item, connections: connections, limiter: limiter,
                         sortIntoCategories: settings.sortIntoCategoryFolders, proxy: proxy,
                         options: {
                             var o = TransferOptions.from(settings.network.clamped, profile)
                             o.autoConnections = settings.autoConnections && profile?.maxConnections == nil  // a site's own number is kept
                             return o
                         }())
        }
        t.onChange = { [weak self] rec in Task { @MainActor in self?.changed(rec) } }
        transfers[item.id] = t
        update(item.id) { $0.status = .probing }
        t.start()
    }

    private func changed(_ rec: DownloadRecord) {
        if canceled.contains(rec.id) { return }
        guard let i = items.firstIndex(where: { $0.id == rec.id }) else { return }
        let before = items[i].status
        var rec = rec
        // Fields edited in the app while the transfer runs stay as edited.
        rec.queueID = items[i].queueID
        rec.speedLimitKBps = items[i].speedLimitKBps
        rec.onComplete = items[i].onComplete
        if let edited = items[i].torrent, rec.torrent != nil {  // torrent settings changed while it runs
            rec.torrent?.options = edited.options; rec.torrent?.priorities = edited.priorities
            rec.size = rec.torrent?.selectedSize
        }
        if rec.status == .paused, requeue.remove(rec.id) != nil { rec.status = .queued }
        if items[i].torrent?.notified == true { rec.torrent?.notified = true }
        if rec.torrent?.metadata?.payloadComplete == true, rec.torrent?.notified != true {
            rec.torrent?.notified = true
            finished(rec)
        }
        items[i] = rec
        if rec.status == .seeding, before != .seeding { persist(); schedule() }
        if rec.status == .paused, let link = pendingRefresh.removeValue(forKey: rec.id) {
            transfers.removeValue(forKey: rec.id)
            refresh(rec.id, with: link)
            return
        }
        // A big file from a server that can't continue a stopped download: say so once, before anything goes wrong.
        if rec.status == .downloading, !rec.acceptsRanges, (rec.size ?? 0) > 200 << 20, rec.torrent == nil, rec.siteVideo != true,
           rec.isStream != true, rec.gallery != true, warnedNoResume.insert(rec.id).inserted {
            post("This download can't be resumed", "\(rec.fileName): the server can't continue a stopped download, so if the connection drops it starts over")
        }
        if before != rec.status, [.finished, .failed, .paused, .queued].contains(rec.status) {
            transfers.removeValue(forKey: rec.id)
            if rec.status == .finished, rec.torrent == nil, !convertFinished(rec) { finished(rec) }
            if rec.status == .failed, GalleryDl.throttled(rec.error ?? ""), (siteRetries[rec.id] ?? 0) < 3 {
                // The site refused for a while: tried again by itself after a pause (5, 10, then 15 minutes).
                let n = (siteRetries[rec.id] ?? 0) + 1, id = rec.id
                siteRetries[id] = n
                items[i].error = String(format: String(localized: "The site refused for a while; trying again in %d min."), 5 * n)
                Task { @MainActor [weak self] in
                    try? await Task.sleep(nanoseconds: UInt64(5 * 60 * n) * 1_000_000_000)
                    guard let self, !self.canceled.contains(id), self.items.first(where: { $0.id == id })?.status == .failed else { return }
                    self.resume(id)
                }
            } else if rec.status == .failed, !AutoRetry.waiting(rec) {
                // A temporary problem is retried by itself (see retryDue): no alert unless it stops for good.
                post("Download failed", "\(rec.fileName): \(rec.error ?? "")")
                tellPhone(rec.fileName, ok: false)
            }
            if rec.status == .paused, rec.awaitingRefresh == true, before != .paused {
                post("The link has expired", "\(rec.fileName): click the download again in your browser, or use Refresh Link, to continue")
            }
            persist()
            schedule()
        }
    }

    func addTorrent(_ task: TorrentTask, folder: URL, queueID: String, limit: Int, start: Bool) throws {
        if let reason = TorrentPolicy.unavailable(settings) { throw TorrentFailure(reason) }
        _ = try task.selectedPriorities(); try task.options.validate()
        let url = URL(string: task.source).flatMap { $0.scheme == nil ? nil : $0 } ?? URL(fileURLWithPath: task.source)
        var record = DownloadRecord(url: url, folder: folder, fileName: task.metadata?.name)
        record.torrent = task; record.size = task.selectedSize; record.queueID = queueID
        record.speedLimitKBps = limit; record.status = start ? .queued : .paused
        items.append(record); persist(); schedule()
    }

    /// Connected peers of a running torrent.
    func torrentPeers(_ id: UUID) -> [TorrentPeer] { (transfers[id] as? TorrentTransfer)?.peers() ?? [] }
    /// Asks trackers and DHT for more peers now.
    func reannounce(_ id: UUID) { (transfers[id] as? TorrentTransfer)?.reannounce() }

    /// Saves a torrent's settings. `trackers` replaces its tracker list when given.
    func updateTorrent(_ id: UUID, task: TorrentTask, limit: Int, trackers: [String]? = nil) throws {
        _ = try task.selectedPriorities(); try task.options.validate()
        guard let index = items.firstIndex(where: { $0.id == id }) else { return }
        var updated = task
        // A running torrent takes the new settings right away; a stopped one uses them when it starts.
        if let running = transfers[id] as? TorrentTransfer, try running.apply(updated, limitKBps: limit, trackers: trackers) {
            if updated.priorities != items[index].torrent?.priorities { updated.notified = false }
            items[index].torrent = updated; items[index].size = updated.selectedSize; items[index].speedLimitKBps = limit
            persist()
            return
        }
        guard transfers[id] == nil else { pause(id); throw TorrentFailure("Pausing and saving checkpoint. Open settings again after the task stops.") }
        if updated.priorities != items[index].torrent?.priorities { updated.notified = false; items[index].finished = nil; items[index].savedPath = nil }
        items[index].torrent = updated; items[index].size = updated.selectedSize
        items[index].speedLimitKBps = limit; items[index].status = .paused
        persist()
    }

    // MARK: after a download

    // MARK: keeping files in sync

    private var syncing = false

    /// Checks the synced files that are due, one at a time in the background (once a minute). A changed file is
    /// downloaded again; the old copy is replaced only when the new one is complete (see DownloadSync).
    private func checkSyncs() {
        guard !syncing else { return }
        let now = Date()
        let due: [DownloadRecord] = items.filter { DownloadSync.due($0, now: now) && transfers[$0.id] == nil }
        guard !due.isEmpty else { return }
        syncing = true
        let session = URLSession(configuration: Network.configuration(proxy: settings.proxy))
        Task { @MainActor [self] in
            var changed = false
            for rec in due {
                let check = await DownloadSync.check(rec, session: session)
                guard let i = items.firstIndex(where: { $0.id == rec.id }), items[i].status == .finished else { continue }
                items[i].syncChecked = Date()
                if check.result == .changed {
                    DownloadSync.prepareRedownload(&items[i])
                    post("Updated on the server", "\(items[i].fileName): downloading the new version")
                    changed = true
                }
            }
            session.finishTasksAndInvalidate()
            syncing = false
            persist()
            if changed { schedule() }
        }
    }

    /// Keep in Sync: how often to check these finished files for a new version (nil = off).
    func setSync(_ ids: Set<UUID>, hours: Int?) {
        for id in ids {
            update(id) { r in
                guard DownloadSync.canSync(r) else { return }
                r.syncHours = (hours ?? 0) > 0 ? hours : nil
                r.syncChecked = Date()
            }
        }
        persist()
    }

    /// Checks these synced files now instead of at their next time.
    func checkSyncNow(_ ids: Set<UUID>) {
        for id in ids { update(id) { r in if (r.syncHours ?? 0) > 0 { r.syncChecked = nil } } }
        checkSyncs()
    }

    private func finished(_ original: DownloadRecord) {
        // An updated synced file takes the old copy's place and keeps its name.
        var synced = original
        let replaced = DownloadSync.finished(&synced, now: Date())
        if original.syncHours != nil || original.syncReplace != nil {
            let s = synced
            update(original.id) { r in
                r.syncChecked = s.syncChecked; r.syncReplace = s.syncReplace
                r.savedPath = s.savedPath; r.fileName = s.fileName
            }
        }
        let rec = replaced ? synced : renamedByMask(synced)
        guard let path = rec.savedPath else { return }
        let file = URL(fileURLWithPath: path)
        tellPhone(rec.fileName, ok: true)
        if settings.markDownloads { markAsDownloaded(file, from: rec.url) }
        if settings.playSound && !QuietHours.contains(settings.quietHours, at: Date()) { NSSound(named: "Glass")?.play() }
        var body = rec.fileName
        if let c = rec.checksumResult { body += " – \(c)" }
        post("Download finished", body)
        if settings.scanEnabled { scan(file) }
        // Downloads › Unpack Finished Archives (off by default), and Link Grabber packages once all of them is done
        for archive in LinkGrabber.toUnpack(rec, all: items, unpackAll: UserDefaults.standard.bool(forKey: "extractZips")) {
            unzip(URL(fileURLWithPath: archive))
        }
        if settings.showCompleteDialog { CompleteWindow.show(rec, manager: self) }
        // The download's own Options on completion.
        let action = rec.onComplete ?? ""
        switch action {
        case "open": NSWorkspace.shared.open(file)
        case "folder": NSWorkspace.shared.activateFileViewerSelecting([file])
        default: if let a = AfterQueue(rawValue: action) { perform(a, done: rec.fileName) }
        }
    }

    /// Settings → Extras → Rename finished files: the file gets the pattern's name (a free one in its folder).
    private func renamedByMask(_ rec: DownloadRecord) -> DownloadRecord {
        guard rec.torrent == nil, rec.listing != true, let path = rec.savedPath,
              let name = RenameMask.apply(settings.finish.renameMask, fileName: rec.fileName, url: rec.url,
                                         date: rec.finished ?? Date(), category: rec.category.rawValue) else { return rec }
        let from = URL(fileURLWithPath: path)
        let to = FileNames.unique(name, in: from.deletingLastPathComponent())
        guard (try? FileManager.default.moveItem(at: from, to: to)) != nil else { return rec }
        update(rec.id) { $0.savedPath = to.path; $0.fileName = to.lastPathComponent }
        return items.first { $0.id == rec.id } ?? rec
    }

    /// Settings → Extras → Notify my phone: a short message to the chosen address (never the link or the folder).
    private func tellPhone(_ name: String, ok: Bool) {
        guard let r = FinishNotice.request(settings.finish.notifyURL, fileName: name, ok: ok) else { return }
        URLSession.shared.dataTask(with: r).resume()
    }

    /// Play while downloading: the part already there opens in the default player for its type.
    func playPartial(_ id: UUID) {
        guard let r = items.first(where: { $0.id == id }) else { return }
        if r.status == .finished { open(id); return }
        guard PartialPlay.ready(r), let work = r.workFile else { return }
        // The file being written has a working suffix: a link with the real name lets the player know its type.
        let dir = FileManager.default.temporaryDirectory.appendingPathComponent("NexonicPlay", isDirectory: true)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let link = dir.appendingPathComponent(r.fileName)
        try? FileManager.default.removeItem(at: link)
        guard (try? FileManager.default.createSymbolicLink(at: link, withDestinationURL: URL(fileURLWithPath: work))) != nil else { return }
        NSWorkspace.shared.open(link)
    }

    /// Quick Look of a finished file, or of the part there while it downloads.
    func quickLook(_ id: UUID) {
        guard let r = items.first(where: { $0.id == id }), let path = r.savedPath ?? r.workFile else { return }
        let p = Process()
        p.executableURL = URL(fileURLWithPath: "/usr/bin/qlmanage")
        p.arguments = ["-p", path]
        p.standardOutput = FileHandle.nullDevice; p.standardError = FileHandle.nullDevice
        try? p.run()
    }

    /// Video tools: "mp4" (the same video in an .mp4 file) or "audio" (its sound alone), without re-encoding.
    func convert(_ id: UUID, to kind: String) {
        guard let r = items.first(where: { $0.id == id }), r.status == .finished, let input = r.savedPath,
              let ffmpeg = FFmpeg.path else { post("Video tools", "The video engine's tools are not installed yet."); return }
        let name = (input as NSString).lastPathComponent
        DispatchQueue.global().async { [weak self] in
            let output: String
            let args: [String]
            if kind == "mp4" {
                output = MediaTools.output(for: input, ext: "mp4")
                args = MediaTools.remuxArguments(input: input, output: output)
            } else {
                output = MediaTools.output(for: input, ext: MediaTools.audioExtension(codec: DownloadManager.audioCodec(input, ffmpeg: ffmpeg)))
                args = MediaTools.audioArguments(input: input, output: output)
            }
            let p = Process()
            p.executableURL = URL(fileURLWithPath: ffmpeg)
            p.arguments = args
            p.standardOutput = FileHandle.nullDevice; p.standardError = FileHandle.nullDevice
            var ok = (try? p.run()) != nil
            if ok { p.waitUntilExit(); ok = p.terminationStatus == 0 && FileManager.default.fileExists(atPath: output) }
            if !ok { try? FileManager.default.removeItem(atPath: output) }
            DispatchQueue.main.async {
                self?.post(ok ? "Saved" : "Could not convert", ok ? (output as NSString).lastPathComponent : "\(name): this file's video or sound can't be copied into that format.")
                if ok { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: output)]) }
            }
        }
    }

    /// The first sound track's codec, as ffmpeg reports it ("Audio: aac …").
    nonisolated static func audioCodec(_ input: String, ffmpeg: String) -> String {
        let p = Process(), pipe = Pipe()
        p.executableURL = URL(fileURLWithPath: ffmpeg)
        p.arguments = ["-hide_banner", "-i", input]
        p.standardError = pipe; p.standardOutput = FileHandle.nullDevice
        guard (try? p.run()) != nil else { return "" }
        let text = String(decoding: pipe.fileHandleForReading.readDataToEndOfFile(), as: UTF8.self)
        p.waitUntilExit()
        guard let r = text.range(of: #"Audio: ([a-z0-9]+)"#, options: .regularExpression) else { return "" }
        return String(text[r].dropFirst(7))
    }

    /// The progress window's Speed Limiter: applies at once (a torrent takes it when it next starts).
    func setSpeedLimit(_ id: UUID, kbps: Int) {
        update(id) { $0.speedLimitKBps = kbps > 0 ? kbps : nil }
        transfers[id]?.ownLimiter.setLimit(bytesPerSecond: max(0, kbps) * 1024)
    }

    /// The progress window's Options on completion.
    func setOnComplete(_ id: UUID, _ action: String?) {
        update(id) { $0.onComplete = action }
    }

    /// Lets macOS check the file the first time it is opened, as it does for browser downloads.
    private func markAsDownloaded(_ file: URL, from source: URL) {
        var values = URLResourceValues()
        values.quarantineProperties = [
            kLSQuarantineAgentNameKey as String: "Nexonic Download Manager",
            kLSQuarantineTypeKey as String: kLSQuarantineTypeWebDownload as String,
            kLSQuarantineDataURLKey as String: source.absoluteString,
        ]
        var f = file
        try? f.setResourceValues(values)
    }

    /// Unpacks into a new folder named after the archive ("Photos", then "Photos (2)"…): .zip with the system's ditto
    /// tool, .7z, .rar and .tar (.gz, .bz2, .xz) with its tar tool.
    private func unzip(_ file: URL) {
        let dir = file.deletingLastPathComponent()
        let zip = file.pathExtension.lowercased() == "zip"
        var stem = file.lastPathComponent
        for ext in [".tar.gz", ".tar.bz2", ".tar.xz", ".tgz", ".tbz2", ".txz", ".zip", ".7z", ".rar", ".tar", ".gz", ".bz2", ".xz"]
        where stem.lowercased().hasSuffix(ext) { stem = String(stem.dropLast(ext.count)); break }
        stem = stem.replacingOccurrences(of: #"\.part0*1$"#, with: "", options: [.regularExpression, .caseInsensitive])
        let base = stem.isEmpty ? "Archive" : stem
        var folder = dir.appendingPathComponent(base, isDirectory: true)
        var n = 2
        while FileManager.default.fileExists(atPath: folder.path) {
            folder = dir.appendingPathComponent("\(base) (\(n))", isDirectory: true)
            n += 1
        }
        let target = folder
        DispatchQueue.global().async {
            let p = Process()
            if zip {
                p.executableURL = URL(fileURLWithPath: "/usr/bin/ditto")
                p.arguments = ["-x", "-k", file.path, target.path]
            } else {
                try? FileManager.default.createDirectory(at: target, withIntermediateDirectories: true)
                p.executableURL = URL(fileURLWithPath: "/usr/bin/tar")
                p.arguments = ["-x", "-f", file.path, "-C", target.path]
            }
            var ok = false, tooBig = false
            let freeAtStart = UnpackLimit.freeSpace(at: dir.path)
            do {
                try p.run()
                // The tools have no limit of their own: a "zip bomb" is stopped before it fills the disk.
                while p.isRunning {
                    Thread.sleep(forTimeInterval: 0.5)
                    if let start = freeAtStart, let now = UnpackLimit.freeSpace(at: dir.path), p.isRunning,
                       UnpackLimit.mustStop(freeAtStart: start, freeNow: now) {
                        tooBig = true
                        p.terminate()
                        p.waitUntilExit()
                        break
                    }
                }
                p.waitUntilExit()
                ok = !tooBig && p.terminationStatus == 0
            } catch {
                ok = false
            }
            // The folder is new (made for this archive), so removing what a stopped unpack left there removes nothing else.
            if tooBig { try? FileManager.default.removeItem(at: target) }
            let unpacked = ok, stopped = tooBig
            Task { @MainActor in
                if stopped {
                    self.post("Unzipped", "\(file.lastPathComponent): stopped, it unpacks to more than 64 GB or would fill the disk")
                } else {
                    self.post("Unzipped", unpacked ? "\(file.lastPathComponent) → \(target.lastPathComponent)" : "\(file.lastPathComponent): could not be unzipped")
                }
            }
        }
    }

    private func scan(_ file: URL) {
        var words = CommandLineTool.words(settings.scanCommand)
        guard !words.isEmpty else { return }
        let exe = words.removeFirst()
        let args = words + [file.path]
        let name = file.lastPathComponent
        DispatchQueue.global().async {
            let p = Process()
            p.executableURL = URL(fileURLWithPath: exe)
            p.arguments = args
            let ok: Bool
            do {
                try p.run()
                p.waitUntilExit()
                ok = p.terminationStatus == 0
            } catch {
                ok = false
            }
            Task { @MainActor in
                self.post(ok ? "Virus scan passed" : "Virus scan warning",
                          ok ? name : "\(name): the scanner reported a problem or could not run")
            }
        }
    }

    /// Sets the Mac's repeating wake to one minute before this queue starts (pmset needs administrator rights, so macOS
    /// asks for the password). The result is reported as a notification.
    func scheduleWake(for queueID: String) {
        guard let i = queues.firstIndex(where: { $0.id == queueID }), let args = QueueClock.wakeArguments(queues[i]) else {
            post("Wake not set", "Turn on the start time and pick at least one day first.")
            return
        }
        let name = queues[i].name
        switch MacWake.apply(args) {
        case nil:
            queues[i].wakeToStart = true
            persist()
            post("Wake scheduled", "The Mac will wake \(args[3].prefix(5)) on the days of \(name).")
        case let problem?:
            post("Wake not set", problem)
        }
    }

    private func run(_ path: String, _ args: [String]) {
        let p = Process()
        p.executableURL = URL(fileURLWithPath: path)
        p.arguments = args
        try? p.run()
    }

    // MARK: clipboard

    private func watchClipboard() {
        let pb = NSPasteboard.general
        guard pb.changeCount != clipboardCount else { return }
        clipboardCount = pb.changeCount
        guard settings.monitorClipboard, addRequest == nil, let text = pb.string(forType: .string),
              let url = FileTypes.downloadLink(in: text, types: FileTypes.parse(settings.clipboardTypes)),
              !items.contains(where: { $0.url == url }) else { return }
        addRequest = AddRequest(links: url.absoluteString)
        NSApp.activate(ignoringOtherApps: true)
    }

    // MARK: timer

    func update(_ id: UUID, _ change: (inout DownloadRecord) -> Void) {
        guard let i = items.firstIndex(where: { $0.id == id }) else { return }
        change(&items[i])
        persist()
    }

    /// The speed schedule's limit when one of its rules applies now, else the normal limit.
    func applySpeedLimit() {
        let scheduled = SpeedSchedule.limit(SpeedSchedule.parse(settings.speedSchedule).rules, at: Date())
        limiter.setLimit(bytesPerSecond: (scheduled ?? settings.speedLimitKBps) * 1024)
    }

    private func tick() {
        ticks += 1
        let now = Date()
        if now.timeIntervalSince(lastTick) > 30 { retryWaitingNow() }  // the Mac was asleep
        lastTick = now
        if ticks % 2 == 0 { retryDue() }
        if ticks % 60 == 0 { applySpeedLimit() }  // every 30 seconds
        if ticks % 120 == 1 { checkFeeds() }        // feeds that are due, every minute
        if ticks % 120 == 61 { checkProfiles() }    // saved profiles that are due, every minute
        if ticks % 120 == 91 { checkSyncs() }       // files kept in sync that are due, every minute
        var s: [UUID: Double] = [:]
        // Averaged over the last 6 seconds: video sites deliver in bursts, so a single tick is often 0.
        for item in items where item.status.isActive {
            // Torrents report their own download speed.
            if let snapshot = item.torrent?.metadata { s[item.id] = Double(max(0, snapshot.downloadSpeed)); continue }
            var h = recent[item.id] ?? []
            h.append(item.received)
            if h.count > 13 { h.removeFirst(h.count - 13) }
            recent[item.id] = h
            if let first = h.first, let last = h.last, h.count > 1 {
                s[item.id] = max(0, Double(last - first) / (Double(h.count - 1) * 0.5))
            }
        }
        let activeIDs = Set(items.filter { $0.status.isActive }.map(\.id))
        recent = recent.filter { activeIDs.contains($0.key) }
        speeds = s
        let active = items.filter { $0.status.isActive }.count
        NSApp.dockTile.badgeLabel = active > 0 ? "\(active)" : nil
        watchClipboard()
        if ticks % 2 == 0 {
            collectInbox()
            runTimetable()
            checkQueuesDone()
        }
        countData()
        if ticks % 4 == 0 {
            persist()
            if settings.dataCapMB > 0 { dataCap.save() }
        }
    }

    /// Download limit: counts what arrived since the last tick; at the limit, downloads stop until the next period.
    private func countData() {
        var got: Int64 = 0
        for item in items {
            let now = item.received
            if item.status.isActive, let before = lastReceived[item.id], now > before { got += now - before }
            lastReceived[item.id] = now
        }
        guard settings.dataCapMB > 0 else { if capHolding { releaseCap() }; return }
        if dataCap.roll(Date(), hours: settings.dataCapHours), capHolding { releaseCap() }
        if capHolding, !dataCap.reached(limitMB: settings.dataCapMB) { releaseCap() }
        guard dataCap.add(got, limitMB: settings.dataCapMB), !capHolding else { return }
        capHolding = true
        for item in items where item.status.isActive && item.status != .seeding {
            heldByCap.insert(item.id)
            pause(item.id)
        }
        dataCap.save()
        let f = DateFormatter()
        f.setLocalizedDateFormatFromTemplate("EEE HH:mm")
        post("Download limit reached", "Downloads continue \(f.string(from: dataCap.nextPeriod(hours: settings.dataCapHours))) (Settings → Connection → Download limit).")
    }

    private func releaseCap() {
        capHolding = false
        for item in items where heldByCap.contains(item.id) && item.status == .paused { resume(item.id) }
        heldByCap = []
        schedule()
    }

    /// "512 MB of 2 GB used, resets Tue 14:00" while a download limit is set.
    var dataCapStatus: String? { settings.dataCapMB > 0 ? dataCap.describe(limitMB: settings.dataCapMB, hours: settings.dataCapHours) : nil }

    func eta(_ item: DownloadRecord) -> String {
        guard let size = item.size, let speed = speeds[item.id], speed > 0 else { return "" }
        let seconds = max(0, Double(size - item.received) / speed)  // never negative when a size was only an estimate
        if seconds > 99 * 24 * 3600 { return "more than 99 days" }
        let f = DateComponentsFormatter()
        f.allowedUnits = seconds > 3600 ? [.hour, .minute] : [.minute, .second]
        f.unitsStyle = .abbreviated
        return f.string(from: seconds) ?? ""
    }

    // MARK: notifications and storage

    func post(_ title: String, _ body: String) {
        guard settings.notifications else { return }
        let c = UNMutableNotificationContent()
        c.title = title
        c.body = body
        UNUserNotificationCenter.current().add(UNNotificationRequest(identifier: UUID().uuidString, content: c, trigger: nil))
    }

    // Secrets live only in the private secrets file, not in the lists. If it can't be written, the values from 0.6.1
    // files stay where they were and new ones are kept while the app runs; it is tried again on the next save.
    func persist() {
        var list = Secrets.stripped(items)
        if !syncSecrets() {
            var s = AppSettings()
            Secrets.fill(&list, &s, from: legacySecrets)
        }
        save(list, to: AppPaths.downloads)
    }

    // MARK: backup

    /// Settings, queues and the list as a backup file (passwords and cookies are left out).
    func exportBackup(version: String) throws -> Data {
        try Backup.export(settings: settings, queues: queues, downloads: items, app: version)
    }

    /// Adds the backup's queues and downloads that are not here yet; optionally takes its settings. Returns how many downloads were added.
    func importBackup(_ data: Data, settingsToo: Bool) throws -> Int {
        let file = try Backup.parse(data)
        for q in file.queues ?? [] where !q.isMain && !queues.contains(where: { $0.id == q.id }) {
            var q = q
            q.running = false
            queues.append(q)
        }
        var added = Backup.newDownloads(file, existing: items)
        for i in added.indices where added[i].queueID != nil && !queues.contains(where: { $0.id == added[i].queueID }) {
            added[i].queueID = nil
        }
        items.append(contentsOf: added)
        if settingsToo, var s = file.settings {
            // Passwords are not in backups; the virus scanner and torrents stay as set on this Mac.
            Backup.keepLocal(&s, from: settings)
            settings = s
        }
        persist()
        schedule()
        return added.count
    }

    private func saveSettings() {
        var s = Secrets.stripped(settings)
        if !syncSecrets() {
            var none: [DownloadRecord] = []
            Secrets.fill(&none, &s, from: legacySecrets)
        }
        save(s, to: AppPaths.settings)
    }

    /// Writes the current secrets to the private file when they changed. False when it can't be read or written.
    private func syncSecrets() -> Bool {
        var recovered = false
        if !vaultReadable, let saved = Self.vault.read() {  // try again quietly
            vaultReadable = true
            recovered = true
            stored = saved
            // Put the recovered values back where they are missing (the settings change saves itself afterwards).
            var list = items
            var s = settings
            Secrets.fill(&list, &s, from: saved)
            items = list
            if s.proxy.password != settings.proxy.password {
                let password = s.proxy.password
                Task { @MainActor [weak self] in self?.settings.proxy.password = password }
            }
        }
        guard vaultReadable else { return false }
        var all = Secrets.collect(items, settings)
        // The unreadable list's secrets stay recoverable; recovered ones are never replaced by values not yet filled in.
        if listDamaged || recovered { all = stored.merging(all) { _, new in new } }
        if all == stored { legacySecrets = [:]; return true }
        guard Self.vault.write(all) else { return false }
        stored = all
        legacySecrets = [:]  // migrated: the files are written without them from now on
        return true
    }

    private func save<T: Encodable>(_ value: T, to url: URL) {
        guard let data = try? JSONEncoder().encode(value) else { return }
        try? data.write(to: url, options: .atomic)
        try? FileManager.default.setAttributes([.posixPermissions: 0o600], ofItemAtPath: url.path)  // may hold passwords
    }

    private static func load<T: Decodable>(_ type: T.Type, from url: URL) -> T? { SavedFile.load(type, from: url) }
}

// The phone remote's commands (Options → Remote), the same as the buttons in the window.
extension DownloadManager: RemoteControl {
    func remoteDownloads() -> [DownloadRecord] { items.filter { $0.listing != true } }
    func remoteQueues() -> [DownloadQueue] { queues }

    func remoteAdd(_ urls: [URL], queue: String?, start: Bool) -> [UUID] {
        var o = AddOptions()
        o.start = start
        o.rememberFolder = false
        if let q = queue, !q.isEmpty { o.queueID = queues.first { $0.id == q || $0.name.caseInsensitiveCompare(q) == .orderedSame }?.id ?? DownloadQueue.mainID }
        return urls.compactMap { add(DownloadJob(url: $0.absoluteString), options: o) }
    }

    private func has(_ id: UUID) -> Bool { items.contains { $0.id == id && $0.listing != true } }
    func remotePause(_ id: UUID) -> Bool { guard has(id) else { return false }; pause(id); return true }
    func remoteResume(_ id: UUID) -> Bool { guard has(id) else { return false }; resume(id); return true }
    func remoteRemove(_ id: UUID) -> Bool { guard has(id) else { return false }; remove(id); return true }
    func remoteStartQueue(_ id: String) -> Bool { guard queues.contains(where: { $0.id == id }) else { return false }; startQueue(id); return true }
    func remoteStopQueue(_ id: String) -> Bool { guard queues.contains(where: { $0.id == id }) else { return false }; stopQueue(id); return true }
}

// MARK: the extension's "Convert with Nexonic"

/// Downloads into a temporary folder of the app's own, converts, and keeps only the result in the usual download folder.
/// The original is deleted once the result is saved; if converting fails, the original is moved there instead.
extension DownloadManager {
    private static var convertJobs = [UUID: UUID]()  // conversion job → download
    private static var convertWatched = false

    private static var convertRoot: URL { AppPaths.support.appendingPathComponent("Converting", isDirectory: true) }

    func addForConversion(_ j: DownloadJob) -> Bool {
        guard let format = DownloadJob.convertFormat(j.convert) else { return false }
        watchConversions()
        let folder = Self.convertRoot.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        var job = j
        job.convert = nil; job.fromBrowser = nil; job.start = true; job.folder = folder.path
        if format == "mp3", j.site == true || (URL(string: j.url).map(SiteVideo.isSupported) ?? false) { job.audioOnly = true }
        let siteFolder = URL(string: j.url).flatMap { HostProfiles.match(settings.hostProfiles, $0) }?.folder ?? ""
        let keep = siteFolder.isEmpty ? settings.folder : URL(fileURLWithPath: siteFolder, isDirectory: true)
        guard let id = add(job) else { return true }
        update(id) { $0.convertTo = format; $0.convertFolder = keep }
        return true
    }

    private func watchConversions() {
        guard !Self.convertWatched else { return }
        Self.convertWatched = true
        ConverterQueue.shared.onFinished = { [weak self] job in self?.conversionFinished(job) }
        // Downloads that finished while the app was closed, before they were converted.
        for rec in items where rec.convertTo != nil && rec.status == .finished { _ = convertFinished(rec) }
    }

    /// A finished download that is to be converted (true): its usual after-download steps wait for the result.
    func convertFinished(_ rec: DownloadRecord) -> Bool {
        guard let format = rec.convertTo else { return false }
        watchConversions()
        guard let source = rec.savedPath, FileManager.default.fileExists(atPath: source) else {
            update(rec.id) { $0.convertTo = nil }
            return false
        }
        if Self.convertJobs.values.contains(rec.id) { return true }
        let folder = rec.convertFolder ?? settings.folder
        let ext = URL(fileURLWithPath: source).pathExtension.lowercased()
        if ext == format || (ext == "jpeg" && format == "jpg") {
            if let moved = moveKeeping(source, to: folder) { converted(rec.id, source: source, output: moved) }
            return true
        }
        var o = ConvertOptions()
        o.format = format
        o.folder = folder.path
        let job = ConverterQueue.shared.add([source], .convert, o)
        Self.convertJobs[job.id] = rec.id
        return true
    }

    private func conversionFinished(_ job: ConverterJob) {
        guard let id = Self.convertJobs.removeValue(forKey: job.id), let rec = items.first(where: { $0.id == id }) else { return }
        let source = job.inputs[0]
        if job.state == .done, let output = job.output { converted(id, source: source, output: output); return }
        // Not converted: the original is kept in the download folder instead.
        let kept = moveKeeping(source, to: rec.convertFolder ?? settings.folder)
        cleanConvertFolder(source)
        update(id) { r in
            if let kept { r.savedPath = kept; r.folder = URL(fileURLWithPath: kept).deletingLastPathComponent(); r.fileName = URL(fileURLWithPath: kept).lastPathComponent }
            r.convertTo = nil
        }
        post("Not converted", "\(rec.fileName): \(job.error ?? "cancelled"). The original was saved instead.")
    }

    private func converted(_ id: UUID, source: String, output: String) {
        if source != output { cleanConvertFolder(source) }
        update(id) { r in
            r.savedPath = output
            r.folder = URL(fileURLWithPath: output).deletingLastPathComponent()
            r.fileName = URL(fileURLWithPath: output).lastPathComponent
            r.convertTo = nil
        }
        if let rec = items.first(where: { $0.id == id }) { finished(rec) }
    }

    private func moveKeeping(_ file: String, to folder: URL) -> String? {
        guard FileManager.default.fileExists(atPath: file) else { return nil }
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let target = FileNames.unique(URL(fileURLWithPath: file).lastPathComponent, in: folder)
        return (try? FileManager.default.moveItem(at: URL(fileURLWithPath: file), to: target)) != nil ? target.path : nil
    }

    /// Deletes the temporary folder (and the original in it); never anything outside the app's own Converting folder.
    private func cleanConvertFolder(_ file: String) {
        let folder = URL(fileURLWithPath: file).deletingLastPathComponent().standardizedFileURL
        guard folder.deletingLastPathComponent().path == Self.convertRoot.standardizedFileURL.path else { return }
        try? FileManager.default.removeItem(at: folder)
    }
}
