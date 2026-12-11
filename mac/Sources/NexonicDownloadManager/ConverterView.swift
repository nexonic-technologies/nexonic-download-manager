import AppKit
import SwiftUI
import UniformTypeIdentifiers

/// The Converter (sidebar → Tools → Converter): files dropped or added, what to make of them, editing options, and the
/// conversions with their progress. Each file is its own job, except tasks that make one result from several files.
struct ConverterView: View {
    @ObservedObject private var queue = ConverterQueue.shared
    @State private var files = [String]()
    @State private var choice: Choice?
    @State private var quality = ConvertQuality.balanced
    @State private var folder = ""
    @State private var showMore = false
    // Picture
    @State private var size = 0
    @State private var cropLeft = ""
    @State private var cropTop = ""
    @State private var cropRight = ""
    @State private var cropBottom = ""
    @State private var rotate = 0
    @State private var flipH = false
    @State private var flipV = false
    @State private var gray = false
    @State private var deinterlace = false
    // Time
    @State private var start = ""
    @State private var end = ""
    @State private var fadeIn = ""
    @State private var fadeOut = ""
    @State private var every = "1"
    @State private var speed = 1.0
    @State private var fps = 0
    // Sound
    @State private var volume = 100
    @State private var normalize = false
    @State private var mono = false
    @State private var mute = false
    @State private var targetSize = ""
    // Add
    @State private var watermarkText = ""
    @State private var logo = ""
    @State private var subtitles = ""
    @State private var corner = Corner.bottomRight
    @State private var burn = false
    // PDF
    @State private var pages = ""
    @State private var splitEvery = ""
    @State private var insertAfter = "0"
    // Cut and split
    @State private var parts = [MediaPart]()
    @State private var removeParts = false
    @State private var splitMinutes = ""
    @State private var splitAt = ""
    @State private var selectedJobs = Set<UUID>()
    @State private var alert: String?

    struct Choice: Hashable {
        let label: String
        let action: ConvertAction
        let format: String
    }

    var body: some View {
        ScrollView {
            VStack(alignment: .leading, spacing: 12) {
                Text("Converter").font(.title2.weight(.semibold))
                Text("Convert and edit videos, sounds, pictures, PDFs and Office files on this Mac. The originals are kept; results are saved next to them unless you choose a folder.")
                    .foregroundStyle(.secondary).fixedSize(horizontal: false, vertical: true)
                filesBox
                form
                if editable || pageTask { options }
                Button("Convert", action: convert).buttonStyle(.borderedProminent).controlSize(.large)
                    .disabled(files.isEmpty || choice == nil)
                Divider().padding(.vertical, 4)
                jobsList
            }
            .padding(20)
            .frame(maxWidth: .infinity, alignment: .leading)
        }
        .onDrop(of: [.fileURL], isTargeted: nil) { providers in
            for p in providers {
                _ = p.loadObject(ofClass: URL.self) { url, _ in
                    guard let url, url.isFileURL else { return }
                    Task { @MainActor in add([url.path]) }
                }
            }
            return true
        }
        .onAppear(perform: takeIncoming)
        .onChange(of: queue.incoming) { _ in takeIncoming() }
        .alert(alert ?? "", isPresented: Binding(get: { alert != nil }, set: { if !$0 { alert = nil } })) { Button("OK") { alert = nil } }
    }

    private func takeIncoming() {
        guard !queue.incoming.isEmpty else { return }
        add(queue.incoming)
        queue.incoming = []
    }

    // ---- files ----

    private var filesBox: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Drop files here, or").foregroundStyle(.secondary)
                Button("Add Files…", action: browse)
                Button("Clear") { files = []; refresh() }.disabled(files.isEmpty)
            }
            if files.isEmpty {
                Text("Videos, sounds, pictures, PDFs and Office files").foregroundStyle(.tertiary).frame(maxWidth: .infinity, minHeight: 60)
            } else {
                ForEach(files, id: \.self) { f in
                    HStack {
                        Image(systemName: icon(f)).foregroundStyle(.secondary)
                        Text((f as NSString).lastPathComponent).lineLimit(1).truncationMode(.middle)
                        Spacer()
                        if files.count > 1 {
                            Button { move(f, -1) } label: { Image(systemName: "chevron.up") }.buttonStyle(.plain).foregroundStyle(.secondary).help("Move up (order for combining)")
                            Button { move(f, 1) } label: { Image(systemName: "chevron.down") }.buttonStyle(.plain).foregroundStyle(.secondary).help("Move down")
                        }
                        Button { files.removeAll { $0 == f }; refresh() } label: { Image(systemName: "xmark.circle.fill") }
                            .buttonStyle(.plain).foregroundStyle(.secondary).help("Remove")
                    }
                }
            }
        }
        .padding(12)
        .background(RoundedRectangle(cornerRadius: 8).fill(Color.primary.opacity(0.04)))
        .overlay(RoundedRectangle(cornerRadius: 8).strokeBorder(Color.primary.opacity(0.12), style: StrokeStyle(lineWidth: 1, dash: [5, 4])))
    }

    private func move(_ f: String, _ by: Int) {
        guard let i = files.firstIndex(of: f), files.indices.contains(i + by) else { return }
        files.swapAt(i, i + by)
    }

    private var pageTask: Bool { [.pdfPages, .pdfDelete, .pdfSplit, .pdfInsert].contains(choice?.action ?? .convert) }

    private func icon(_ f: String) -> String {
        switch Converter.kind(f) {
        case .video: return "film"
        case .audio: return "music.note"
        case .image: return "photo"
        case .pdf: return "doc.richtext"
        case .document: return "doc"
        case .other: return "questionmark.square"
        }
    }

    private func browse() {
        let panel = NSOpenPanel()
        panel.allowsMultipleSelection = true
        panel.canChooseDirectories = false
        panel.message = "Files to convert"
        if panel.runModal() == .OK { add(panel.urls.map(\.path)) }
    }

    /// Adds files (from the download list, a drop or Add Files) and, optionally, picks a format for them.
    func add(_ paths: [String], format: String? = nil) {
        for p in paths where FileManager.default.fileExists(atPath: p) && !files.contains(p) { files.append(p) }
        refresh()
        if let format, let c = choices.first(where: { $0.action == .convert && $0.format == format }) { choice = c }
    }

    private func refresh() {
        let list = choices
        if let c = choice, list.contains(c) { return }
        choice = list.first
    }

    private var kinds: [ConvertKind] { files.map(Converter.kind) }

    private var choices: [Choice] {
        guard let first = files.first else { return [] }
        var c = [Choice]()
        let shared = files.map { Set(Converter.targets(Converter.kind($0)).map(\.format)) }.reduce(Set(Converter.targets(Converter.kind(first)).map(\.format))) { $0.intersection($1) }
        for t in Converter.targets(Converter.kind(first)) where shared.contains(t.format) { c.append(Choice(label: t.label, action: .convert, format: t.format)) }
        func all(_ k: [ConvertKind]) -> Bool { kinds.allSatisfy(k.contains) }
        // Make smaller: videos, sounds and pictures, PDFs, and Office files whose pictures are in a ZIP (DOCX, XLSX, PPTX, ODT…).
        let shrinkable = files.allSatisfy { Converter.kind($0) != .document || Converter.shrinkableDocuments.contains(($0 as NSString).pathExtension.lowercased()) }
        if all([.video, .audio, .image, .pdf, .document]) && shrinkable { c.append(Choice(label: "Make smaller (same format)", action: .compress, format: "")) }
        if all([.video, .audio]) {
            if files.count == 1 {
                c.append(Choice(label: "Cut: keep or take out parts", action: .cut, format: ""))
                c.append(Choice(label: "Split into pieces (every few minutes or at times)", action: .splitMedia, format: ""))
            }
            c.append(Choice(label: "Cut part (choose From and To)", action: .trim, format: ""))
            if files.count > 1 {
                let sound = all([.audio])
                c.append(Choice(label: sound ? "Join into one MP3" : "Join into one MP4", action: .join, format: sound ? "mp3" : "mp4"))
            }
        }
        if all([.video]) { c.append(Choice(label: "Save pictures from the video", action: .frames, format: "")) }
        if files.count == 2, kinds[0] == .video, kinds[1] == .audio || kinds[1] == .video {
            c.append(Choice(label: "Replace the video's sound with the second file's", action: .addSound, format: ""))
        }
        if all([.image]), files.count > 1 { c.append(Choice(label: "Put all pictures into one PDF", action: .imagesToPdf, format: "pdf")) }
        if all([.pdf]) {
            if files.count > 1 { c.append(Choice(label: "Merge into one PDF", action: .pdfMerge, format: "pdf")) }
            c.append(Choice(label: "Split (per page, every few pages or by ranges)", action: .pdfSplit, format: ""))
            c.append(Choice(label: "Keep only some pages", action: .pdfPages, format: "pdf"))
            c.append(Choice(label: "Delete pages", action: .pdfDelete, format: "pdf"))
            c.append(Choice(label: "Save each page as a picture", action: .pdfPagesAsPictures, format: ""))
        }
        if files.count > 1, all([.pdf, .image, .document]) {
            if kinds[0] == .pdf { c.append(Choice(label: "Insert the other files into the first PDF", action: .pdfInsert, format: "pdf")) }
            c.append(Choice(label: "Combine all into one PDF (in the list's order)", action: .combine, format: "pdf"))
            c.append(Choice(label: "Combine all into one Word document", action: .combine, format: "docx"))
        }
        return c
    }

    // ---- what to do ----

    private var media: Bool { !kinds.isEmpty && kinds.allSatisfy { $0 == .video || $0 == .audio || $0 == .image } }
    private var video: Bool { kinds.contains(.video) }
    private var picture: Bool { video || kinds.contains(.image) }
    private var sound: Bool { kinds.contains { $0 == .video || $0 == .audio } }
    private var toSound: Bool { Converter.soundFormats.contains(choice?.format ?? "") }
    private var editable: Bool {
        guard media, let a = choice?.action else { return false }
        return [.convert, .trim, .compress, .join, .frames, .cut, .splitMedia].contains(a)
    }

    private var hint: String {
        if files.isEmpty { return "Add files to see what they can become." }
        guard let c = choice else { return "These files can't be converted together. Add files of one kind." }
        if c.action == .compress, kinds.contains(where: { $0 == .pdf || $0 == .document }) {
            return "Only the pictures inside are made smaller: text, links and layout stay exactly as they are."
        }
        if c.action == .combine && c.format == "docx" { return "Keeps the layout and pictures with LibreOffice (free), if installed; otherwise the text only." }
        if kinds.contains(.document), files.contains(where: { !$0.lowercased().hasSuffix(".txt") }) { return "Office files use LibreOffice (free), if installed." }
        switch c.format {
        case "docx": return "The text, page by page (the layout is not kept)."
        case "xlsx": return "Text in rows and columns, one sheet per page."
        case "mp4-hevc": return "About half the size of H.264; plays on recent Apple devices, phones and TVs."
        default: return ""
        }
    }

    private var form: some View {
        Grid(alignment: .leading, horizontalSpacing: 12, verticalSpacing: 8) {
            GridRow {
                Text("Convert to")
                HStack {
                    Picker("", selection: $choice) {
                        ForEach(choices, id: \.self) { Text($0.label).tag(Optional($0)) }
                    }
                    .labelsHidden().frame(width: 320).disabled(files.isEmpty)
                    if !hint.isEmpty { Text(hint).font(.callout).foregroundStyle(.secondary) }
                }
            }
            GridRow {
                // For "Make smaller" the quality choice says how much smaller (for every kind of file).
                let shrink = choice?.action == .compress
                Text(shrink ? "How much smaller" : "Quality" as LocalizedStringKey)
                Picker("", selection: $quality) {
                    Text(shrink ? "Light (best quality)" : "Best" as LocalizedStringKey).tag(ConvertQuality.best)
                    Text(shrink ? "Medium" : "Balanced" as LocalizedStringKey).tag(ConvertQuality.balanced)
                    Text(shrink ? "Strong (smallest file)" : "Smaller file" as LocalizedStringKey).tag(ConvertQuality.small)
                }
                .labelsHidden().frame(width: 200).disabled(!media && !shrink)
            }
            GridRow {
                Text("Save in")
                HStack {
                    TextField("Next to each file", text: $folder).frame(width: 300)
                    Button("Choose…") {
                        let panel = NSOpenPanel()
                        panel.canChooseDirectories = true; panel.canChooseFiles = false; panel.canCreateDirectories = true
                        if panel.runModal() == .OK, let url = panel.url { folder = url.path }
                    }
                }
            }
        }
    }

    private var options: some View {
        DisclosureGroup("Edit and more options", isExpanded: Binding(get: { showMore || pageTask || choice?.action == .cut || choice?.action == .splitMedia }, set: { showMore = $0 })) {
            VStack(alignment: .leading, spacing: 10) {
                if choice?.action == .cut, let file = files.first {
                    section("Parts") { CutEditor(file: file, parts: $parts, remove: $removeParts) }
                }
                if choice?.action == .splitMedia {
                    section("Pieces") {
                        HStack {
                            Text("A new piece every"); TextField("10", text: $splitMinutes).frame(width: 60)
                            Text("minutes, or at"); TextField("1:30, 5:00", text: $splitAt).frame(width: 200)
                            Text("(times like 1:30, 5:00)").foregroundStyle(.secondary)
                        }
                    }
                }
                if picture && !toSound && editable {
                    section("Picture") {
                        HStack {
                            Picker("Size", selection: $size) {
                                Text("Original size").tag(0)
                                ForEach([3840, 2560, 1920, 1280, 854, 640, 320], id: \.self) { Text(sizeLabel($0)).tag($0) }
                            }.frame(width: 220)
                            Text("Cut off (pixels):").foregroundStyle(.secondary)
                            small("left", $cropLeft); small("top", $cropTop); small("right", $cropRight); small("bottom", $cropBottom)
                        }
                        HStack {
                            Picker("Turn", selection: $rotate) {
                                Text("No turn").tag(0); Text("90°").tag(90); Text("180°").tag(180); Text("270°").tag(270)
                            }.frame(width: 160)
                            Toggle("Flip left to right", isOn: $flipH)
                            Toggle("Flip upside down", isOn: $flipV)
                            Toggle("Black and white", isOn: $gray)
                            if video { Toggle("Fix interlaced lines", isOn: $deinterlace) }
                        }
                    }
                }
                if sound && editable {
                    section("Time") {
                        HStack {
                            Text("From"); TextField("0:30", text: $start).frame(width: 70)
                            Text("to"); TextField("1:45", text: $end).frame(width: 70)
                            Text("(like 1:30; for Cut Part, or to convert only a part)").foregroundStyle(.secondary)
                        }
                        HStack {
                            Picker("Speed", selection: $speed) {
                                ForEach([0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 2.0, 3.0, 4.0], id: \.self) { Text($0 == 1 ? "Normal" : "\(Converter.num($0))×").tag($0) }
                            }.frame(width: 160)
                            Text("Fade in"); TextField("0", text: $fadeIn).frame(width: 44)
                            Text("Fade out"); TextField("0", text: $fadeOut).frame(width: 44)
                            Text("seconds").foregroundStyle(.secondary)
                            if video {
                                Picker("Frame rate", selection: $fps) {
                                    Text("Original").tag(0)
                                    ForEach([15, 24, 25, 30, 50, 60], id: \.self) { Text("\($0)").tag($0) }
                                }.frame(width: 170)
                            }
                        }
                        if choice?.action == .frames {
                            HStack { Text("One picture every"); TextField("1", text: $every).frame(width: 50); Text("seconds") }
                        }
                    }
                }
                if sound && editable && choice?.action != .frames {
                    section("Sound and size") {
                        HStack {
                            Picker("Volume", selection: $volume) {
                                ForEach([25, 50, 75, 100, 125, 150, 200, 300], id: \.self) { Text("\($0)%").tag($0) }
                            }.frame(width: 160)
                            Toggle("Even out loudness", isOn: $normalize)
                            Toggle("Mono", isOn: $mono)
                            if video && !toSound { Toggle("Remove the sound", isOn: $mute) }
                        }
                        HStack {
                            Text("Make the file about"); TextField("", text: $targetSize).frame(width: 60)
                            Text("MB (empty: by quality; e.g. 10 for Discord, 25 for email)").foregroundStyle(.secondary)
                        }
                    }
                }
                if picture && !toSound && editable && choice?.action != .frames {
                    section("Add") {
                        HStack {
                            Text("Text"); TextField("", text: $watermarkText).frame(width: 200)
                            Text("Logo"); TextField("", text: $logo).frame(width: 200)
                            Button("Choose…") { pick($logo, ["png", "jpg", "jpeg", "webp", "bmp", "gif", "tiff", "heic"]) }
                            Picker("Where", selection: $corner) {
                                Text("Bottom right").tag(Corner.bottomRight); Text("Bottom left").tag(Corner.bottomLeft)
                                Text("Top right").tag(Corner.topRight); Text("Top left").tag(Corner.topLeft); Text("Center").tag(Corner.center)
                            }.frame(width: 190)
                        }
                        if video {
                            HStack {
                                Text("Subtitles"); TextField("", text: $subtitles).frame(width: 260)
                                Button("Choose…") { pick($subtitles, ["srt", "vtt", "ass", "ssa"]) }
                                Toggle("Draw them into the picture", isOn: $burn)
                            }
                        }
                    }
                }
                if pageTask { pagesSection }
            }
            .padding(.top, 6)
        }
    }

    private var pagesSection: some View {
        section("Pages") {
            if choice?.action == .pdfInsert {
                HStack {
                    Text("Put them in after page"); TextField("0", text: $insertAfter).frame(width: 50)
                    Text("(0 = before the first page; the first file is the PDF, the others go in, in the list's order)").foregroundStyle(.secondary)
                }
            } else {
                HStack {
                    Text(choice?.action == .pdfDelete ? "Pages to delete" : choice?.action == .pdfSplit ? "One file per range" : "Pages to keep")
                    TextField("1-3, 5", text: $pages).frame(width: 160)
                    Text(choice?.action == .pdfSplit ? "(like 1-3, 4-6, 7-; empty: one page per file)" : "(like 1-3, 5, 8-)").foregroundStyle(.secondary)
                }
                if choice?.action == .pdfSplit {
                    HStack { Text("or every"); TextField("", text: $splitEvery).frame(width: 50); Text("pages a new file") }
                }
            }
        }
    }

    private func sizeLabel(_ w: Int) -> String {
        switch w { case 3840: return "3840 (4K)"; case 2560: return "2560 (1440p)"; case 1920: return "1920 (1080p)"
        case 1280: return "1280 (720p)"; case 854: return "854 (480p)"; case 640: return "640 (360p)"; default: return "\(w)" }
    }

    private func section<Content: View>(_ title: String, @ViewBuilder _ content: () -> Content) -> some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title).font(.headline)
            content()
        }
    }

    private func small(_ label: String, _ text: Binding<String>) -> some View {
        HStack(spacing: 4) { Text(label).foregroundStyle(.secondary); TextField("0", text: text).frame(width: 44) }
    }

    private func pick(_ target: Binding<String>, _ types: [String]) {
        let panel = NSOpenPanel()
        panel.allowedContentTypes = types.compactMap { UTType(filenameExtension: $0) }
        if panel.runModal() == .OK, let url = panel.url { target.wrappedValue = url.path }
    }

    // ---- converting ----

    private func number(_ s: String) -> Double? { Double(s.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: ",", with: ".")) }

    /// "90", "1:30" or "1:02:03.5"; empty or unreadable = not set.
    private func time(_ s: String) -> Double? {
        let t = s.trimmingCharacters(in: .whitespaces)
        if t.isEmpty { return nil }
        return t.contains(":") ? Converter.clock(t) : number(t)
    }

    private func convert() {
        guard let c = choice, !files.isEmpty else { return }
        if c.action == .trim, time(start) == nil, time(end) == nil { alert = "Type where the part starts (From) or ends (To), like 1:30."; return }
        if c.action == .pdfPages, pages.trimmingCharacters(in: .whitespaces).isEmpty { alert = "Type which pages to keep, like 1-3, 5."; return }
        if c.action == .pdfDelete, pages.trimmingCharacters(in: .whitespaces).isEmpty { alert = "Type which pages to delete, like 2, 5-7."; return }
        if c.action == .cut, parts.isEmpty { alert = "Add at least one part: set its start and end, then Add Part."; return }
        if c.action == .splitMedia {
            let times: [Double]
            do { times = try Converter.parseTimes(splitAt) } catch { alert = error.localizedDescription; return }
            if times.isEmpty, (number(splitMinutes) ?? 0) <= 0 { alert = "Type how many minutes each piece is, or the times to split at."; return }
        }
        var o = ConvertOptions()
        o.format = c.format
        o.quality = quality
        o.folder = folder.trimmingCharacters(in: .whitespaces).isEmpty ? nil : folder.trimmingCharacters(in: .whitespaces)
        o.pages = pages
        o.splitEvery = c.action == .pdfSplit ? max(0, Int(splitEvery.trimmingCharacters(in: .whitespaces)) ?? 0) : 0
        o.insertAfter = max(0, Int(insertAfter.trimmingCharacters(in: .whitespaces)) ?? 0)
        o.parts = c.action == .cut ? parts : []
        o.removeParts = removeParts
        o.splitMinutes = number(splitMinutes) ?? 0
        o.splitAt = splitAt
        if editable {
            if picture && !toSound {
                o.maxWidth = size > 0 ? size : nil
                o.cropLeft = Int(cropLeft) ?? 0; o.cropTop = Int(cropTop) ?? 0; o.cropRight = Int(cropRight) ?? 0; o.cropBottom = Int(cropBottom) ?? 0
                o.rotate = rotate; o.flipHorizontal = flipH; o.flipVertical = flipV; o.grayscale = gray; o.deinterlace = video && deinterlace
            }
            if sound {
                if c.action != .cut && c.action != .splitMedia { o.start = time(start); o.end = time(end) }
                o.speed = speed
                o.fadeIn = number(fadeIn) ?? 0; o.fadeOut = number(fadeOut) ?? 0
                o.frameRate = fps > 0 ? fps : nil
                o.frameEvery = max(0.04, number(every) ?? 1)
                if c.action != .frames {
                    o.volume = volume; o.normalize = normalize; o.channels = mono ? 1 : nil; o.mute = video && !toSound && mute
                    if let mb = number(targetSize), mb > 0 { o.targetSizeMB = mb }
                }
            }
            if picture && !toSound && c.action != .frames {
                let text = watermarkText.trimmingCharacters(in: .whitespacesAndNewlines)
                o.watermarkText = text.isEmpty ? nil : text
                o.watermarkImage = logo.isEmpty ? nil : logo
                o.corner = corner
                if video && !subtitles.isEmpty { o.subtitles = subtitles; o.burnSubtitles = burn }
            }
        }
        if [.join, .pdfMerge, .imagesToPdf, .addSound, .pdfInsert, .combine].contains(c.action) { queue.add(files, c.action, o) }
        else { for f in files { queue.add([f], c.action, o) } }
        files = []
        parts = []
        refresh()
    }

    // ---- the conversions ----

    private var jobsList: some View {
        VStack(alignment: .leading, spacing: 8) {
            HStack {
                Text("Conversions").font(.headline)
                Spacer()
                Button("Clear Finished") { queue.clearFinished() }
                    .disabled(!queue.jobs.contains { $0.state == .done || $0.state == .failed || $0.state == .cancelled })
            }
            if queue.jobs.isEmpty {
                Text("Nothing converted yet.").foregroundStyle(.tertiary)
            }
            ForEach(queue.jobs) { job in JobRow(job: job, queue: queue) }
        }
    }
}

/// One conversion: its file, task, progress or result, and what can be done with it.
private struct JobRow: View {
    @ObservedObject var job: ConverterJob
    let queue: ConverterQueue

    var body: some View {
        HStack(spacing: 10) {
            VStack(alignment: .leading, spacing: 2) {
                Text(job.title).lineLimit(1).truncationMode(.middle)
                Text(status).font(.caption).foregroundStyle(color).lineLimit(2)
            }
            Spacer()
            Text(job.task).font(.caption).foregroundStyle(.secondary)
            if job.state == .converting || job.state == .queued {
                ProgressView(value: job.progress).frame(width: 120)
                Button("Cancel") { queue.cancel(job) }
            } else if job.state == .done, let out = job.output {
                Button("Open") { NSWorkspace.shared.open(URL(fileURLWithPath: out)) }
                Button("Show in Finder") { NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: out)]) }
            }
        }
        .padding(.vertical, 6).padding(.horizontal, 10)
        .background(RoundedRectangle(cornerRadius: 6).fill(Color.primary.opacity(0.03)))
    }

    private var status: String {
        switch job.state {
        case .queued: return "Waiting"
        case .converting: return "\(Int(job.progress * 100))%"
        case .done: return "Done · " + ((job.output ?? "") as NSString).lastPathComponent
        case .failed: return job.error ?? "Failed"
        case .cancelled: return "Cancelled"
        }
    }

    private var color: Color {
        switch job.state { case .done: return .green; case .failed: return .red; default: return .secondary }
    }
}
