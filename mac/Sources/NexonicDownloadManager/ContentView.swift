import AppKit
import NexonicCore
import NexonicTorrent
import SwiftUI
import UniformTypeIdentifiers

enum SidebarFilter: Hashable {
    case all, active, unfinished, finished, category(FileCategory), queue(String)
    case unfinishedIn(FileCategory), finishedIn(FileCategory)  // a type inside Unfinished or Finished
    case converter  // Tools → Converter (not a list of downloads)

    @MainActor func title(_ m: DownloadManager) -> String {
        switch self {
        case .all: return "All Downloads"
        case .active: return "In Progress"
        case .unfinished: return "Unfinished"
        case .finished: return "Finished"
        case .category(let c): return c.label
        case .unfinishedIn(let c): return "Unfinished · \(c.label)"
        case .finishedIn(let c): return "Finished · \(c.label)"
        case .queue(let id): return m.queueName(id)
        case .converter: return "Converter"
        }
    }

    func matches(_ r: DownloadRecord) -> Bool {
        switch self {
        case .all: return true
        case .active: return r.status.isActive || r.status == .queued
        case .unfinished: return r.status != .finished
        case .finished: return r.status == .finished
        case .category(let c): return r.category == c
        case .unfinishedIn(let c): return r.status != .finished && r.category == c
        case .finishedIn(let c): return r.status == .finished && r.category == c
        case .queue(let id): return r.queue == id
        case .converter: return false
        }
    }
}

extension FileCategory {
    /// Name in the sidebar: files of no particular type are "General".
    var label: String { self == .other ? "General" : rawValue }
}

enum Sheet: Identifiable {
    case add(AddRequest), batch, feeds, scheduler(String), grabber, linkGrabber, diagnostics(String), properties(UUID), refresh(UUID), torrent(String), torrentSettings(UUID)

    var id: String {
        switch self {
        case .add(let r): return "add-\(r.id)"
        case .batch: return "batch"
        case .feeds: return "feeds"
        case .scheduler: return "scheduler"
        case .grabber: return "grabber"
        case .linkGrabber: return "link-grabber"
        case .diagnostics: return "diagnostics"
        case .properties(let id): return "properties-\(id)"
        case .refresh(let id): return "refresh-\(id)"
        case .torrent: return "torrent"
        case .torrentSettings(let id): return "torrent-settings-\(id)"
        }
    }
}

let brand = Color(red: 0.0, green: 0.56, blue: 0.62)

struct ContentView: View {
    @AppStorage(AppFont.nameKey) private var appFont = ""
    @AppStorage(AppFont.sizeKey) private var appFontSize = 0.0
    // Read here so the list is drawn again when the units or the date style change in Settings.
    @AppStorage(Units.sizeKey) private var sizeUnits = "binary"
    @AppStorage(Units.speedKey) private var speedUnits = "bytes"
    @AppStorage(Units.dateKey) private var dateStyle = "absolute"
    /// Height of the details under the list; the bar above it drags up and down.
    @AppStorage("detailPaneHeight") private var detailHeight = 210.0
    @Environment(\.openWindow) private var openWindow
    @EnvironmentObject var manager: DownloadManager
    @ObservedObject private var converter = ConverterQueue.shared
    @State private var filter: SidebarFilter = .all
    @State private var selection = Set<UUID>()
    @State private var sheet: Sheet?
    @State private var search = ""
    @State private var openAll = true
    @State private var openUnfinished = false
    @State private var openFinished = false
    @AppStorage("showToolbar") private var showToolbar = true

    private func row(_ f: SidebarFilter) -> some View {
        Label(f.title(manager), systemImage: icon(f)).badge(count(f)).tag(f)
            // Drag downloads from the list onto a queue to move them there.
            .dropDestination(for: String.self) { items, _ in
                guard case .queue(let id) = f else { return false }
                let ids = Set(items.flatMap { $0.split(separator: ",") }.compactMap { UUID(uuidString: String($0)) })
                guard !ids.isEmpty else { return false }
                moveTo(ids, id)
                return true
            }
    }

    private func categoryRows(_ make: @escaping (FileCategory) -> SidebarFilter) -> some View {
        ForEach(FileCategory.allCases, id: \.self) { c in
            Label(c.label, systemImage: c.symbol).badge(count(make(c))).tag(make(c))
        }
    }

    private var shown: [DownloadRecord] {
        let q = search.trimmingCharacters(in: .whitespaces).lowercased()
        return Array(manager.items.filter { filter.matches($0) && (q.isEmpty || $0.fileName.lowercased().contains(q)
            || $0.url.absoluteString.lowercased().contains(q)) }.reversed())
    }

    private func count(_ f: SidebarFilter) -> Int { manager.items.filter(f.matches).count }
    private var currentQueue: String {
        if case .queue(let id) = filter { return id }
        return DownloadQueue.mainID
    }

    var body: some View {
        NavigationSplitView {
            List(selection: $filter) {
                // Each list opens into the file types it holds (sorted automatically by file type).
                Section("Downloads") {
                    DisclosureGroup(isExpanded: $openAll) {
                        categoryRows(SidebarFilter.category)
                    } label: { row(.all) }
                    row(.active)
                    DisclosureGroup(isExpanded: $openUnfinished) {
                        categoryRows(SidebarFilter.unfinishedIn)
                    } label: { row(.unfinished) }
                    DisclosureGroup(isExpanded: $openFinished) {
                        categoryRows(SidebarFilter.finishedIn)
                    } label: { row(.finished) }
                }
                Section("Queues") {
                    ForEach(manager.queues) { q in
                        Label(q.name, systemImage: q.running ? "play.circle.fill" : "pause.circle")
                            .badge(count(.queue(q.id))).tag(SidebarFilter.queue(q.id))
                    }
                }
                Section("Tools") {
                    Label("Converter", systemImage: "arrow.triangle.2.circlepath").badge(converter.working).tag(SidebarFilter.converter)
                }
            }
            .navigationSplitViewColumnWidth(min: 180, ideal: 200)
        } detail: {
            VStack(spacing: 0) {
              if filter == .converter {
                ConverterView()
              } else {
                if showToolbar {
                    MainToolbar(hasSelection: !selection.isEmpty, hasItems: !shown.isEmpty, allSelected: allSelected,
                                queueName: manager.queueName(currentQueue), perform: perform)
                    Divider()
                }
                if shown.isEmpty { emptyState } else { table }
                if selection.count == 1, let id = selection.first, let item = manager.items.first(where: { $0.id == id }) {
                    PaneSplitter(height: $detailHeight)
                    Group {
                        if item.torrent != nil {
                            TorrentDetailPane(item: item)
                        } else {
                            DetailPane(item: item, bps: manager.speeds[id] ?? 0, eta: manager.eta(item), queue: manager.queueName(item.queue))
                        }
                    }
                    .frame(height: PaneSplitter.clamp(detailHeight), alignment: .top)
                    .clipped()
                }
                Divider()
                StatusBar()
              }
            }
            .searchable(text: $search, placement: .toolbar, prompt: "Search downloads")
            .navigationTitle(filter.title(manager))
        }
        .tint(manager.accent)
        .background(manager.schemeBackground ?? Color.clear)
        .modifier(AppFont(name: appFont, size: appFontSize))
        .sheet(item: $sheet) { s in sheetView(s).environmentObject(manager) }
        .onChange(of: manager.addRequest?.id) { _ in
            if let r = manager.addRequest { sheet = .add(r) }
        }
        .onReceive(MainActions.shared.$pending) { action in
            guard let action else { return }
            MainActions.shared.pending = nil
            perform(action)
        }
        .onOpenURL { url in if !TorrentInbox.shared.accept(url) { manager.collectInbox() } }
        .onReceive(TorrentInbox.shared.$source) { source in
            // .torrent files from Finder, magnet links and torrents pasted in Add URL open the Torrents window.
            guard let source else { return }
            // After the current change finishes (and any Add sheet has closed), so the new sheet always appears.
            DispatchQueue.main.asyncAfter(deadline: .now() + 0.3) {
                TorrentInbox.shared.source = nil
                DownloadManager.showMainWindow?()
                sheet = .torrent(source)
            }
        }
        .onAppear {
            AppDelegate.closeMainWindowIfLaunchedForLink()
            let open = openWindow
            DownloadManager.showMainWindow = {
                open(id: "main")
                NSApp.activate(ignoringOtherApps: true)
            }
        }
        .onAppear {
            Demo.start(manager) { name in
                switch name {
                case "add": sheet = .add(AddRequest(links: "https://example.com/files/course-lecture-09-1080p.mp4"))
                case "scheduler": sheet = .scheduler(Demo.nightQueueID)
                case "batch": sheet = .batch
                case "info": DownloadInfoWindow.show(Demo.infoJob, manager: manager)
                case "profile": MediaWindows.showPlaylist(Demo.profileURL)
                case "converter":
                    ConverterQueue.shared.incoming = Demo.converterFiles()
                    filter = .converter
                case "progress":
                    if let r = manager.items.first(where: { $0.fileName == Demo.liveName }) { ProgressWindow.show(r.id, manager: manager) }
                default: break
                }
            }
        }
        .onDrop(of: [.fileURL, .url, .plainText], isTargeted: nil) { providers in
            // A dropped .torrent file (or magnet link) opens Add Torrent; other links open Add Download.
            for p in providers {
                _ = p.loadObject(ofClass: URL.self) { url, _ in
                    // A file other than a .torrent is not a download link (for example a row dragged within the window).
                    guard let url, !url.isFileURL || url.pathExtension.lowercased() == "torrent" else { return }
                    Task { @MainActor in
                        if !TorrentInbox.shared.accept(url) { manager.addRequest = AddRequest(links: url.absoluteString) }
                    }
                }
            }
            return true
        }
    }

    @ViewBuilder private var table: some View {
        if #available(macOS 14.0, *) {
            DownloadTable(rows: shown, selection: $selection, menu: { rowMenu($0) }, primary: primaryAction)
        } else {
            legacyTable
        }
    }

    /// A finished download opens its file; any other shows its progress window.
    private func primaryAction(_ ids: Set<UUID>) {
        guard let id = ids.first else { return }
        // A Profile Batch search: its window, with the count so far or what was found (Download Now, Add to Queue, Stop).
        if let r = manager.items.first(where: { $0.id == id }), r.listing == true { MediaWindows.showPlaylist(r.url.absoluteString); return }
        if manager.items.first(where: { $0.id == id })?.status == .finished { manager.open(id) }
        else { ProgressWindow.show(id, manager: manager) }
    }

    private var legacyTable: some View {
        Table(shown, selection: $selection) {
            TableColumn("Name") { r in
                HStack(spacing: 6) {
                    Image(nsImage: FileIcon.image(for: r.fileName)).resizable().frame(width: 16, height: 16)
                    Text(r.fileName).lineLimit(1).truncationMode(.middle)
                }
            }
            TableColumn("Size") { r in Text(r.size.map(bytes) ?? "–") }.width(min: 40, ideal: 80, max: 320)
            TableColumn("Progress") { r in ProgressView(value: r.status == .finished ? 1 : r.progress).progressViewStyle(.linear).tint(r.status == .finished ? .green : brand) }.width(min: 55, ideal: 110, max: 440)
            TableColumn("Speed") { r in Text(r.status.isActive ? speed(manager.speeds[r.id] ?? 0) : "") }.width(min: 45, ideal: 90, max: 360)
            TableColumn("Time Left") { r in Text(r.status.isActive ? manager.eta(r) : "") }.width(min: 40, ideal: 70, max: 280)
            TableColumn("Seeds / Peers") { r in
                Text(r.torrent?.metadata.map { r.status.isActive ? "\($0.seedsText) / \($0.peersText)" : "" } ?? "")
                    .foregroundStyle(.secondary).monospacedDigit()
            }.width(min: 55, ideal: 110, max: 440)
            TableColumn("Status") { r in
                HStack(spacing: 5) {
                    Circle().fill(statusColor(r)).frame(width: 7, height: 7)
                    Text(statusText(r)).foregroundStyle(r.status == .failed && !r.isCanceled ? .red : .primary)
                }
            }.width(min: 60, ideal: 120, max: 480)
            TableColumn("Queue") { r in Text(manager.queueName(r.queue)).foregroundStyle(.secondary) }.width(min: 45, ideal: 90, max: 360)
            TableColumn("Added") { r in Text(Units.date(r.added)).foregroundStyle(.secondary) }.width(min: 45, ideal: 90, max: 360)
        }
        .contextMenu(forSelectionType: UUID.self) { ids in
            rowMenu(ids)
        } primaryAction: { ids in
            // A finished download opens its file; any other shows its progress window.
            guard let id = ids.first else { return }
            if manager.items.first(where: { $0.id == id })?.status == .finished { manager.open(id) }
            else { ProgressWindow.show(id, manager: manager) }
        }
    }

    private var emptyState: some View {
        VStack(spacing: 12) {
            Image(systemName: "arrow.down.circle").font(.system(size: 52, weight: .light)).foregroundStyle(brand)
            Text(search.isEmpty ? "No downloads here yet" : "Nothing matches “\(search)”").font(.title3.weight(.semibold))
            Text("Click Add URL, paste a link, drop one on this window, or download from your browser with the extension.")
                .foregroundStyle(.secondary).multilineTextAlignment(.center).frame(maxWidth: 380)
            Button { sheet = .add(AddRequest(links: clipboardLink(), queueID: currentQueue)) } label: {
                Label("Add URL", systemImage: "plus")
            }
            .buttonStyle(.borderedProminent).controlSize(.large)
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity)
        .padding(40)
    }

    /// Tasks → Import Download List: a list saved by another download manager; its downloads wait in the current queue.
    private func importList() {
        let panel = NSOpenPanel()
        panel.title = "Import Download List"
        panel.allowsMultipleSelection = false
        panel.canChooseDirectories = false
        guard panel.runModal() == .OK, let url = panel.url else { return }
        let size = (try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize) ?? 0
        guard size <= DownloadLists.maxBytes, let data = try? Data(contentsOf: url) else { return }
        let text = String(decoding: data, as: UTF8.self)
        let result = manager.addImported(text, queueID: currentQueue)
        let alert = NSAlert()
        alert.messageText = "Import Download List"
        alert.informativeText = Self.importMessage(added: result.added, skipped: result.skipped)
        alert.runModal()
    }

    static func importMessage(added: Int, skipped: Int) -> String {
        if added == 0 && skipped == 0 { return "No downloads were found in this file." }
        var text = "\(added) download\(added == 1 ? "" : "s") added to the queue (not started)."
        if skipped > 0 { text += " \(skipped) skipped: already in your list or not a web link." }
        return text
    }

    /// Runs a toolbar or menu command on the current list and selection.
    private func perform(_ action: MainAction) {
        let one = selection.count == 1 ? selection.first : nil
        switch action {
        case .addURL: sheet = .add(AddRequest(links: clipboardLink(), queueID: currentQueue))
        case .addTorrent: sheet = .torrent(TorrentSource.isTorrent(clipboardLink()) ? clipboardLink() : "")
        case .batch: sheet = .batch
        case .feeds: sheet = .feeds
        case .grabber: sheet = .grabber
        case .linkGrabber: sheet = .linkGrabber
        case .importList: importList()
        case .diagnostics: sheet = .diagnostics(selection.count == 1 ? manager.items.first { $0.id == selection.first }?.url.absoluteString ?? "" : "")
        case .scheduler: sheet = .scheduler(currentQueue)
        case .resume: selection.forEach(manager.resume)
        case .stop: selection.forEach(manager.pause)
        case .stopAll: manager.pauseAll()
        case .resumeAll: manager.resumeAll()
        case .delete: confirmDelete(selection)
        case .deleteCompleted: confirmClearFinished()
        case .selectAll: toggleSelectAll()
        case .startQueue: manager.startQueue(currentQueue)
        case .stopQueue: manager.stopQueue(currentQueue)
        case .open: if let one { manager.open(one) }
        case .showInFinder: if let one { manager.reveal(one) }
        case .properties:
            if let one { sheet = manager.items.first(where: { $0.id == one })?.torrent != nil ? .torrentSettings(one) : .properties(one) }
        case .converter: filter = .converter
        }
    }

    @ViewBuilder private func sheetView(_ s: Sheet) -> some View {
        switch s {
        case .add(let r): AddSheet(request: r, onClose: closeAdd)
        case .batch: BatchSheet(queueID: currentQueue)
        case .feeds: FeedsSheet()
        case .scheduler(let q): SchedulerSheet(selected: q)
        case .grabber: GrabberSheet(queueID: currentQueue)
        case .linkGrabber: LinkGrabberSheet(queueID: currentQueue)
        case .diagnostics(let link): DiagnosticsSheet(link: link)
        case .properties(let id): PropertiesSheet(id: id)
        case .refresh(let id): RefreshSheet(id: id)
        case .torrent(let source): TorrentSheet(queueID: currentQueue, initialSource: source)
        case .torrentSettings(let id): TorrentSettingsSheet(id: id)
        }
    }

    private func closeAdd() {
        manager.addRequest = nil
        sheet = nil
    }

    /// Keep in Sync: how often to check finished files for a new version on the server.
    @ViewBuilder private func syncMenu(_ ids: Set<UUID>) -> some View {
        let syncable: [DownloadRecord] = manager.items.filter { ids.contains($0.id) && DownloadSync.canSync($0) }
        if !syncable.isEmpty {
            let current: Int? = syncable.count == 1 ? syncable[0].syncHours : nil
            let chosen: Set<UUID> = Set(syncable.map(\.id))
            let anySynced: Bool = syncable.contains { ($0.syncHours ?? 0) > 0 }
            Menu("Keep in Sync") {
                Button(current == nil ? "✓ Off" : "Off") { manager.setSync(chosen, hours: nil) }
                ForEach(DownloadSync.choices, id: \.self) { (h: Int) in
                    Button(syncLabel(h, current: current)) { manager.setSync(chosen, hours: h) }
                }
                Divider()
                Button("Check for Changes Now") { manager.checkSyncNow(chosen) }.disabled(!anySynced)
            }
        }
    }

    private func syncLabel(_ hours: Int, current: Int?) -> String {
        (current == hours ? "✓ " : "") + DownloadSync.describe(hours)
    }

    /// Convert: the formats the selected finished files can become, and More Options in the Converter.
    @ViewBuilder private func convertMenu(_ ids: Set<UUID>) -> some View {
        let paths: [String] = manager.items.filter { ids.contains($0.id) && $0.status == .finished }.compactMap(\.savedPath)
            .filter { FileManager.default.fileExists(atPath: $0) }
        let targets: [ConvertTarget] = convertTargets(paths)
        if !targets.isEmpty {
            Menu("Convert") {
                ForEach(targets, id: \.self) { (t: ConvertTarget) in
                    Button(t.label) {
                        var o = ConvertOptions()
                        o.format = t.format
                        for p in paths { converter.add([p], .convert, o) }
                        filter = .converter
                    }
                }
                Divider()
                Button("More Options (Open in Converter)…") {
                    converter.incoming = paths
                    filter = .converter
                }
            }
        }
    }

    /// With several files selected: the formats every one of them can become.
    private func convertTargets(_ paths: [String]) -> [ConvertTarget] {
        guard let first = paths.first else { return [] }
        let shared: Set<String> = paths.map { Set(Converter.targets(for: $0).map(\.format)) }.reduce(Set(Converter.targets(for: first).map(\.format))) { $0.intersection($1) }
        return Converter.targets(for: first).filter { shared.contains($0.format) }
    }

    @ViewBuilder private func rowMenu(_ ids: Set<UUID>) -> some View {
        if ids.count == 1, let id = ids.first {
            Button("Open") { manager.open(id) }
            Button("Show in Finder") { manager.reveal(id) }
            Button("Quick Look") { manager.quickLook(id) }.keyboardShortcut("y", modifiers: .command)
            if let r = manager.items.first(where: { $0.id == id }) {
                if PartialPlay.ready(r) { Button("Play While Downloading") { manager.playPartial(id) } }
            }
            convertMenu(ids)
            Button("Show Progress") { ProgressWindow.show(id, manager: manager) }
            Button("Check Server…") { sheet = .diagnostics(manager.items.first { $0.id == id }?.url.absoluteString ?? "") }
            Divider()
        }
        if ids.count > 1 { convertMenu(ids) }
        Button("Resume") { ids.forEach(manager.resume) }
        Button("Stop") { ids.forEach(manager.pause) }
        syncMenu(ids)
        if ids.count == 1, let id = ids.first {
            if manager.items.first(where: { $0.id == id })?.torrent != nil {
                Button("Torrent Settings…") { sheet = .torrentSettings(id) }
                Button("Update Tracker") { manager.reannounce(id) }
            } else {
                Button("Refresh Link…") { sheet = .refresh(id) }
                Button("Properties…") { sheet = .properties(id) }
            }
            Button("Copy Problem Report") {
                if let r = manager.items.first(where: { $0.id == id }) {
                    let version = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "dev"
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(ProblemReport.text(r, appVersion: version), forType: .string)
                }
            }
            Button("Copy Link") {
                if let u = manager.items.first(where: { $0.id == id })?.url {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(u.absoluteString, forType: .string)
                }
            }
            Button("Copy as cURL") {
                if let r = manager.items.first(where: { $0.id == id }) {
                    NSPasteboard.general.clearContents()
                    NSPasteboard.general.setString(CurlCommand.command(for: r), forType: .string)
                }
            }
        }
        Button(ids.count == 1 ? "Show QR Code…" : "Show QR Code for \(ids.count) Downloads…") {
            QrWindow.show(manager.items.filter { ids.contains($0.id) }.map(\.url))
        }
        Menu("Move to Queue") {
            ForEach(manager.queues) { q in
                Button(q.name) { moveTo(ids, q.id) }
            }
        }
        Divider()
        Button("Delete…") { confirmDelete(ids) }
        Button("Delete and Move File to Trash…") { confirmDelete(ids, deleteFile: true) }
    }

    private var allSelected: Bool { !shown.isEmpty && selection.isSuperset(of: shown.map(\.id)) }

    private func toggleSelectAll() {
        selection = allSelected ? [] : Set(shown.map(\.id))
    }

    /// Asks before anything is removed. Files stay on the Mac unless the user ticks the box (or chose the Trash item).
    private func confirmDelete(_ ids: Set<UUID>, deleteFile: Bool = false) {
        guard !ids.isEmpty else { return }
        let n = ids.count
        let what = n == 1 ? "this download" : "these \(n) downloads"
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = deleteFile ? "Delete \(what) and move the \(n == 1 ? "file" : "files") to the Trash?"
                                       : "Remove \(what) from the list?"
        alert.informativeText = deleteFile ? "You can still restore the files from the Trash."
                                           : "The downloaded files stay on your Mac."
        alert.addButton(withTitle: deleteFile ? "Move to Trash" : "Remove")
        alert.addButton(withTitle: "Cancel")
        if !deleteFile {
            alert.showsSuppressionButton = true
            alert.suppressionButton?.title = "Also move the downloaded files to the Trash"
        }
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        let trash = deleteFile || alert.suppressionButton?.state == .on
        ids.forEach { manager.remove($0, deleteFile: trash) }
        selection.subtract(ids)
    }

    private func confirmClearFinished() {
        let ids = manager.items.filter { $0.status == .finished }.map(\.id)  // only the ones counted in the question
        let n = ids.count
        guard n > 0 else { return }
        let alert = NSAlert()
        alert.messageText = "Remove \(n) completed \(n == 1 ? "download" : "downloads") from the list?"
        alert.informativeText = "The downloaded files stay on your Mac."
        alert.addButton(withTitle: "Remove")
        alert.addButton(withTitle: "Cancel")
        guard alert.runModal() == .alertFirstButtonReturn else { return }
        ids.forEach { manager.remove($0) }
        selection.subtract(ids)
    }

    private func moveTo(_ ids: Set<UUID>, _ queue: String) {
        for id in ids {
            guard let r = manager.items.first(where: { $0.id == id }) else { continue }
            manager.setDetails(id, username: r.username ?? "", password: r.password ?? "", checksum: r.checksum ?? "",
                               speedLimitKBps: r.speedLimitKBps ?? 0, queueID: queue)
        }
    }

    private func icon(_ f: SidebarFilter) -> String {
        switch f {
        case .all: return "tray.full"
        case .active: return "arrow.down.circle"
        case .unfinished: return "clock"
        case .finished: return "checkmark.circle"
        case .category(let c), .unfinishedIn(let c), .finishedIn(let c): return c.symbol
        case .queue: return "list.bullet"
        case .converter: return "arrow.triangle.2.circlepath"
        }
    }
}

func statusColor(_ r: DownloadRecord) -> Color {
    switch r.status {
    case .downloading, .probing, .seeding: return brand
    case .queued: return .orange
    case .paused: return .gray
    case .finished: return r.checksumResult?.contains("not") == true ? .red : .green
    case .failed: return AutoRetry.waiting(r) ? .orange : .red
    }
}

/// The system's own icon for each file type, cached by extension.
@MainActor enum FileIcon {
    private static var cache: [String: NSImage] = [:]

    static func image(for name: String) -> NSImage {
        let ext = (name as NSString).pathExtension.lowercased()
        if let i = cache[ext] { return i }
        let icon = NSWorkspace.shared.icon(for: UTType(filenameExtension: ext) ?? .data)
        cache[ext] = icon
        return icon
    }
}

/// Totals along the bottom of the window.
struct StatusBar: View {
    @EnvironmentObject var manager: DownloadManager

    var body: some View {
        let active = manager.items.filter { $0.status.isActive }.count
        let queued = manager.items.filter { $0.status == .queued }.count
        let total = manager.speeds.values.reduce(0, +)
        HStack(spacing: 14) {
            Label("\(active) downloading", systemImage: "arrow.down.circle")
            Label("\(queued) queued", systemImage: "clock")
            if total > 0 { Label(speed(total), systemImage: "speedometer") }
            Spacer()
            if manager.settings.speedLimitKBps > 0 { Label("Limit \(manager.settings.speedLimitKBps) KB/s", systemImage: "tortoise") }
            Text("\(manager.queues.filter(\.running).count) of \(manager.queues.count) queues running")
        }
        .labelStyle(.titleAndIcon)
        .font(.caption)
        .foregroundStyle(.secondary)
        .padding(.horizontal, 12)
        .padding(.vertical, 5)
        .background(.bar)
    }
}

@MainActor func clipboardLink() -> String {
    guard let s = NSPasteboard.general.string(forType: .string)?.trimmingCharacters(in: .whitespacesAndNewlines),
          DownloadJob(url: s).validURL != nil else { return "" }
    return s
}

func bytes(_ n: Int64) -> String { Units.size(n) }
func speed(_ bps: Double) -> String { bps > 0 ? Units.speed(bps) : "" }

/// Video sites and streams take a few seconds to look up the best quality before the first byte arrives.
func isPreparingVideo(_ r: DownloadRecord) -> Bool {
    r.status.isActive && (r.siteVideo == true || r.isStream == true) && r.received == 0
}

func statusText(_ r: DownloadRecord) -> String {
    if r.listing == true {  // a Profile Batch search
        switch r.status {
        case .probing, .downloading:
            if let posts = r.streamTotal, posts > 0, posts != r.streamDone {
                return String(format: String(localized: "Searching: %d posts, %d files"), posts, r.streamDone ?? 0)
            }
            return String(format: String(localized: "Searching: %d found"), r.streamDone ?? 0)
        case .finished:
            if let posts = r.streamTotal, posts > 0, posts != r.streamDone {
                return String(format: String(localized: "%d posts, %d files · double-click"), posts, r.streamDone ?? 0)
            }
            return String(format: String(localized: "%d found · double-click"), r.streamDone ?? 0)
        case .failed: return r.isCanceled ? "Canceled" : "Error"
        default: return "Stopped"
        }
    }
    if isPreparingVideo(r) { return "Preparing video…" }
    switch r.status {
    case .seeding: return "Seeding"
    case .queued: return "Queued"
    case .probing: return "Connecting…"
    case .downloading: return r.gallery == true ? "\(r.streamDone ?? 0) files" : "\(Int(r.progress * 100))%"
    case .paused: return r.awaitingRefresh == true ? "Waiting for link" : "Stopped"
    case .finished:
        if r.checksumResult?.contains("not") == true { return "Checksum failed" }
        return MissingFiles.isMissing(r) ? "File missing" : "Complete"
    case .failed: return AutoRetry.waiting(r) ? AutoRetry.countdown(r) : r.isCanceled ? "Canceled" : "Error"
    }
}

struct DetailPane: View {
    let item: DownloadRecord
    let bps: Double
    let eta: String
    let queue: String

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            Text(item.fileName).font(.headline).lineLimit(1)
            Text(item.url.absoluteString).font(.caption).foregroundStyle(.secondary).lineLimit(1).textSelection(.enabled)
            if item.isStream == true || item.siteVideo == true {
                ProgressView(value: item.status == .finished ? 1 : item.progress).tint(brand)
            } else {
                SegmentBar(segments: item.segments, size: item.size).frame(height: 14)
            }
            HStack(spacing: 16) {
                Text(item.isStream == true && item.status != .finished ? "\(bytes(item.received)) so far (streamed video, best quality)"
                 : "\(bytes(item.received)) of \(item.size.map(bytes) ?? "unknown size")")
                if item.status.isActive {
                    Text(speed(bps))
                    if !eta.isEmpty { Text("\(eta) left") }
                    if item.siteVideo == true {
                    Text("Video site · " + SiteVideo.choiceText(audioOnly: item.audioOnly, maxHeight: item.maxHeight))
                } else if item.isStream == true {
                    Text("Video pieces: \(item.streamDone ?? 0) of \(item.streamTotal ?? 0)")
                } else {
                    Text("Connections: \(item.segments.filter { !$0.isComplete }.count)")
                }
                }
                Text(item.acceptsRanges || item.status == .queued ? "Resume: yes" : "Resume: no")
                Text("Queue: \(queue)")
                if let l = item.speedLimitKBps { Text("Limit: \(l) KB/s") }
            }
            .font(.caption)
            if let c = item.checksumResult { Text(c).font(.caption).foregroundStyle(c.contains("not") ? .red : .green) }
            if let e = item.error { Text(e).font(.caption).foregroundStyle(.red).lineLimit(2) }
        }
        .padding(12)
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

/// One bar for the whole file; each range shows how much of it has arrived.
struct SegmentBar: View {
    let segments: [Segment]
    let size: Int64?

    var body: some View {
        Canvas { ctx, sz in
            ctx.fill(Path(roundedRect: CGRect(origin: .zero, size: sz), cornerRadius: 3), with: .color(.secondary.opacity(0.2)))
            guard let size, size > 0 else { return }
            for s in segments {
                let x = sz.width * CGFloat(s.start) / CGFloat(size)
                let w = sz.width * CGFloat(s.written) / CGFloat(size)
                ctx.fill(Path(CGRect(x: x, y: 0, width: max(w, 0.5), height: sz.height)),
                         with: .color(s.isComplete ? .green : brand))
            }
        }
    }
}

/// The download list on macOS 14 and later: right-click a column title to show or hide columns (Finished, Folder and
/// Can Resume start hidden); the choice is remembered. Columns are built in small pieces so the compiler checks them quickly.
@available(macOS 14.0, *)
struct DownloadTable<MenuContent: View>: View {
    @EnvironmentObject var manager: DownloadManager
    let rows: [DownloadRecord]
    @Binding var selection: Set<UUID>
    let menu: (Set<UUID>) -> MenuContent
    let primary: (Set<UUID>) -> Void
    @SceneStorage("downloadColumns") private var columns = TableColumnCustomization<DownloadRecord>()

    var body: some View {
        Table(of: DownloadRecord.self, selection: $selection, columnCustomization: $columns) {
            mainColumns
            moreColumns
        } rows: {
            ForEach(rows) { (r: DownloadRecord) in
                // Dragging a selected row takes the whole selection (drop it on a queue in the sidebar).
                TableRow(r).itemProvider { dragItem(r) }
            }
        }
        .contextMenu(forSelectionType: UUID.self) { ids in menu(ids) } primaryAction: { ids in primary(ids) }
    }

    /// A finished download drags as its file (drop it in Finder or another app to move or copy it); the download ids
    /// come along as text for dropping rows on a queue in the sidebar.
    private func dragItem(_ r: DownloadRecord) -> NSItemProvider {
        let ids: Set<UUID> = selection.contains(r.id) ? selection : [r.id]
        let text: String = ids.map(\.uuidString).joined(separator: ",")
        if r.status == .finished, let path = r.savedPath, FileManager.default.fileExists(atPath: path),
           let provider = NSItemProvider(contentsOf: URL(fileURLWithPath: path)) {
            provider.suggestedName = URL(fileURLWithPath: path).lastPathComponent
            provider.registerObject(text as NSString, visibility: .ownProcess)
            return provider
        }
        return NSItemProvider(object: text as NSString)
    }

    @TableColumnBuilder<DownloadRecord, Never>
    private var mainColumns: some TableColumnContent<DownloadRecord, Never> {
        TableColumn("Name") { (r: DownloadRecord) in NameCell(record: r) }.width(min: 120, ideal: 320).customizationID("name")
        TableColumn("Size") { (r: DownloadRecord) in Text(r.size.map(bytes) ?? "–") }.width(min: 40, ideal: 80, max: 320).customizationID("size")
        TableColumn("Progress") { (r: DownloadRecord) in ProgressCell(record: r) }.width(min: 55, ideal: 110, max: 440).customizationID("progress")
        TableColumn("Speed") { (r: DownloadRecord) in SpeedCell(record: r) }.width(min: 45, ideal: 90, max: 360).customizationID("speed")
        TableColumn("Time Left") { (r: DownloadRecord) in TimeLeftCell(record: r) }.width(min: 40, ideal: 70, max: 280).customizationID("left")
        TableColumn("Seeds / Peers") { (r: DownloadRecord) in PeersCell(record: r) }.width(min: 55, ideal: 110, max: 440).customizationID("peers")
    }

    @TableColumnBuilder<DownloadRecord, Never>
    private var moreColumns: some TableColumnContent<DownloadRecord, Never> {
        TableColumn("Status") { (r: DownloadRecord) in StatusCell(record: r) }.width(min: 60, ideal: 120, max: 480).customizationID("status")
        TableColumn("Queue") { (r: DownloadRecord) in QueueCell(record: r) }.width(min: 45, ideal: 90, max: 360).customizationID("queue")
        TableColumn("Added") { (r: DownloadRecord) in DateCell(date: r.added) }.width(min: 45, ideal: 90, max: 360).customizationID("added")
        TableColumn("Finished") { (r: DownloadRecord) in DateCell(date: r.finished) }.width(min: 45, ideal: 90, max: 360).customizationID("finished").defaultVisibility(.hidden)
        TableColumn("Share Ratio") { (r: DownloadRecord) in
            Text(r.torrent?.metadata.map { String(format: "%.2f", $0.ratio) } ?? "").foregroundStyle(.secondary).monospacedDigit()
        }.width(min: 40, ideal: 80, max: 320).customizationID("ratio").defaultVisibility(.hidden)
        TableColumn("Uploaded") { (r: DownloadRecord) in
            Text(r.torrent?.metadata.map { $0.uploaded > 0 ? bytes($0.uploaded) : "" } ?? "").foregroundStyle(.secondary)
        }.width(min: 40, ideal: 80, max: 320).customizationID("uploaded").defaultVisibility(.hidden)
        TableColumn("Folder") { (r: DownloadRecord) in FolderCell(record: r) }.width(min: 80, ideal: 160, max: 640).customizationID("folder").defaultVisibility(.hidden)
        TableColumn("Can Resume") { (r: DownloadRecord) in Text(ListColumns.resume(r)).foregroundStyle(.secondary) }.width(min: 40, ideal: 80, max: 320).customizationID("resume").defaultVisibility(.hidden)
    }
}

private struct NameCell: View {
    let record: DownloadRecord
    var body: some View {
        HStack(spacing: 6) {
            Image(nsImage: FileIcon.image(for: record.fileName)).resizable().frame(width: 16, height: 16)
            Text(record.fileName).lineLimit(1).truncationMode(.middle)
        }
    }
}

private struct ProgressCell: View {
    let record: DownloadRecord
    var body: some View {
        let done = record.status == .finished
        ProgressView(value: done ? 1 : record.progress).progressViewStyle(.linear).tint(done ? Color.green : brand)
    }
}

private struct SpeedCell: View {
    @EnvironmentObject var manager: DownloadManager
    let record: DownloadRecord
    var body: some View { Text(record.status.isActive ? speed(manager.speeds[record.id] ?? 0) : "") }
}

private struct TimeLeftCell: View {
    @EnvironmentObject var manager: DownloadManager
    let record: DownloadRecord
    var body: some View { Text(record.status.isActive ? manager.eta(record) : "") }
}

private struct PeersCell: View {
    let record: DownloadRecord
    var body: some View {
        let text: String = record.torrent?.metadata.map { record.status.isActive ? "\($0.seedsText) / \($0.peersText)" : "" } ?? ""
        Text(text).foregroundStyle(.secondary).monospacedDigit()
    }
}

private struct StatusCell: View {
    let record: DownloadRecord
    var body: some View {
        HStack(spacing: 5) {
            Circle().fill(statusColor(record)).frame(width: 7, height: 7)
            Text(statusText(record)).foregroundStyle(record.status == .failed && !record.isCanceled ? Color.red : Color.primary)
        }
    }
}

private struct QueueCell: View {
    @EnvironmentObject var manager: DownloadManager
    let record: DownloadRecord
    var body: some View { Text(manager.queueName(record.queue)).foregroundStyle(.secondary) }
}

private struct DateCell: View {
    let date: Date?
    var body: some View {
        Text(Units.date(date)).foregroundStyle(.secondary)
    }
}

private struct FolderCell: View {
    let record: DownloadRecord
    var body: some View { Text(ListColumns.folder(record)).lineLimit(1).truncationMode(.middle).foregroundStyle(.secondary) }
}

/// The app's font (Settings → General): a family installed on the Mac and a size; empty = the system's.
struct AppFont: ViewModifier {
    static let nameKey = "appFont", sizeKey = "appFontSize"
    let name: String
    let size: Double
    func body(content: Content) -> some View {
        let points = size >= 9 && size <= 24 ? size : NSFont.systemFontSize
        if name.isEmpty {
            content.font(.system(size: points))
        } else {
            content.font(.custom(name, size: points))
        }
    }
}

/// The bar between the download list and the details under it. Drag it up or down to make the details taller or
/// shorter; double-click puts it back. The height is remembered.
struct PaneSplitter: View {
    @Binding var height: Double
    @State private var start: Double?
    static let minimum = 110.0, maximum = 700.0, standard = 210.0
    static func clamp(_ value: Double) -> Double { value.isFinite ? min(max(value, minimum), maximum) : standard }

    var body: some View {
        ZStack {
            Rectangle().fill(Color.clear).frame(height: 7)
            Divider()
        }
        .contentShape(Rectangle())
        .onHover { inside in if inside { NSCursor.resizeUpDown.push() } else { NSCursor.pop() } }
        .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .global)
            .onChanged { drag in
                let from = start ?? Self.clamp(height)
                if start == nil { start = from }
                height = Self.clamp(from - drag.translation.height)
            }
            .onEnded { _ in start = nil })
        .onTapGesture(count: 2) { height = Self.standard }
        .accessibilityElement()
        .accessibilityLabel("Details height")
        .accessibilityValue("\(Int(Self.clamp(height))) points")
        .accessibilityAdjustableAction { direction in
            height = Self.clamp(height + (direction == .increment ? 20 : -20))
        }
    }
}
