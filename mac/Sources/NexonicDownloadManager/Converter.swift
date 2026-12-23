import AppKit
import CoreText
import Foundation
import NexonicCore
import PDFKit

// The built-in, offline converter for the Mac: videos, sounds and pictures through the bundled ffmpeg, PDFs with
// PDFKit, Office files through LibreOffice when installed. It never changes or overwrites the original: results get a
// free name ("name (2).mp4"), are written under a temporary name first and removed when cancelled or failed.
// The same formats and options as the Windows and Linux Converter (windows/Core/Converter.cs).

enum ConvertKind { case video, audio, image, pdf, document, other }

enum ConvertAction: String {
    case convert, compress, trim, join, pdfMerge, pdfToText, imagesToPdf, pdfPagesAsPictures, frames, addSound
    case pdfSplit, pdfPages, pdfToWord, pdfToExcel, officeToPdf
    case pdfDelete, pdfInsert, combine, cut, splitMedia
}

/// A part of a video or sound, in seconds.
struct MediaPart: Equatable {
    var start: Double
    var end: Double
}

enum ConvertQuality: String, CaseIterable { case best, balanced, small }

enum ConvertState { case queued, converting, done, failed, cancelled }

enum Corner: String, CaseIterable { case bottomRight, bottomLeft, topRight, topLeft, center }

struct ConvertTarget: Hashable {
    let format: String
    let label: String
    let kind: ConvertKind
}

struct ConvertOptions {
    var format = ""
    var quality = ConvertQuality.balanced
    var start: Double?
    var end: Double?
    var maxWidth: Int?
    var rotate = 0
    var flipHorizontal = false
    var flipVertical = false
    var cropLeft = 0, cropTop = 0, cropRight = 0, cropBottom = 0
    var grayscale = false
    var deinterlace = false
    var speed = 1.0
    var frameRate: Int?
    var fadeIn = 0.0, fadeOut = 0.0
    var volume = 100
    var normalize = false
    var mute = false
    var channels: Int?
    var targetSizeMB: Double?
    var watermarkText: String?
    var watermarkImage: String?
    var corner = Corner.bottomRight
    var subtitles: String?
    var burnSubtitles = false
    var frameEvery = 1.0
    var pages: String?
    var folder: String?
    /// pdfSplit: pages per file (0 = by pages, or one page per file).
    var splitEvery = 0
    /// pdfInsert: the page after which the other files go in (0 = at the start).
    var insertAfter = 0
    /// cut: the parts to keep (or to take out, with removeParts).
    var parts = [MediaPart]()
    var removeParts = false
    /// splitMedia: a piece every this many minutes, or pieces starting at these times ("1:30, 5:00").
    var splitMinutes = 0.0
    var splitAt: String?
}

struct MediaInfo {
    var duration: Double?
    var videoCodec: String?
    var audioCodec: String?
    var width = 0, height = 0
    /// Pictures per second, as ffmpeg writes it for a filter ("25", "30000/1001").
    var frameRate: String?
    var hasVideo: Bool { videoCodec != nil }
    var hasAudio: Bool { audioCodec != nil }
}

struct SubtitleCue {
    let start: Double
    let end: Double
    let text: String
}

struct ConvertError: LocalizedError {
    let message: String
    init(_ message: String) { self.message = message }
    var errorDescription: String? { message }
}

enum Converter {
    private static let kinds: [String: ConvertKind] = {
        var k = [String: ConvertKind]()
        for e in ["mp4", "m4v", "mkv", "webm", "mov", "avi", "wmv", "flv", "mpg", "mpeg", "ts", "m2ts", "mts", "3gp", "ogv", "asf", "vob"] { k[e] = .video }
        for e in ["mp3", "m4a", "aac", "wav", "flac", "ogg", "oga", "opus", "wma", "aiff", "aif", "mka", "ac3", "m4r", "m4b"] { k[e] = .audio }
        for e in ["jpg", "jpeg", "png", "webp", "bmp", "gif", "tif", "tiff", "ico", "heic"] { k[e] = .image }
        k["pdf"] = .pdf
        for e in ["doc", "docx", "odt", "rtf", "xls", "xlsx", "ods", "csv", "ppt", "pptx", "odp", "txt"] { k[e] = .document }
        return k
    }()

    static func kind(_ path: String) -> ConvertKind { kinds[(path as NSString).pathExtension.lowercased()] ?? .other }

    static let videoTargets = [
        ConvertTarget(format: "mp4", label: "MP4 video", kind: .video), ConvertTarget(format: "mp4-hevc", label: "MP4 video, H.265 (smaller)", kind: .video),
        ConvertTarget(format: "mkv", label: "MKV video", kind: .video), ConvertTarget(format: "webm", label: "WebM video", kind: .video),
        ConvertTarget(format: "mov", label: "MOV video", kind: .video), ConvertTarget(format: "avi", label: "AVI video", kind: .video),
        ConvertTarget(format: "wmv", label: "WMV video", kind: .video), ConvertTarget(format: "flv", label: "FLV video", kind: .video),
        ConvertTarget(format: "3gp", label: "3GP video (old phones)", kind: .video), ConvertTarget(format: "gif", label: "Animated GIF", kind: .image),
    ]
    static let audioTargets = [
        ConvertTarget(format: "mp3", label: "MP3 sound", kind: .audio), ConvertTarget(format: "m4a", label: "M4A sound (AAC)", kind: .audio),
        ConvertTarget(format: "wav", label: "WAV sound", kind: .audio), ConvertTarget(format: "flac", label: "FLAC sound (lossless)", kind: .audio),
        ConvertTarget(format: "ogg", label: "OGG sound", kind: .audio), ConvertTarget(format: "opus", label: "Opus sound", kind: .audio),
        ConvertTarget(format: "wma", label: "WMA sound", kind: .audio), ConvertTarget(format: "aiff", label: "AIFF sound", kind: .audio),
        ConvertTarget(format: "ac3", label: "AC3 sound (surround)", kind: .audio), ConvertTarget(format: "m4r", label: "iPhone ringtone (M4R, 40 s)", kind: .audio),
    ]
    static let imageTargets = [
        ConvertTarget(format: "jpg", label: "JPG picture", kind: .image), ConvertTarget(format: "png", label: "PNG picture", kind: .image),
        ConvertTarget(format: "webp", label: "WebP picture", kind: .image), ConvertTarget(format: "bmp", label: "BMP picture", kind: .image),
        ConvertTarget(format: "tiff", label: "TIFF picture", kind: .image), ConvertTarget(format: "ico", label: "ICO icon", kind: .image),
        ConvertTarget(format: "gif", label: "GIF picture", kind: .image), ConvertTarget(format: "pdf", label: "PDF document", kind: .pdf),
    ]
    static let pdfTargets = [
        ConvertTarget(format: "txt", label: "Text (TXT)", kind: .other), ConvertTarget(format: "docx", label: "Word document (DOCX, text)", kind: .document),
        ConvertTarget(format: "xlsx", label: "Excel sheet (XLSX, tables)", kind: .document),
    ]

    static func targets(_ kind: ConvertKind) -> [ConvertTarget] {
        switch kind {
        case .video: return videoTargets + audioTargets
        case .audio: return audioTargets
        case .image: return imageTargets
        case .pdf: return pdfTargets
        case .document: return [ConvertTarget(format: "pdf", label: "PDF document", kind: .pdf)]
        case .other: return []
        }
    }

    /// Targets for this file, without its own format (a .mp3 is not offered "MP3").
    static func targets(for path: String) -> [ConvertTarget] {
        let ext = (path as NSString).pathExtension.lowercased()
        let same: String
        switch ext { case "jpeg": same = "jpg"; case "tif": same = "tiff"; case "m4v": same = "mp4"; case "aif": same = "aiff"; default: same = ext }
        return targets(kind(path)).filter { $0.format != same }
    }

    static func fileExtension(_ format: String) -> String {
        switch format.lowercased() { case "mp4-hevc": return "mp4"; case "jpeg": return "jpg"; case "tif": return "tiff"; default: return format.lowercased() }
    }

    /// A path for the result that does not exist yet and is never the original: "name.ext", else "name (2).ext"…
    /// Moves a finished result to the first free name `pick` gives. The name is claimed atomically first (created only
    /// if no file has it), so two conversions finishing at once ("song.mp4" and "song.webm" to MP3) never collide: the
    /// second gets "song (2).mp3" instead of failing and losing its result. Folders are moved the same way.
    static func moveToFreeName(_ source: String, _ pick: () -> String) throws -> String {
        var isFolder: ObjCBool = false
        _ = FileManager.default.fileExists(atPath: source, isDirectory: &isFolder)
        for _ in 0..<100 {
            let target = pick()
            if isFolder.boolValue {
                do { try FileManager.default.moveItem(atPath: source, toPath: target); return target }
                catch where FileManager.default.fileExists(atPath: target) { continue }  // taken meanwhile: the next name
            }
            let claim = open(target, O_WRONLY | O_CREAT | O_EXCL, 0o644)
            if claim < 0 { if errno == EEXIST { continue }; throw ConvertError("The result could not be saved in \((target as NSString).deletingLastPathComponent)") }
            close(claim)
            guard rename(source, target) == 0 else { unlink(target); throw ConvertError("The result could not be saved") }
            return target
        }
        throw ConvertError("The result could not be saved: no free name")
    }

    static func outputPath(_ input: String, ext: String, folder: String? = nil, suffix: String? = nil) -> String {
        let dir = folder ?? (input as NSString).deletingLastPathComponent
        let stem = ((input as NSString).lastPathComponent as NSString).deletingPathExtension + (suffix.map { " " + $0 } ?? "")
        func name(_ s: String) -> String { ext.isEmpty ? s : "\(s).\(ext)" }
        var path = (dir as NSString).appendingPathComponent(name(stem))
        var n = 2
        while FileManager.default.fileExists(atPath: path) || path == input {
            path = (dir as NSString).appendingPathComponent(name("\(stem) (\(n))"))
            n += 1
        }
        return path
    }

    static func pages(_ text: String?, count: Int) throws -> [Int] {
        var list = [Int]()
        let parts = (text ?? "").split(whereSeparator: { $0 == "," || $0 == ";" || $0 == " " }).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        for part in parts {
            var from = 0, to = 0
            if part.contains("-") {
                let ends = part.split(separator: "-", omittingEmptySubsequences: false).map { String($0) }
                guard ends.count == 2 else { throw ConvertError("“\(part)” is not a page number or a range like 2-5") }
                from = ends[0].isEmpty ? 1 : Int(ends[0]) ?? -1
                to = ends[1].isEmpty ? count : Int(ends[1]) ?? -1
            } else if let one = Int(part) { from = one; to = one } else { throw ConvertError("“\(part)” is not a page number or a range like 2-5") }
            guard from >= 1, to <= count, from <= to else { throw ConvertError("Pages \(part): this PDF has \(count) pages") }
            for p in from...to where !list.contains(p) { list.append(p) }
        }
        if list.isEmpty { throw ConvertError("Type which pages to keep, like 1-3, 5") }
        return list
    }

    // ---- subtitles ----

    static func parseSubtitles(_ content: String) -> [SubtitleCue] {
        var cues = [SubtitleCue]()
        let text = content.replacingOccurrences(of: "\r\n", with: "\n").replacingOccurrences(of: "\r", with: "\n").replacingOccurrences(of: "\u{FEFF}", with: "")
        if text.contains("[Script Info]") {
            for line in text.split(separator: "\n") where line.hasPrefix("Dialogue:") {
                let fields = line.dropFirst(9).split(separator: ",", maxSplits: 9, omittingEmptySubsequences: false).map(String.init)
                guard fields.count == 10, let a = clock(fields[1]), let b = clock(fields[2]), b > a else { continue }
                var body = fields[9].replacingOccurrences(of: #"\{[^}]*\}"#, with: "", options: .regularExpression)
                body = body.replacingOccurrences(of: "\\N", with: "\n").replacingOccurrences(of: "\\n", with: "\n").replacingOccurrences(of: "\\h", with: " ")
                body = body.trimmingCharacters(in: .whitespaces)
                if !body.isEmpty { cues.append(SubtitleCue(start: a, end: b, text: body)) }
            }
            return cues.sorted { $0.start < $1.start }
        }
        for block in text.components(separatedBy: "\n\n") {
            let lines = block.split(separator: "\n", omittingEmptySubsequences: false).map(String.init)
            guard let at = lines.firstIndex(where: { $0.contains("-->") }) else { continue }
            let times = lines[at].components(separatedBy: "-->")
            guard times.count == 2, let a = clock(times[0]), let b = clock(String(times[1].trimmingCharacters(in: .whitespaces).split(separator: " ").first ?? "")), b > a else { continue }
            let body = lines[(at + 1)...].map { $0.replacingOccurrences(of: "<[^>]*>", with: "", options: .regularExpression).trimmingCharacters(in: .whitespaces) }
                .filter { !$0.isEmpty }.joined(separator: "\n")
            if !body.isEmpty { cues.append(SubtitleCue(start: a, end: b, text: body)) }
        }
        return cues.sorted { $0.start < $1.start }
    }

    /// "01:02:03,500", "02:03.5" or "0:02:03.50" as seconds.
    static func clock(_ s: String) -> Double? {
        let parts = s.trimmingCharacters(in: .whitespaces).replacingOccurrences(of: ",", with: ".").split(separator: ":").map(String.init)
        guard (2...3).contains(parts.count) else { return nil }
        var total = 0.0
        for p in parts { guard let v = Double(p), v >= 0, v.isFinite else { return nil }; total = total * 60 + v }
        return total.isFinite && total < 36_000_000 ? total : nil
    }

    // ---- ffmpeg ----

    struct Encoders {
        let names: Set<String>
        init(_ names: Set<String>) { self.names = names }
        init(listing: String) {
            var found = Set<String>()
            for line in listing.split(separator: "\n") {
                let parts = line.split(separator: " ", omittingEmptySubsequences: true)
                if parts.count >= 2, parts[0].count == 6, let f = parts[0].first, "VAS".contains(f) { found.insert(String(parts[1])) }
            }
            names = found
        }
        func has(_ n: String) -> Bool { names.contains(n) }
        func without(_ n: String) -> Encoders { Encoders(names.subtracting([n])) }
        var mainVideo: String { ["h264_videotoolbox", "libx264", "libopenh264"].first(where: has) ?? "mpeg4" }
        var hasH264: Bool { mainVideo != "mpeg4" }
        var hevc: String? { ["hevc_videotoolbox", "libx265"].first(where: has) }
    }

    private static var encoderCache = [String: Encoders]()
    private static let cacheLock = NSLock()

    static func encoders(_ ffmpeg: String) -> Encoders {
        cacheLock.lock(); if let known = encoderCache[ffmpeg] { cacheLock.unlock(); return known }; cacheLock.unlock()
        let found = Encoders(listing: run(ffmpeg, ["-hide_banner", "-encoders"]).output)
        cacheLock.lock(); encoderCache[ffmpeg] = found; cacheLock.unlock()
        return found
    }

    static func parseInfo(_ text: String) -> MediaInfo {
        var info = MediaInfo()
        if let r = text.range(of: #"Duration: \d+:\d{2}:\d{2}(\.\d+)?"#, options: .regularExpression) { info.duration = clock(String(text[r].dropFirst(10))) }
        if let r = text.range(of: #"Stream #\S+.*?: Video: [A-Za-z0-9_]+[^\n]*?, \d{1,5}x\d{1,5}"#, options: .regularExpression) {
            let s = String(text[r])
            if let c = s.range(of: #"Video: [A-Za-z0-9_]+"#, options: .regularExpression) { info.videoCodec = String(s[c].dropFirst(7)) }
            if let d = s.range(of: #"\d{1,5}x\d{1,5}$"#, options: .regularExpression) {
                let wh = s[d].split(separator: "x")
                info.width = Int(wh[0]) ?? 0; info.height = Int(wh[1]) ?? 0
            }
        }
        if let r = text.range(of: #"Stream #\S+.*?: Video: [^\n]*?, \d+(\.\d+)? fps"#, options: .regularExpression),
           let fps = Double(text[r].dropLast(4).split(separator: " ").last ?? ""), (1...240).contains(fps) {
            // 23.98, 29.97 and 59.94 are 24, 30 and 60 pictures in 1.001 seconds.
            let whole = fps.rounded(.up)
            info.frameRate = fps != whole && abs(fps - whole / 1.001) < 0.01 ? "\(Int(whole) * 1000)/1001" : num(fps)
        }
        if let r = text.range(of: #"Stream #\S+.*?: Audio: [A-Za-z0-9_]+"#, options: .regularExpression),
           let c = text[r].range(of: #"Audio: [A-Za-z0-9_]+"#, options: .regularExpression) { info.audioCodec = String(text[r][c].dropFirst(7)) }
        return info
    }

    static func probe(_ ffmpeg: String, _ input: String) -> MediaInfo { parseInfo(run(ffmpeg, ["-hide_banner", "-nostdin", "-i", fileArg(input)]).error) }

    static func parseProgress(_ line: String) -> Double? {
        for key in ["out_time_us=", "out_time_ms="] where line.hasPrefix(key) {
            if let us = Double(line.dropFirst(key.count).trimmingCharacters(in: .whitespaces)) { return us / 1_000_000 }
        }
        return nil
    }

    /// "file:" keeps a name like "x|y" from being read as anything but a local file; absolute, so never an option.
    static func fileArg(_ path: String) -> String { "file:" + (path as NSString).standardizingPath }

    static func num(_ v: Double) -> String {
        let s = String(format: "%.3f", v)
        var t = s
        while t.contains(".") && (t.hasSuffix("0") || t.hasSuffix(".")) { t.removeLast() }
        return t
    }

    static let muxable = ["mp4", "mkv", "webm", "mov", "avi", "wmv", "flv", "3gp"]
    static let soundFormats = ["mp3", "m4a", "wav", "flac", "ogg", "opus", "wma", "aiff", "ac3", "m4r"]
    static let pictureFormats = ["jpg", "png", "webp", "bmp", "tiff", "ico"]

    static func canCopyVideo(_ f: String, _ i: MediaInfo) -> Bool {
        switch f {
        case "mp4": return ["h264", "hevc", "mpeg4", "av1"].contains(i.videoCodec ?? "")
        case "mov": return ["h264", "hevc", "mpeg4"].contains(i.videoCodec ?? "")  // QuickTime files hold no AV1
        case "mkv": return true
        case "webm": return ["vp8", "vp9", "av1"].contains(i.videoCodec ?? "")
        default: return false
        }
    }
    static func canCopyAudio(_ f: String, _ i: MediaInfo) -> Bool {
        switch f {
        case "mp4", "m4a": return ["aac", "mp3", "alac", "opus", "ac3", "eac3"].contains(i.audioCodec ?? "")
        case "mov": return ["aac", "mp3", "alac", "ac3", "eac3"].contains(i.audioCodec ?? "")  // …and no Opus
        case "mkv": return !["adpcm_ima_qt", "adpcm_swf", "nellymoser", "amr_nb", "amr_wb", "pcm_dvd"].contains(i.audioCodec ?? "")  // no place for these
        case "webm": return ["opus", "vorbis"].contains(i.audioCodec ?? "")
        default: return false
        }
    }

    /// "Make smaller": the widest a video or a picture may be, from light (best) to strong (small).
    static func shrinkVideoWidth(_ o: ConvertOptions) -> Int { o.quality == .best ? 1920 : o.quality == .small ? 854 : 1280 }
    static func shrinkPictureWidth(_ o: ConvertOptions) -> Int { o.quality == .best ? 2560 : o.quality == .small ? 1280 : 1920 }

    /// Office files "Make smaller" can open: their pictures are in a ZIP.
    static let shrinkableDocuments: Set<String> = ["docx", "xlsx", "pptx", "odt", "ods", "odp"]

    static func rate(_ q: ConvertQuality, _ best: String, _ bal: String, _ small: String) -> String {
        switch q { case .best: return best; case .small: return small; case .balanced: return bal }
    }

    static func finalSize(_ o: ConvertOptions, _ info: MediaInfo, _ defaultMax: Int?) -> (w: Int, h: Int) {
        var w = Double(info.width > 0 ? info.width : 1280), h = Double(info.height > 0 ? info.height : 720)
        w = max(16, w - Double(o.cropLeft + o.cropRight)); h = max(16, h - Double(o.cropTop + o.cropBottom))
        if let m = o.maxWidth ?? defaultMax, m > 0, w > Double(m) { h = h * Double(m) / w; w = Double(m) }
        let turn = ((o.rotate % 360) + 360) % 360
        return turn == 90 || turn == 270 ? (Int(h), Int(w)) : (Int(w), Int(h))
    }

    static func pictureFilters(_ o: ConvertOptions, _ defaultMax: Int? = nil) -> [String] {
        var f = [String]()
        if o.deinterlace { f.append("yadif") }
        if o.cropLeft > 0 || o.cropTop > 0 || o.cropRight > 0 || o.cropBottom > 0 {
            f.append("crop=iw-\(max(0, o.cropLeft) + max(0, o.cropRight)):ih-\(max(0, o.cropTop) + max(0, o.cropBottom)):\(max(0, o.cropLeft)):\(max(0, o.cropTop))")
        }
        if let w = o.maxWidth ?? defaultMax, w > 0 { f.append("scale='min(\(w),iw)':-2") }
        switch ((o.rotate % 360) + 360) % 360 {
        case 90: f.append("transpose=1")
        case 180: f.append("hflip,vflip")
        case 270: f.append("transpose=2")
        default: break
        }
        if o.flipHorizontal { f.append("hflip") }
        if o.flipVertical { f.append("vflip") }
        if o.grayscale { f.append("format=gray") }
        return f
    }

    static func place(_ c: Corner, _ m: Int) -> (String, String) {
        switch c {
        case .topLeft: return ("\(m)", "\(m)")
        case .topRight: return ("W-w-\(m)", "\(m)")
        case .bottomLeft: return ("\(m)", "H-h-\(m)")
        case .center: return ("(W-w)/2", "(H-h)/2")
        case .bottomRight: return ("W-w-\(m)", "H-h-\(m)")
        }
    }

    static func tempo(_ speed: Double) -> [String] {
        var s = min(4, max(0.25, speed)), f = [String]()
        while s > 2 { f.append("atempo=2"); s /= 2 }
        while s < 0.5 { f.append("atempo=0.5"); s /= 0.5 }
        if abs(s - 1) > 0.001 { f.append("atempo=\(num(s))") }
        return f
    }

    static func soundFilters(_ o: ConvertOptions, _ length: Double?) -> [String] {
        var f = [String]()
        if o.volume > 0, o.volume != 100 { f.append("volume=\(num(Double(o.volume) / 100))") }
        if o.normalize { f.append("loudnorm=I=-16:TP=-1.5:LRA=11") }
        f += tempo(o.speed)
        if o.fadeIn > 0 { f.append("afade=t=in:st=0:d=\(num(o.fadeIn))") }
        if o.fadeOut > 0, let l = length, l > o.fadeOut { f.append("afade=t=out:st=\(num(l - o.fadeOut)):d=\(num(o.fadeOut))") }
        return f
    }

    static func timeFilters(_ o: ConvertOptions, _ length: Double?) -> [String] {
        var f = [String]()
        if abs(o.speed - 1) > 0.001 { f.append("setpts=PTS/\(num(min(4, max(0.25, o.speed))))") }
        if let r = o.frameRate, r > 0 { f.append("fps=\(r)") }
        if o.fadeIn > 0 { f.append("fade=t=in:st=0:d=\(num(o.fadeIn))") }
        if o.fadeOut > 0, let l = length, l > o.fadeOut { f.append("fade=t=out:st=\(num(l - o.fadeOut)):d=\(num(o.fadeOut))") }
        return f
    }

    static func audioCodec(_ format: String, _ q: ConvertQuality, _ enc: Encoders, _ kbps: Int? = nil) throws -> [String] {
        func b(_ best: String, _ bal: String, _ small: String) -> String { kbps.map { "\($0)k" } ?? rate(q, best, bal, small) }
        switch format {
        case "mp3", "avi":
            if let k = kbps { return ["-c:a", "libmp3lame", "-b:a", "\(min(320, max(32, k)))k"] }
            return ["-c:a", "libmp3lame", "-q:a", rate(q, "0", "2", "6")]
        case "flv" where !enc.hasH264: return ["-c:a", "libmp3lame", "-ar", "44100", "-b:a", b("192k", "128k", "96k")]
        case "m4a", "m4r", "mp4", "mov", "mkv", "3gp", "flv":
            // The Mac's own AAC encoder when ffmpeg has it (better at low rates), else ffmpeg's.
            return ["-c:a", enc.has("aac_at") ? "aac_at" : "aac", "-b:a", b("256k", "160k", "96k")]
        case "wav": return ["-c:a", "pcm_s16le"]
        case "aiff": return ["-c:a", "pcm_s16be"]
        case "flac": return ["-c:a", "flac"]
        case "wma", "wmv": return ["-c:a", "wmav2", "-b:a", b("192k", "128k", "64k")]
        case "ac3": return ["-c:a", "ac3", "-b:a", b("448k", "384k", "192k")]
        case "ogg":
            if let k = kbps { return ["-c:a", "vorbis", "-strict", "-2", "-ac", "2", "-b:a", "\(min(320, max(64, k)))k"] }
            return ["-c:a", "vorbis", "-strict", "-2", "-ac", "2", "-q:a", rate(q, "8", "5", "3")]
        case "opus", "webm": return ["-c:a", "opus", "-strict", "-2", "-ar", "48000", "-ac", "2", "-b:a", b("192k", "128k", "64k")]
        default: throw ConvertError("Sound can't be saved as \(format.uppercased())")
        }
    }

    static func videoCodec(_ format: String, hevc: Bool, _ q: ConvertQuality, _ enc: Encoders, _ kbps: Int?) throws -> [String] {
        func bitrate(_ k: Int) -> [String] { ["-b:v", "\(k)k", "-maxrate", "\(k * 3 / 2)k", "-bufsize", "\(k * 2)k"] }
        let r = rate(q, "8M", "4M", "1500k")
        if hevc {
            guard let h = enc.hevc else { throw ConvertError("This Mac's ffmpeg has no H.265 encoder; choose MP4 (H.264)") }
            if h == "libx265" { return ["-c:v", h, "-tag:v", "hvc1"] + (kbps.map(bitrate) ?? ["-crf", rate(q, "22", "26", "30")]) + ["-preset", "medium", "-pix_fmt", "yuv420p"] }
            return ["-c:v", h, "-tag:v", "hvc1"] + (kbps.map(bitrate) ?? ["-b:v", rate(q, "5M", "2500k", "1M")]) + ["-pix_fmt", "yuv420p"]
        }
        switch format {
        case "webm":
            return ["-c:v", "libvpx-vp9"] + (kbps.map(bitrate) ?? ["-b:v", "0", "-crf", rate(q, "28", "33", "40")]) + ["-row-mt", "1", "-deadline", "good", "-cpu-used", "4", "-pix_fmt", "yuv420p"]
        case "avi": return ["-c:v", "mpeg4", "-vtag", "xvid"] + (kbps.map(bitrate) ?? ["-q:v", rate(q, "2", "4", "7")]) + ["-pix_fmt", "yuv420p"]
        case "wmv": return ["-c:v", "wmv2", "-b:v", kbps.map { "\($0)k" } ?? r, "-pix_fmt", "yuv420p"]
        case "flv" where !enc.hasH264: return ["-c:v", "flv"] + (kbps.map(bitrate) ?? ["-q:v", rate(q, "2", "5", "9")]) + ["-pix_fmt", "yuv420p"]
        default: break
        }
        switch enc.mainVideo {
        case "libx264": return ["-c:v", "libx264", "-preset", "medium"] + (kbps.map(bitrate) ?? ["-crf", rate(q, "18", "22", "28")]) + ["-pix_fmt", "yuv420p"]
        case "mpeg4": return ["-c:v", "mpeg4"] + (kbps.map(bitrate) ?? ["-q:v", rate(q, "2", "4", "7")]) + ["-pix_fmt", "yuv420p"]
        case let main: return ["-c:v", main] + (kbps.map(bitrate) ?? ["-b:v", r]) + ["-pix_fmt", "yuv420p"]
        }
    }

    static func bitrates(_ mb: Double?, _ length: Double?, video: Bool, audio: Bool) -> (video: Int, audio: Int)? {
        guard let mb, mb > 0, let l = length, l > 0.5 else { return nil }
        let total = mb * 8 * 1024 * 1024 / 1000 / l * 0.96
        guard total.isFinite, total < 1e9 else { return nil }  // a size no file can have
        if !video { return (0, Int(min(320, max(32, total)))) }
        let a = !audio ? 0 : total < 400 ? 64 : total < 1500 ? 96 : 128
        return (Int(max(80, total - Double(a))), a)
    }

    static func resultLength(_ action: ConvertAction, _ o: ConvertOptions, _ infos: [MediaInfo]) -> Double? {
        if action == .join { return infos.allSatisfy { $0.duration != nil } ? infos.reduce(0) { $0 + ($1.duration ?? 0) } : nil }
        guard let whole = infos.first?.duration else { return nil }
        if action == .addSound, infos.count > 1, let s = infos[1].duration, s < whole { return s }
        let from = o.start ?? 0
        let to = o.end.map { min($0, whole) } ?? whole
        return to > from ? to - from : nil
    }

    /// Overlays drawn on the picture, made by the Mac itself (text as a picture with a transparent background).
    struct Overlays {
        var logo: String?           // a picture input, placed in a corner
        var subtitleList: String?   // a concat list of subtitle pictures, shown at their times
    }

    /// The ffmpeg command for a media job (see the Windows/Linux Converter for the same rules).
    static func arguments(_ action: ConvertAction, _ inputs: [String], output: String, _ o: ConvertOptions, _ enc: Encoders,
                          _ infos: [MediaInfo], overlays: Overlays = Overlays()) throws -> [String] {
        guard let first = inputs.first else { throw ConvertError("Add a file to convert") }
        let format = (output as NSString).pathExtension.lowercased()
        let hevc = o.format.lowercased() == "mp4-hevc"
        let kind = Converter.kind(first)
        let info = infos.first ?? MediaInfo()
        var a = ["-hide_banner", "-nostdin", "-n", "-loglevel", "error", "-progress", "pipe:1", "-nostats"]
        let logoSize = { (size: (w: Int, h: Int)) -> String in "[1:v:0]scale=\(max(16, size.w / 5)):-1,format=rgba,colorchannelmixer=aa=0.85[logo]" }

        if action != .frames && (pictureFormats.contains(format) || (format == "gif" && kind == .image)) {
            if kind == .image && (first as NSString).pathExtension.lowercased() != "gif" { a += ["-f", "image2", "-pattern_type", "none"] }
            a += ["-i", fileArg(first)]
            let cap: Int? = action == .compress ? shrinkPictureWidth(o) : nil
            let size = finalSize(o, info, cap)
            var f = pictureFilters(o, cap)
            var tail = [String]()
            if format == "ico" { tail.append("scale='min(256,iw)':'min(256,ih)':force_original_aspect_ratio=decrease") }
            if format == "gif" { tail.append("split[pa][pb];[pa]palettegen[pp];[pb][pp]paletteuse") }
            if let logo = overlays.logo {
                a += ["-i", fileArg(logo)]
                let (x, y) = place(o.corner, Swift.max(8, size.h / 40))
                if f.isEmpty { f = ["null"] }
                a += ["-filter_complex", "[0:v:0]\(f.joined(separator: ","))[base];\(logoSize(size));[base][logo]overlay=x=\(x):y=\(y)\(tail.isEmpty ? "" : "," + tail.joined(separator: ","))[v]", "-map", "[v]"]
            } else if !(f + tail).isEmpty { a += ["-vf", (f + tail).joined(separator: ",")] }
            a += ["-frames:v", "1"]
            let q = o.quality, shrink = action == .compress
            switch format {
            case "jpg": a += ["-c:v", "mjpeg", "-q:v", shrink ? rate(q, "5", "10", "16") : rate(q, "2", "4", "10"), "-pix_fmt", "yuvj420p", "-f", "image2", "-update", "1"]
            case "png": a += ["-c:v", "png", "-f", "image2", "-update", "1"]
            case "bmp": a += ["-c:v", "bmp", "-f", "image2", "-update", "1"]
            case "tiff": a += ["-c:v", "tiff", "-f", "image2", "-update", "1"]
            case "webp": a += ["-c:v", "libwebp", "-quality", shrink ? rate(q, "75", "60", "45") : rate(q, "92", "80", "60"), "-f", "webp"]
            case "ico": a += ["-c:v", "png", "-pix_fmt", "rgba", "-f", "ico"]
            default: a += ["-f", "gif"]
            }
            return a + [fileArg(output)]
        }

        if action == .join {
            guard inputs.count >= 2 else { throw ConvertError("Choose at least two files to join") }
            for i in inputs { a += ["-i", fileArg(i)] }
            let all = inputs.indices.map { $0 < infos.count ? infos[$0] : info }
            let video = muxable.contains(format) && all.allSatisfy(\.hasVideo)
            let audio = all.allSatisfy(\.hasAudio) && !o.mute
            guard video || audio else { throw ConvertError("These files can't be joined: some have no sound and some no picture") }
            let w = Swift.max(2, info.width / 2 * 2), h = Swift.max(2, info.height / 2 * 2)
            var graph = [String](), chain = ""
            for i in inputs.indices {
                if video { graph.append("[\(i):v:0]scale=\(w):\(h):force_original_aspect_ratio=decrease,pad=\(w):\(h):(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30[v\(i)]"); chain += "[v\(i)]" }
                if audio { graph.append("[\(i):a:0]aresample=48000,aformat=channel_layouts=stereo[a\(i)]"); chain += "[a\(i)]" }
            }
            graph.append("\(chain)concat=n=\(inputs.count):v=\(video ? 1 : 0):a=\(audio ? 1 : 0)\(video ? "[v]" : "")\(audio ? "[a]" : "")")
            a += ["-filter_complex", graph.joined(separator: ";")]
            let bits = bitrates(o.targetSizeMB, resultLength(action, o, all), video: video, audio: audio)
            if video { a += ["-map", "[v]"]; a += try videoCodec(format, hevc: hevc, o.quality, enc, bits?.video) }
            if audio { a += ["-map", "[a]"]; a += try audioCodec(format, o.quality, enc, bits?.audio) }
            return a + container(format) + [fileArg(output)]
        }

        if action == .addSound {
            guard inputs.count == 2 else { throw ConvertError("Choose a video and a sound file") }
            let sound = infos.count > 1 ? infos[1] : MediaInfo()
            a += ["-i", fileArg(inputs[0]), "-i", fileArg(inputs[1]), "-map", "0:v:0", "-map", "1:a:0"]
            if canCopyVideo(format, info) && !hevc { a += ["-c:v", "copy"] } else { a += try videoCodec(format, hevc: hevc, o.quality, enc, nil) }
            if canCopyAudio(format, sound) { a += ["-c:a", "copy"] } else { a += try audioCodec(format, o.quality, enc) }
            return a + ["-shortest"] + container(format) + [fileArg(output)]
        }

        let trimmed = o.start != nil || o.end != nil
        // Recordings (.ts, .mpg) have no index, so ffmpeg may land between two full pictures and lose the first seconds: it
        // starts a little earlier there, and what comes before the part is cut away again.
        let noIndex = ["ts", "m2ts", "mts", "mpg", "mpeg", "vob"].contains((first as NSString).pathExtension.lowercased())
        let ahead = noIndex && !soundFormats.contains(format) ? Swift.min(o.start ?? 0, 12) : 0
        // Changing the times makes ffmpeg forget the frame rate, and the MPEG-4 encoder can't work with a recording's fine clock.
        let steady = noIndex ? info.frameRate.map { ",fps=\($0)" } ?? "" : ""
        let part = "trim=start=\(num(ahead))" + (o.end.map { ":end=\(num($0 - (o.start ?? 0) + ahead))" } ?? "")
        let skipPicture = ahead > 0 ? ["\(part),setpts=PTS-\(num(ahead))/TB\(steady)"] : []
        let skipSound = ahead > 0 ? ["a\(part),asetpts=PTS-\(num(ahead))/TB"] : []
        if let s = o.start, s > ahead { a += ["-ss", num(s - ahead)] }
        if let e = o.end { a += ["-to", num(e)] }
        if format == "m4r" && o.end == nil { a += ["-t", "40"] }
        // Old formats (MPEG, some AVI) leave times out that MKV and MP4 need when the video is copied as it is.
        if muxable.contains(format) { a += ["-fflags", "+genpts"] }
        a += ["-i", fileArg(first)]
        let shrinking = action == .compress && o.targetSizeMB == nil
        // Making smaller: light keeps the "balanced" quality, medium and strong use the "small" one (strong also at a lower size).
        let quality = shrinking ? (o.quality == .best ? ConvertQuality.balanced : .small) : o.quality
        let shrinkSound: Int? = shrinking && o.quality == .small ? 64 : nil
        var length = resultLength(action, o, infos)
        if let l = length, abs(o.speed - 1) > 0.001 { length = l / min(4, max(0.25, o.speed)) }
        if format == "m4r", let l = length, l > 40 { length = 40 }

        if action == .frames {
            let f = skipPicture + ["fps=1/\(num(Swift.max(0.04, o.frameEvery)))"] + pictureFilters(o)
            return a + ["-vf", f.joined(separator: ","), "-c:v", "mjpeg", "-q:v", rate(o.quality, "2", "3", "6"), "-pix_fmt", "yuvj420p", "-f", "image2", fileArg(output)]
        }
        if format == "gif" {
            var f = skipPicture + ["fps=\(o.frameRate.map { Swift.min(30, $0) } ?? 12)"] + pictureFilters(o, 480)
            if abs(o.speed - 1) > 0.001 { f.append("setpts=PTS/\(num(min(4, max(0.25, o.speed))))") }
            f.append("split[pa][pb];[pa]palettegen[pp];[pb][pp]paletteuse")
            return a + ["-an", "-vf", f.joined(separator: ","), "-loop", "0", "-f", "gif", fileArg(output)]
        }
        if soundFormats.contains(format) {
            if !info.hasAudio && info.duration != nil { throw ConvertError("This file has no sound") }
            if o.mute { throw ConvertError("“Remove the sound” leaves nothing to save as sound") }
            a += ["-vn", "-map", "0:a:0"]
            let af = soundFilters(o, length)
            if !af.isEmpty { a += ["-af", af.joined(separator: ",")] }
            a += try audioCodec(format, quality, enc, bitrates(o.targetSizeMB, length, video: false, audio: true)?.audio ?? shrinkSound)
            if let c = o.channels { a += ["-ac", "\(c)"] }
            if format == "m4r" { a += ["-f", "ipod"] }
            if format == "wma" { a += ["-f", "asf"] }
            return a + [fileArg(output)]
        }
        guard muxable.contains(format) else { throw ConvertError("Can't make \(format.uppercased()) from this file") }

        let defaultMax: Int? = shrinking ? shrinkVideoWidth(o) : format == "3gp" ? 640 : nil
        let size = finalSize(o, info, defaultMax)
        let picture = skipPicture + pictureFilters(o, defaultMax)
        var timing = timeFilters(o, length)
        if abs(o.speed - 1) > 0.001, (o.frameRate ?? 0) <= 0 { timing[0] += steady }
        let sounds = o.mute ? [] : skipSound + soundFilters(o, length)
        let softSubs = o.subtitles != nil && !o.burnSubtitles && ["mp4", "mov", "mkv", "webm"].contains(format)
        var next = 1
        var logoInput: Int?, subsPictures: Int?, subsInput: Int?
        if let logo = overlays.logo { a += ["-i", fileArg(logo)]; logoInput = next; next += 1 }
        if let list = overlays.subtitleList { a += ["-f", "concat", "-i", list]; subsPictures = next; next += 1 }
        if softSubs, let s = o.subtitles {
            // The subtitles keep to the picture when only a part is kept.
            if let from = o.start { a += ["-ss", num(from)] }
            if let to = o.end { a += ["-to", num(to)] }
            a += ["-i", fileArg(s)]
            subsInput = next
            next += 1
        }

        let unchanged = picture.isEmpty && timing.isEmpty && sounds.isEmpty && logoInput == nil && subsPictures == nil && o.targetSizeMB == nil && o.channels == nil
        let canCopy = (!info.hasVideo || canCopyVideo(format, info)) && (!info.hasAudio || canCopyAudio(format, info))
        if action == .convert && !trimmed && unchanged && quality != .small && canCopy && (!hevc || info.videoCodec == "hevc") {
            a += ["-map", "0:v:0?"]
            if !o.mute { a += ["-map", "0:a:0?"] }
            if let s = subsInput { a += ["-map", "\(s):s:0"] }
            a += ["-c", "copy"]
            if o.mute { a.append("-an") }
            if hevc { a += ["-tag:v", "hvc1"] }
            return a + subtitleCodec(format, subsInput != nil) + container(format) + [fileArg(output)]
        }

        let hasVideo = info.hasVideo || info.duration == nil
        let hasAudio = (info.hasAudio || info.duration == nil) && !o.mute
        let bits = bitrates(o.targetSizeMB, length, video: hasVideo, audio: hasAudio)
        if hasVideo {
            if logoInput != nil || subsPictures != nil {
                var g = ["[0:v:0]\(picture.isEmpty ? "null" : picture.joined(separator: ","))[s0]"]
                var last = "s0"
                if let s = subsPictures {
                    g.append("[\(s):v:0]format=rgba[subs]")
                    g.append("[\(last)][subs]overlay=x=(W-w)/2:y=H-h-\(Swift.max(10, size.h / 14)):eof_action=pass[s1]")
                    last = "s1"
                }
                if let l = logoInput {
                    let (x, y) = place(o.corner, Swift.max(8, size.h / 40))
                    g.append("[\(l):v:0]scale=\(Swift.max(16, size.w / 5)):-1,format=rgba,colorchannelmixer=aa=0.85[logo]")
                    g.append("[\(last)][logo]overlay=x=\(x):y=\(y):eof_action=repeat[s2]")
                    last = "s2"
                }
                g.append("[\(last)]\(timing.isEmpty ? "null" : timing.joined(separator: ","))[v]")
                if hasAudio { g.append("[0:a:0]\(sounds.isEmpty ? "anull" : sounds.joined(separator: ","))[a]") }
                a += ["-filter_complex", g.joined(separator: ";"), "-map", "[v]"]
                if hasAudio { a += ["-map", "[a]"] }
            } else {
                a += ["-map", "0:v:0?"]
                if hasAudio { a += ["-map", "0:a:0?"] }
                let chain = picture + timing
                if !chain.isEmpty { a += ["-vf", chain.joined(separator: ",")] }
                if hasAudio && !sounds.isEmpty { a += ["-af", sounds.joined(separator: ",")] }
            }
            a += try videoCodec(format, hevc: hevc, quality, enc, bits?.video)
        } else if hasAudio {
            a += ["-map", "0:a:0?"]
            if !sounds.isEmpty { a += ["-af", sounds.joined(separator: ",")] }
        }
        if let s = subsInput { a += ["-map", "\(s):s:0"] }
        if hasAudio { a += try audioCodec(format, quality, enc, (bits?.audio ?? 0) > 0 ? bits?.audio : nil) } else { a.append("-an") }
        if hasAudio, let c = o.channels { a += ["-ac", "\(c)"] }
        return a + subtitleCodec(format, subsInput != nil) + container(format) + [fileArg(output)]
    }

    static func subtitleCodec(_ format: String, _ soft: Bool) -> [String] {
        guard soft else { return [] }
        switch format { case "mp4", "mov": return ["-c:s", "mov_text"]; case "webm": return ["-c:s", "webvtt"]; default: return ["-c:s", "subrip"] }
    }

    static func container(_ format: String) -> [String] {
        switch format {
        case "mp4", "mov": return ["-movflags", "+faststart"]
        case "wmv": return ["-f", "asf"]
        case "3gp": return ["-f", "3gp"]
        default: return []
        }
    }

    // ---- text drawn by the Mac ----

    /// White text with a dark outline on a transparent picture, as a PNG.
    static func textPicture(_ text: String, height: Int, to path: String) -> Bool {
        let size = CGFloat(max(12, height))
        let shadow = NSShadow()
        shadow.shadowColor = NSColor.black.withAlphaComponent(0.8)
        shadow.shadowBlurRadius = size / 8
        let style = NSMutableParagraphStyle()
        style.alignment = .center
        let attributes: [NSAttributedString.Key: Any] = [
            .font: NSFont.systemFont(ofSize: size, weight: .semibold), .foregroundColor: NSColor.white,
            .strokeColor: NSColor.black, .strokeWidth: -2.5, .shadow: shadow, .paragraphStyle: style,
        ]
        let string = NSAttributedString(string: text, attributes: attributes)
        let bounds = string.boundingRect(with: NSSize(width: 4000, height: 4000), options: [.usesLineFragmentOrigin])
        let w = Int(ceil(bounds.width + size)), h = Int(ceil(bounds.height + size / 2))
        guard w > 0, h > 0, let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: w, pixelsHigh: h, bitsPerSample: 8, samplesPerPixel: 4,
                                                      hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
              let context = NSGraphicsContext(bitmapImageRep: rep) else { return false }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = context
        string.draw(with: NSRect(x: size / 2, y: size / 4, width: bounds.width, height: bounds.height), options: [.usesLineFragmentOrigin])
        NSGraphicsContext.restoreGraphicsState()
        guard let png = rep.representation(using: .png, properties: [:]) else { return false }
        return FileManager.default.createFile(atPath: path, contents: png)
    }

    /// A list of pictures for ffmpeg's concat reader: each subtitle for its time, an empty picture between them.
    static func subtitlePictures(_ cues: [SubtitleCue], offset: Double, height: Int, work: String) throws -> String {
        let blank = (work as NSString).appendingPathComponent("blank.png")
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: 2, pixelsHigh: 2, bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true,
                                         isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
              let png = rep.representation(using: .png, properties: [:]) else { throw ConvertError("The subtitles could not be drawn") }
        FileManager.default.createFile(atPath: blank, contents: png)
        var list = "ffconcat version 1.0\n", at = 0.0, n = 0
        for cue in cues {
            let a = max(0, cue.start - offset), b = cue.end - offset
            guard b > at else { continue }
            if a > at { list += "file blank.png\nduration \(num(a - at))\n" }
            n += 1
            let name = "s\(n).png"
            guard textPicture(cue.text, height: height, to: (work as NSString).appendingPathComponent(name)) else { throw ConvertError("The subtitles could not be drawn") }
            list += "file \(name)\nduration \(num(b - max(a, at)))\n"
            at = b
        }
        list += "file blank.png\nduration 1\nfile blank.png\n"
        let path = (work as NSString).appendingPathComponent("subtitles.txt")
        try list.write(toFile: path, atomically: true, encoding: .utf8)
        return "subtitles.txt"
    }

    // ---- running ----

    static func run(_ tool: String, _ args: [String], workDir: String? = nil) -> (code: Int32, output: String, error: String) {
        let p = Process(), out = Pipe(), err = Pipe()
        p.executableURL = URL(fileURLWithPath: tool)
        p.arguments = args
        if let workDir { p.currentDirectoryURL = URL(fileURLWithPath: workDir) }
        p.standardOutput = out; p.standardError = err
        guard (try? p.run()) != nil else { return (-1, "", "") }
        let errors = DataBox()
        let group = DispatchGroup()
        group.enter()
        DispatchQueue.global().async { errors.data = err.fileHandleForReading.readDataToEndOfFile(); group.leave() }
        let output = out.fileHandleForReading.readDataToEndOfFile()
        group.wait()
        p.waitUntilExit()
        return (p.terminationStatus, String(decoding: output, as: UTF8.self), String(decoding: errors.data, as: UTF8.self))
    }

    /// Runs a media job with progress; stops when cancelled. Throws with ffmpeg's last error line when it fails.
    static func runMedia(_ ffmpeg: String, _ args: [String], length: Double?, workDir: String, job: ConverterJob) throws {
        let p = Process(), out = Pipe(), err = Pipe()
        p.executableURL = URL(fileURLWithPath: ffmpeg)
        p.arguments = args
        p.currentDirectoryURL = URL(fileURLWithPath: workDir)
        p.standardOutput = out; p.standardError = err
        do { try p.run() } catch { throw ConvertError("The converter could not start") }
        job.process = p
        let errors = DataBox()
        let group = DispatchGroup()
        group.enter()
        DispatchQueue.global().async { errors.data = err.fileHandleForReading.readDataToEndOfFile(); group.leave() }
        var pending = ""
        while true {
            let chunk = out.fileHandleForReading.availableData
            if chunk.isEmpty { break }
            pending += String(decoding: chunk, as: UTF8.self)
            while let nl = pending.firstIndex(of: "\n") {
                let line = String(pending[..<nl]); pending = String(pending[pending.index(after: nl)...])
                if let t = parseProgress(line), let l = length, l > 0 { job.report(min(1, max(0, t / l))) }
                else if line == "progress=end" { job.report(1) }
            }
        }
        group.wait()
        p.waitUntilExit()
        job.process = nil
        if job.cancelRequested { throw CancellationError() }
        if p.terminationStatus != 0 {
            let last = String(decoding: errors.data, as: UTF8.self).split(separator: "\n").map { $0.trimmingCharacters(in: .whitespaces) }.last { !$0.isEmpty }
            throw ConvertError(last.map { "The file could not be converted: \($0)" } ?? "The file could not be converted")
        }
    }

    static func route(_ action: ConvertAction, _ input: String, _ format: String) -> ConvertAction {
        guard action == .convert else { return action }
        switch (kind(input), format.lowercased()) {
        case (.pdf, "txt"): return .pdfToText
        case (.pdf, "docx"): return .pdfToWord
        case (.pdf, "xlsx"): return .pdfToExcel
        case (.image, "pdf"): return .imagesToPdf
        case (.document, "pdf"): return .officeToPdf
        default: return action
        }
    }

    /// A file's own format, or the closest one the Converter can write (a part of a .ts or .mpg is saved as MP4).
    static func ownFormat(_ input: String) -> String {
        let ext = (input as NSString).pathExtension.lowercased()
        switch kind(input) {
        case .video: return muxable.contains(ext) ? ext : ext == "asf" ? "wmv" : "mp4"
        case .audio: return soundFormats.contains(ext) ? ext : ext == "aif" ? "aiff" : ext == "oga" ? "ogg" : "m4a"
        default: return ext
        }
    }

    static func resultFormat(_ action: ConvertAction, _ input: String, _ o: ConvertOptions) throws -> (format: String, suffix: String?) {
        let ext = (input as NSString).pathExtension.lowercased()
        switch action {
        case .compress:
            switch kind(input) {
            case .video: return (muxable.contains(ext) ? ext : "mp4", "(small)")
            case .audio: return (["mp3", "m4a", "ogg", "opus"].contains(ext) ? ext : "mp3", "(small)")
            case .image: return (["jpg", "webp"].contains(ext) ? ext : ext == "jpeg" ? "jpg" : "jpg", "(small)")
            case .pdf: return ("pdf", "(small)")
            case .document where shrinkableDocuments.contains(ext): return (ext, "(small)")
            case .document: throw ConvertError("Only Word, Excel and PowerPoint files (DOCX, XLSX, PPTX) and OpenDocument files can be made smaller. Save older files in the new format first.")
            default: throw ConvertError("Only videos, sounds, pictures, PDFs and Office files can be made smaller")
            }
        case .trim: return (o.format.isEmpty ? ownFormat(input) : fileExtension(o.format), "(part)")
        case .join: return (o.format.isEmpty ? (kind(input) == .audio ? "mp3" : "mp4") : fileExtension(o.format), "(joined)")
        case .addSound: return (o.format.isEmpty ? (muxable.contains(ext) ? ext : "mp4") : fileExtension(o.format), "(new sound)")
        case .pdfMerge: return ("pdf", "(merged)")
        case .pdfPages: return ("pdf", "(pages)")
        case .pdfToText: return ("txt", nil)
        case .pdfToWord: return ("docx", nil)
        case .pdfToExcel: return ("xlsx", nil)
        case .imagesToPdf, .officeToPdf: return ("pdf", nil)
        case .pdfPagesAsPictures: return ("", "pages")
        case .pdfSplit: return ("", "pages")
        case .frames: return ("", "frames")
        case .convert: return (fileExtension(o.format), nil)
        case .pdfDelete, .pdfInsert: return ("pdf", "(edited)")
        case .combine: return (o.format.lowercased() == "docx" ? "docx" : "pdf", "(combined)")
        case .cut: return (o.format.isEmpty ? ownFormat(input) : fileExtension(o.format), "(edited)")
        case .splitMedia: return ("", "parts")
        }
    }

    // ---- times, parts and page ranges ----

    /// "90", "1:30" or "1:02:03.5" as seconds; empty or unreadable = nil.
    static func parseTime(_ text: String?) -> Double? {
        let parts = (text ?? "").trimmingCharacters(in: .whitespaces).replacingOccurrences(of: ",", with: ".").split(separator: ":", omittingEmptySubsequences: false).map(String.init)
        guard (1...3).contains(parts.count), !parts[0].isEmpty else { return nil }
        var total = 0.0
        // "inf" and "nan" read as numbers too; neither is a time (an endless one would stop the app when turned into a count).
        for p in parts { guard let v = Double(p), v >= 0, v.isFinite else { return nil }; total = total * 60 + v }
        return total.isFinite && total < 36_000_000 ? total : nil
    }

    /// Times from "1:30, 5:00 10:15", in order, each once.
    static func parseTimes(_ text: String?) throws -> [Double] {
        var list = [Double]()
        for part in (text ?? "").split(whereSeparator: { $0 == "," || $0 == ";" || $0 == " " || $0 == "\n" }).map(String.init) where !part.isEmpty {
            guard let t = parseTime(part) else { throw ConvertError("“\(part)” is not a time like 1:30") }
            if !list.contains(t) { list.append(t) }
        }
        return list.sorted()
    }

    /// The parts to keep: the given ones (clipped, overlaps merged, in time order), or with remove, what is left once they are taken out.
    static func keepSegments(_ parts: [MediaPart], remove: Bool, whole: Double) -> [MediaPart] {
        var merged = [MediaPart]()
        for p in parts.map({ MediaPart(start: max(0, $0.start), end: min(whole, $0.end)) }).filter({ $0.end - $0.start >= 0.1 }).sorted(by: { $0.start < $1.start }) {
            if let last = merged.last, p.start <= last.end { merged[merged.count - 1].end = max(last.end, p.end) } else { merged.append(p) }
        }
        guard remove else { return merged }
        var keep = [MediaPart](), at = 0.0
        for p in merged { if p.start - at >= 0.1 { keep.append(MediaPart(start: at, end: p.start)) }; at = p.end }
        if whole - at >= 0.1 { keep.append(MediaPart(start: at, end: whole)) }
        return keep
    }

    /// Pieces of the whole: every so many minutes, or starting at the given times.
    static func splitSegments(whole: Double, minutes: Double, at: [Double]) throws -> [MediaPart] {
        var cuts = [Double]()
        if !at.isEmpty { cuts = at.filter { $0 > 0 && $0 < whole } }
        else if minutes > 0 {
            let step = minutes * 60
            guard step >= 1 else { throw ConvertError("Pieces must be at least a second long") }
            guard whole / step <= 1000 else { throw ConvertError("That would make more than 1000 pieces") }
            var t = step
            while t < whole - 0.5 { cuts.append(t); t += step }
        }
        var pieces = [MediaPart](), from = 0.0
        for c in Array(Set(cuts)).sorted() { if c - from >= 0.1 { pieces.append(MediaPart(start: from, end: c)) }; from = c }
        if pieces.isEmpty { return [] }
        pieces.append(MediaPart(start: from, end: whole))
        return pieces
    }

    /// Page numbers per file for pdfSplit: every n pages, or one file per range ("1-3, 4-6, 8-"), or one per page.
    static func ranges(_ text: String?, every: Int, count: Int) throws -> [[Int]] {
        if every > 0 { return stride(from: 1, through: count, by: every).map { Array($0...min(count, $0 + every - 1)) } }
        let typed = (text ?? "").split(whereSeparator: { $0 == "," || $0 == ";" }).map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        if typed.isEmpty { return (1...max(1, count)).map { [$0] } }
        return try typed.map { try pages($0, count: count) }
    }

    /// Does one job; returns the result's path (a folder for frames and split pages).
    static func convert(_ job: ConverterJob) throws -> String { try convert(job, job.inputs, job.action, job.options) }

    static func convert(_ job: ConverterJob, _ inputs: [String], _ requested: ConvertAction, _ o: ConvertOptions) throws -> String {
        for i in inputs where !FileManager.default.fileExists(atPath: i) { throw ConvertError("\((i as NSString).lastPathComponent) is no longer there") }
        let action = route(requested, inputs[0], o.format)
        let (format, suffix) = try resultFormat(action, inputs[0], o)
        if let f = o.folder { try? FileManager.default.createDirectory(atPath: f, withIntermediateDirectories: true) }
        switch action {
        case .pdfMerge, .pdfToText, .pdfToWord, .pdfToExcel, .imagesToPdf, .pdfSplit, .pdfPages, .pdfPagesAsPictures, .officeToPdf,
             .pdfDelete, .pdfInsert, .combine:
            return try DocumentTools.run(action, inputs, o, output: outputPath(inputs[0], ext: format, folder: o.folder, suffix: suffix), job: job)
        case .compress where [.pdf, .document].contains(kind(inputs[0])):
            return try DocumentTools.shrink(inputs[0], o, output: outputPath(inputs[0], ext: format, folder: o.folder, suffix: suffix), job: job)
        default: break
        }
        guard let ffmpeg = FFmpeg.path else { throw ConvertError("The converter's tools are not installed yet") }
        if action == .cut || action == .splitMedia { return try pieces(job, action, inputs[0], o, ffmpeg: ffmpeg, format: format, suffix: suffix) }
        let enc = encoders(ffmpeg)
        let folderResult = action == .frames
        var final = outputPath(inputs[0], ext: format, folder: o.folder, suffix: suffix)
        let dir = (final as NSString).deletingLastPathComponent
        let temp = (dir as NSString).appendingPathComponent(folderResult ? ".\((final as NSString).lastPathComponent).converting-\(UUID().uuidString)"
                                                                         : ".\(((final as NSString).lastPathComponent as NSString).deletingPathExtension).converting-\(UUID().uuidString).\(format)")
        let work = (NSTemporaryDirectory() as NSString).appendingPathComponent("nexonic-convert-\(UUID().uuidString)")
        try FileManager.default.createDirectory(atPath: work, withIntermediateDirectories: true)
        defer {
            try? FileManager.default.removeItem(atPath: temp)
            try? FileManager.default.removeItem(atPath: work)
        }
        let infos = inputs.map { probe(ffmpeg, $0) }
        // A part that starts at or after the end would be an empty, broken file.
        if let from = o.start, from > 0, let whole = infos.first?.duration, from >= whole, [.trim, .convert, .compress].contains(action) {
            func clock(_ t: Double) -> String { let s = Int(t); return s >= 3600 ? String(format: "%d:%02d:%02d", s / 3600, s / 60 % 60, s % 60) : String(format: "%d:%02d", s / 60, s % 60) }
            throw ConvertError("\((inputs[0] as NSString).lastPathComponent) is only \(clock(whole)) long; the part starts at \(clock(from))")
        }
        let video = kind(inputs[0]) == .video
        let picture = kind(inputs[0]) == .image || video
        var overlays = Overlays()
        let size = finalSize(o, infos.first ?? MediaInfo(), nil)
        // A logo and a watermark text become one picture input (the text is drawn by the Mac).
        if picture, let text = o.watermarkText?.trimmingCharacters(in: .whitespacesAndNewlines), !text.isEmpty {
            let path = (work as NSString).appendingPathComponent("text.png")
            guard textPicture(text, height: max(12, size.h / 24), to: path) else { throw ConvertError("The text could not be drawn") }
            overlays.logo = path
        }
        if picture, let logo = o.watermarkImage, !logo.isEmpty {
            guard FileManager.default.fileExists(atPath: logo) else { throw ConvertError("\((logo as NSString).lastPathComponent) is no longer there") }
            if overlays.logo != nil {
                // Both: the logo is used, with the text under it.
                let combined = (work as NSString).appendingPathComponent("mark.png")
                if let image = NSImage(contentsOfFile: logo), let textImage = NSImage(contentsOfFile: overlays.logo!), combine(image, textImage, to: combined) {
                    overlays.logo = combined
                } else { overlays.logo = logo }
            } else { overlays.logo = logo }
        }
        if video, let subs = o.subtitles, !subs.isEmpty, o.burnSubtitles || !["mp4", "mov", "mkv", "webm"].contains(format) {
            let cues = parseSubtitles((try? String(contentsOfFile: subs, encoding: .utf8)) ?? (try? String(contentsOfFile: subs, encoding: .isoLatin1)) ?? "")
            if cues.isEmpty { throw ConvertError("\((subs as NSString).lastPathComponent) has no subtitles this converter can read (SRT, VTT or ASS)") }
            overlays.subtitleList = try subtitlePictures(cues, offset: o.start ?? 0, height: max(14, size.h / 18), work: work)
        }
        var options = o
        if overlays.subtitleList != nil { options.subtitles = nil }
        if folderResult { try FileManager.default.createDirectory(atPath: temp, withIntermediateDirectories: true) }
        let target = folderResult ? (temp.replacingOccurrences(of: "%", with: "%%") as NSString).appendingPathComponent(
            ((inputs[0] as NSString).lastPathComponent as NSString).deletingPathExtension.replacingOccurrences(of: "%", with: "%%") + " %04d.jpg") : temp
        var length = resultLength(action, o, infos)
        if let l = length, abs(o.speed - 1) > 0.001 { length = l / min(4, max(0.25, o.speed)) }
        var args = try arguments(action, inputs, output: target, options, enc, infos, overlays: overlays)
        do { try runMedia(ffmpeg, args, length: length, workDir: work, job: job) }
        catch is ConvertError where args.contains("h264_videotoolbox") || args.contains("hevc_videotoolbox") {
            // The Mac's own encoder refused (an unusual size, or busy): use the next one.
            try? FileManager.default.removeItem(atPath: temp)
            if folderResult { try FileManager.default.createDirectory(atPath: temp, withIntermediateDirectories: true) }
            args = try arguments(action, inputs, output: target, options, enc.without(args.contains("hevc_videotoolbox") ? "hevc_videotoolbox" : "h264_videotoolbox"), infos, overlays: overlays)
            try runMedia(ffmpeg, args, length: length, workDir: work, job: job)
        }
        var exists: ObjCBool = false
        guard FileManager.default.fileExists(atPath: temp, isDirectory: &exists) else { throw ConvertError("The file could not be converted") }
        final = try moveToFreeName(temp) { outputPath(inputs[0], ext: format, folder: o.folder, suffix: suffix) }
        job.report(1)
        return final
    }

    /// cut (keep or take out parts, then join what is kept) and splitMedia (pieces into a folder): each piece is cut with
    /// the single-file path (so every editing option and the format apply), in a working folder, then joined or moved.
    static func pieces(_ job: ConverterJob, _ action: ConvertAction, _ input: String, _ o: ConvertOptions, ffmpeg: String, format: String, suffix: String?) throws -> String {
        guard let whole = probe(ffmpeg, input).duration else { throw ConvertError("The length of \((input as NSString).lastPathComponent) can't be read") }
        let list: [MediaPart]
        if action == .cut { list = keepSegments(o.parts, remove: o.removeParts, whole: whole) }
        else {
            let times = try parseTimes(o.splitAt)
            list = try splitSegments(whole: whole, minutes: o.splitMinutes, at: times)
        }
        if list.isEmpty { throw ConvertError(action == .cut ? "Nothing would be left: choose the parts to keep or take out" : "Choose where to split") }
        let dir = o.folder ?? (input as NSString).deletingLastPathComponent
        let work = (dir as NSString).appendingPathComponent(".nexonic-pieces-\(UUID().uuidString)")
        try FileManager.default.createDirectory(atPath: work, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(atPath: work); job.span = (0, 1) }
        let share = action == .cut && list.count > 1 ? 0.7 : 1.0
        var made = [String]()
        for (i, piece) in list.enumerated() {
            if job.cancelRequested { throw CancellationError() }
            var p = o
            p.start = piece.start > 0 ? piece.start : nil
            p.end = piece.end < whole ? piece.end : nil
            p.parts = []
            p.folder = work
            if action == .cut && list.count > 1 { p.fadeIn = 0; p.fadeOut = 0; p.targetSizeMB = nil }
            job.span = (Double(i) / Double(list.count) * share, Double(i + 1) / Double(list.count) * share)
            made.append(try convert(job, [input], .trim, p))
        }
        if action == .splitMedia {
            let stem = ((input as NSString).lastPathComponent as NSString).deletingPathExtension
            let parts = (work as NSString).appendingPathComponent("parts")
            try FileManager.default.createDirectory(atPath: parts, withIntermediateDirectories: true)
            for (i, m) in made.enumerated() {
                try FileManager.default.moveItem(atPath: m, toPath: (parts as NSString).appendingPathComponent("\(stem) - part \(i + 1).\((m as NSString).pathExtension)"))
            }
            let final = try moveToFreeName(parts) { outputPath(input, ext: "", folder: o.folder, suffix: suffix) }
            job.span = (0, 1)
            job.report(1)
            return final
        }
        var result = made[0]
        if made.count > 1 {
            var j = ConvertOptions()
            j.quality = o.quality; j.mute = o.mute; j.fadeIn = o.fadeIn; j.fadeOut = o.fadeOut; j.targetSizeMB = o.targetSizeMB
            j.folder = work
            j.format = (made[0] as NSString).pathExtension
            job.span = (share, 1)
            result = try convert(job, made, .join, j)
        }
        let target = try moveToFreeName(result) { outputPath(input, ext: (result as NSString).pathExtension, folder: o.folder, suffix: suffix) }
        job.span = (0, 1)
        job.report(1)
        return target
    }

    /// The logo with the watermark text under it, as one picture.
    static func combine(_ logo: NSImage, _ text: NSImage, to path: String) -> Bool {
        let w = max(logo.size.width, text.size.width), h = logo.size.height + text.size.height
        guard w > 0, h > 0, let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: Int(w), pixelsHigh: Int(h), bitsPerSample: 8, samplesPerPixel: 4,
                                                      hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0),
              let context = NSGraphicsContext(bitmapImageRep: rep) else { return false }
        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = context
        logo.draw(in: NSRect(x: (w - logo.size.width) / 2, y: text.size.height, width: logo.size.width, height: logo.size.height))
        text.draw(in: NSRect(x: (w - text.size.width) / 2, y: 0, width: text.size.width, height: text.size.height))
        NSGraphicsContext.restoreGraphicsState()
        guard let png = rep.representation(using: .png, properties: [:]) else { return false }
        return FileManager.default.createFile(atPath: path, contents: png)
    }
}

/// PDFs (PDFKit), Word and Excel files written directly (Office Open XML), and Office files through LibreOffice.
enum DocumentTools {
    /// "Make smaller" for a PDF or an Office file: its pictures saved again as smaller JPEGs (NexonicCore's Shrink).
    static func shrink(_ input: String, _ o: ConvertOptions, output: String, job: ConverterJob) throws -> String {
        let name = (input as NSString).lastPathComponent
        let level: ShrinkLevel = o.quality == .best ? .light : o.quality == .small ? .strong : .medium
        let size = (try? FileManager.default.attributesOfItem(atPath: input)[.size] as? NSNumber)?.int64Value ?? 0
        if size > Shrink.maxInput { throw ConvertError("\(name) is too big to make smaller here (the limit is 1 GB)") }
        guard let data = FileManager.default.contents(atPath: input) else { throw ConvertError("\(name) can't be read") }
        let result: Data
        do {
            if Converter.kind(input) == .pdf {
                result = try Shrink.pdf(data, level, pictures: Shrink.imageIO, progress: { job.report($0) }, cancelled: { job.cancelRequested })
            } else {
                result = try Shrink.office(data, level, pictures: Shrink.imageIO, progress: { job.report($0) }, cancelled: { job.cancelRequested })
            }
        } catch let e as ShrinkError {
            throw ConvertError("\(name): \(e.message)")
        }
        guard Double(result.count) <= Double(data.count) * 0.98 else {
            throw ConvertError("\(name) is already as small as it can get at this level. Try “Strong”.")
        }
        return try save(output) { (try? result.write(to: URL(fileURLWithPath: $0))) != nil }
    }

    static func run(_ action: ConvertAction, _ inputs: [String], _ o: ConvertOptions, output: String, job: ConverterJob) throws -> String {
        switch action {
        case .pdfMerge:
            guard inputs.count >= 2 else { throw ConvertError("Choose at least two PDFs to merge") }
            let merged = PDFDocument()
            for path in inputs {
                guard let doc = PDFDocument(url: URL(fileURLWithPath: path)) else { throw ConvertError("\((path as NSString).lastPathComponent) can't be read as a PDF") }
                for i in 0..<doc.pageCount { if let p = doc.page(at: i) { merged.insert(p, at: merged.pageCount) } }
            }
            return try save(output) { merged.write(to: URL(fileURLWithPath: $0)) }
        case .pdfPages:
            let doc = try open(inputs[0])
            let wanted = try Converter.pages(o.pages, count: doc.pageCount)
            let picked = PDFDocument()
            for n in wanted { if let p = doc.page(at: n - 1) { picked.insert(p, at: picked.pageCount) } }
            return try save(output) { picked.write(to: URL(fileURLWithPath: $0)) }
        case .pdfSplit:
            let doc = try open(inputs[0])
            let groups = try Converter.ranges(o.pages, every: o.splitEvery, count: doc.pageCount)
            guard doc.pageCount > 1 || groups.count > 1 else { throw ConvertError("This PDF has only one page") }
            let stem = ((inputs[0] as NSString).lastPathComponent as NSString).deletingPathExtension
            return try saveFolder(output) { folder in
                for (i, g) in groups.enumerated() {
                    if job.cancelRequested { throw CancellationError() }
                    let one = PDFDocument()
                    for n in g { if let p = doc.page(at: n - 1)?.copy() as? PDFPage { one.insert(p, at: one.pageCount) } }
                    let consecutive = zip(g, g.dropFirst()).allSatisfy { $1 == $0 + 1 }
                    let name = g.count == 1 ? "\(stem) - page \(g[0]).pdf" : consecutive ? "\(stem) - pages \(g[0])-\(g[g.count - 1]).pdf" : "\(stem) - part \(i + 1).pdf"
                    _ = one.write(to: URL(fileURLWithPath: (folder as NSString).appendingPathComponent(name)))
                    job.report(Double(i + 1) / Double(groups.count))
                }
            }
        case .pdfDelete:
            let doc = try open(inputs[0])
            guard let typed = o.pages, !typed.trimmingCharacters(in: .whitespaces).isEmpty else { throw ConvertError("Type which pages to delete, like 2, 5-7") }
            let gone = Set(try Converter.pages(typed, count: doc.pageCount))
            guard gone.count < doc.pageCount else { throw ConvertError("That would delete every page") }
            let kept = PDFDocument()
            for i in 0..<doc.pageCount where !gone.contains(i + 1) { if let p = doc.page(at: i)?.copy() as? PDFPage { kept.insert(p, at: kept.pageCount) } }
            return try save(output) { kept.write(to: URL(fileURLWithPath: $0)) }
        case .pdfInsert:
            guard inputs.count >= 2 else { throw ConvertError("Add the PDF first, then the files to put into it") }
            guard Converter.kind(inputs[0]) == .pdf else { throw ConvertError("The first file must be the PDF the pages go into") }
            let main = try open(inputs[0])
            guard (0...main.pageCount).contains(o.insertAfter) else { throw ConvertError("Page \(o.insertAfter): this PDF has \(main.pageCount) pages (0 puts them before the first page)") }
            let result = PDFDocument()
            for i in 0..<o.insertAfter { if let p = main.page(at: i)?.copy() as? PDFPage { result.insert(p, at: result.pageCount) } }
            for (i, path) in inputs.dropFirst().enumerated() {
                if job.cancelRequested { throw CancellationError() }
                let part = try asPdf(path, job: job)
                for n in 0..<part.pageCount { if let p = part.page(at: n)?.copy() as? PDFPage { result.insert(p, at: result.pageCount) } }
                job.report(Double(i + 1) / Double(inputs.count) * 0.9)
            }
            for i in o.insertAfter..<main.pageCount { if let p = main.page(at: i)?.copy() as? PDFPage { result.insert(p, at: result.pageCount) } }
            return try save(output) { result.write(to: URL(fileURLWithPath: $0)) }
        case .combine:
            guard inputs.count >= 2 else { throw ConvertError("Add at least two files to combine") }
            let result = PDFDocument()
            for (i, path) in inputs.enumerated() {
                if job.cancelRequested { throw CancellationError() }
                let part = try asPdf(path, job: job)
                for n in 0..<part.pageCount { if let p = part.page(at: n)?.copy() as? PDFPage { result.insert(p, at: result.pageCount) } }
                job.report(Double(i + 1) / Double(inputs.count) * 0.85)
            }
            if o.format.lowercased() != "docx" { return try save(output) { result.write(to: URL(fileURLWithPath: $0)) } }
            // Word keeps the layout and pictures when LibreOffice is installed (its PDF import); otherwise the text, page by page.
            let work = (NSTemporaryDirectory() as NSString).appendingPathComponent("nexonic-combine-\(UUID().uuidString)")
            try FileManager.default.createDirectory(atPath: work, withIntermediateDirectories: true)
            defer { try? FileManager.default.removeItem(atPath: work) }
            let pdf = (work as NSString).appendingPathComponent("combined.pdf")
            guard result.write(to: URL(fileURLWithPath: pdf)) else { throw ConvertError("The files could not be combined") }
            if let docx = try? pdfToWordLayout(pdf, output: output) { return docx }
            return try run(.pdfToWord, [pdf], o, output: output, job: job)
        case .pdfPagesAsPictures:
            let doc = try open(inputs[0])
            let stem = ((inputs[0] as NSString).lastPathComponent as NSString).deletingPathExtension
            return try saveFolder(output) { folder in
                for i in 0..<doc.pageCount {
                    if job.cancelRequested { throw CancellationError() }
                    guard let page = doc.page(at: i) else { continue }
                    let bounds = page.bounds(for: .mediaBox)
                    let scale: CGFloat = 2  // 144 dots per inch
                    let image = page.thumbnail(of: NSSize(width: bounds.width * scale, height: bounds.height * scale), for: .mediaBox)
                    if let tiff = image.tiffRepresentation, let rep = NSBitmapImageRep(data: tiff), let png = rep.representation(using: .png, properties: [:]) {
                        FileManager.default.createFile(atPath: (folder as NSString).appendingPathComponent("\(stem) - page \(i + 1).png"), contents: png)
                    }
                    job.report(Double(i + 1) / Double(doc.pageCount))
                }
            }
        case .pdfToText:
            let doc = try open(inputs[0])
            let text = (0..<doc.pageCount).compactMap { doc.page(at: $0)?.string }.joined(separator: "\n\n")
            guard !text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty else { throw ConvertError("This PDF has no text (it may be scanned pictures)") }
            return try save(output) { (try? text.write(toFile: $0, atomically: false, encoding: .utf8)) != nil }
        case .pdfToWord:
            let doc = try open(inputs[0])
            var body = "", any = false
            for i in 0..<doc.pageCount {
                if i > 0 { body += "<w:p><w:r><w:br w:type=\"page\"/></w:r></w:p>" }
                for line in (doc.page(at: i)?.string ?? "").components(separatedBy: .newlines) {
                    let t = line.trimmingCharacters(in: .whitespaces)
                    any = any || !t.isEmpty
                    body += t.isEmpty ? "<w:p/>" : "<w:p><w:r><w:t xml:space=\"preserve\">\(xml(t))</w:t></w:r></w:p>"
                }
            }
            guard any else { throw ConvertError("This PDF has no text (it may be scanned pictures)") }
            let files: [(String, String)] = [
                ("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>"),
                ("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>"),
                ("word/document.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>\(body)<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1134\" w:right=\"1134\" w:bottom=\"1134\" w:left=\"1134\" w:header=\"709\" w:footer=\"709\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>"),
            ]
            return try save(output) { Zip.write(files, to: $0) }
        case .pdfToExcel:
            let doc = try open(inputs[0])
            var sheets = [[[String]]]()
            for i in 0..<doc.pageCount { if let p = doc.page(at: i) { sheets.append(rows(p)) } }
            guard sheets.contains(where: { !$0.isEmpty }) else { throw ConvertError("This PDF has no text (it may be scanned pictures)") }
            if sheets.count > 200 { sheets = [sheets.flatMap { $0 + [[]] }] }
            var files: [(String, String)] = []
            let overrides = sheets.indices.map { "<Override PartName=\"/xl/worksheets/sheet\($0 + 1).xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" }.joined()
            files.append(("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>\(overrides)</Types>"))
            files.append(("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>"))
            let names = sheets.indices.map { "<sheet name=\"\(sheets.count == 1 ? "Pages" : "Page \($0 + 1)")\" sheetId=\"\($0 + 1)\" r:id=\"rId\($0 + 1)\"/>" }.joined()
            files.append(("xl/workbook.xml", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>\(names)</sheets></workbook>"))
            let rels = sheets.indices.map { "<Relationship Id=\"rId\($0 + 1)\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet\($0 + 1).xml\"/>" }.joined()
            files.append(("xl/_rels/workbook.xml.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\(rels)</Relationships>"))
            for (i, sheet) in sheets.enumerated() {
                var x = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>"
                for (r, row) in sheet.enumerated() {
                    x += "<row r=\"\(r + 1)\">"
                    for (c, v) in row.enumerated() where !v.isEmpty {
                        let at = column(c) + "\(r + 1)"
                        let chars = Array(v)
                        if let d = Double(v), d.isFinite, !(chars.count > 1 && chars[0] == "0" && chars[1] != ".") {
                            x += "<c r=\"\(at)\"><v>\(v)</v></c>"
                        } else {
                            x += "<c r=\"\(at)\" t=\"inlineStr\"><is><t xml:space=\"preserve\">\(xml(v))</t></is></c>"
                        }
                    }
                    x += "</row>"
                }
                files.append(("xl/worksheets/sheet\(i + 1).xml", x + "</sheetData></worksheet>"))
            }
            return try save(output) { Zip.write(files, to: $0) }
        case .imagesToPdf:
            let doc = PDFDocument()
            for (i, path) in inputs.enumerated() {
                guard let image = NSImage(contentsOfFile: path), let page = PDFPage(image: image) else {
                    throw ConvertError("\((path as NSString).lastPathComponent) is not a picture that can be read")
                }
                doc.insert(page, at: doc.pageCount)
                job.report(Double(i + 1) / Double(inputs.count))
            }
            return try save(output) { doc.write(to: URL(fileURLWithPath: $0)) }
        case .officeToPdf:
            return try office(inputs[0], output: output, job: job)
        default:
            throw ConvertError("Not a document task")
        }
    }

    /// A file as PDF pages: a PDF as it is, a picture on its own page, text on A4 pages, an Office file through LibreOffice.
    static func asPdf(_ path: String, job: ConverterJob) throws -> PDFDocument {
        switch Converter.kind(path) {
        case .pdf: return try open(path)
        case .image:
            guard let image = NSImage(contentsOfFile: path), let page = PDFPage(image: image) else {
                throw ConvertError("\((path as NSString).lastPathComponent) is not a picture that can be read")
            }
            let doc = PDFDocument()
            doc.insert(page, at: 0)
            return doc
        case .document:
            let work = (NSTemporaryDirectory() as NSString).appendingPathComponent("nexonic-part-\(UUID().uuidString)")
            try FileManager.default.createDirectory(atPath: work, withIntermediateDirectories: true)
            defer { try? FileManager.default.removeItem(atPath: work) }
            let target = (work as NSString).appendingPathComponent("part.pdf")
            let made: String
            if (path as NSString).pathExtension.lowercased() == "txt" { made = try textToPdf(path, output: target) }
            else { made = try office(path, output: target, job: job) }
            // Read into memory before the working folder goes.
            guard let data = FileManager.default.contents(atPath: made), let doc = PDFDocument(data: data) else { throw ConvertError("\((path as NSString).lastPathComponent) could not be made into a PDF") }
            return doc
        default:
            throw ConvertError("\((path as NSString).lastPathComponent) can't be put into a PDF (PDFs, pictures, text and Office files can)")
        }
    }

    /// A text file on A4 pages (Core Text picks a font for every language), long lines wrapped.
    static func textToPdf(_ input: String, output: String) throws -> String {
        let text = (try? String(contentsOfFile: input, encoding: .utf8)) ?? (try? String(contentsOfFile: input, encoding: .isoLatin1)) ?? ""
        let attributed = NSAttributedString(string: text.isEmpty ? " " : text, attributes: [.font: NSFont.systemFont(ofSize: 11)])
        let setter = CTFramesetterCreateWithAttributedString(attributed)
        return try save(output) { path in
            var box = CGRect(x: 0, y: 0, width: 595, height: 842)
            guard let context = CGContext(URL(fileURLWithPath: path) as CFURL, mediaBox: &box, nil) else { return false }
            var at = 0
            repeat {
                context.beginPDFPage(nil)
                let frame = CTFramesetterCreateFrame(setter, CFRange(location: at, length: 0), CGPath(rect: box.insetBy(dx: 56, dy: 56), transform: nil), nil)
                CTFrameDraw(frame, context)
                let shown = CTFrameGetVisibleStringRange(frame)
                context.endPDFPage()
                if shown.length == 0 { break }
                at += shown.length
            } while at < attributed.length
            context.closePDF()
            return true
        }
    }

    /// A PDF as a Word document that keeps its layout and pictures, with LibreOffice's PDF import.
    static func pdfToWordLayout(_ pdf: String, output: String) throws -> String {
        guard let soffice = libreOffice else { throw ConvertError("LibreOffice is not installed") }
        let work = (NSTemporaryDirectory() as NSString).appendingPathComponent("nexonic-office-\(UUID().uuidString)")
        try FileManager.default.createDirectory(atPath: work, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(atPath: work) }
        let copy = (work as NSString).appendingPathComponent("in.pdf")
        try FileManager.default.copyItem(atPath: pdf, toPath: copy)
        let profile = URL(fileURLWithPath: (work as NSString).appendingPathComponent("profile")).absoluteString
        let out = (work as NSString).appendingPathComponent("out")
        let r = Converter.run(soffice, ["--headless", "--norestore", "--nolockcheck", "--nodefault", "--nologo", "-env:UserInstallation=" + profile,
                                        "--infilter=writer_pdf_import", "--convert-to", "docx:MS Word 2007 XML", "--outdir", out, copy], workDir: work)
        let docx = (out as NSString).appendingPathComponent("in.docx")
        guard r.code == 0, FileManager.default.fileExists(atPath: docx) else { throw ConvertError("LibreOffice could not make the Word document") }
        return try save(output) { try FileManager.default.copyItem(atPath: docx, toPath: $0); return true }
    }

    static func open(_ path: String) throws -> PDFDocument {
        guard let doc = PDFDocument(url: URL(fileURLWithPath: path)) else { throw ConvertError("\((path as NSString).lastPathComponent) can't be read as a PDF") }
        if doc.isLocked { throw ConvertError("\((path as NSString).lastPathComponent) is locked with a password") }
        return doc
    }

    /// Writes through a temporary file next to the result; renamed only when complete.
    static func save(_ output: String, _ write: (String) throws -> Bool) throws -> String {
        let dir = (output as NSString).deletingLastPathComponent
        let temp = (dir as NSString).appendingPathComponent(".\((output as NSString).lastPathComponent).converting-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(atPath: temp) }
        guard try write(temp), FileManager.default.fileExists(atPath: temp) else { throw ConvertError("The result could not be saved") }
        let ext = (output as NSString).pathExtension
        return try Converter.moveToFreeName(temp) { FileManager.default.fileExists(atPath: output) ? Converter.outputPath(output, ext: ext) : output }
    }

    static func saveFolder(_ output: String, _ fill: (String) throws -> Void) throws -> String {
        let dir = (output as NSString).deletingLastPathComponent
        let temp = (dir as NSString).appendingPathComponent(".\((output as NSString).lastPathComponent).converting-\(UUID().uuidString)")
        defer { try? FileManager.default.removeItem(atPath: temp) }
        try FileManager.default.createDirectory(atPath: temp, withIntermediateDirectories: true)
        try fill(temp)
        return try Converter.moveToFreeName(temp) { FileManager.default.fileExists(atPath: output) ? Converter.outputPath(output, ext: "") : output }
    }

    static func xml(_ s: String) -> String {
        var out = ""
        for c in s.unicodeScalars {
            switch c {
            case "&": out += "&amp;"
            case "<": out += "&lt;"
            case ">": out += "&gt;"
            case "\"": out += "&quot;"
            case "'": out += "&apos;"
            default: if c.value >= 0x20 || c == "\t" { out.unicodeScalars.append(c) }
            }
        }
        return out
    }

    static func column(_ i: Int) -> String {
        var n = i + 1, s = ""
        while n > 0 { let r = (n - 1) % 26; s = String(UnicodeScalar(65 + r)!) + s; n = (n - 1) / 26 }
        return s
    }

    /// The page's words in rows and columns: words on one line form a row; a gap wider than about two letters starts a new cell.
    static func rows(_ page: PDFPage) -> [[String]] {
        let text = page.string ?? ""
        let units = text.utf16.count
        struct Word { var text: String; var left, right, bottom, top: CGFloat }
        var words = [Word](), current: Word?
        var i = 0
        for ch in text {
            let len = String(ch).utf16.count
            defer { i += len }
            if ch.isWhitespace || ch.isNewline { if let w = current { words.append(w) }; current = nil; continue }
            let b = page.characterBounds(at: i)
            if b.isEmpty || i >= units { continue }
            if var w = current {
                w.text.append(ch); w.right = max(w.right, b.maxX); w.top = max(w.top, b.maxY); w.bottom = min(w.bottom, b.minY)
                current = w
            } else { current = Word(text: String(ch), left: b.minX, right: b.maxX, bottom: b.minY, top: b.maxY) }
        }
        if let w = current { words.append(w) }
        var lines = [[Word]]()
        for w in words.sorted(by: { ($0.top + $0.bottom) > ($1.top + $1.bottom) }) {
            let h = max(1, w.top - w.bottom), mid = (w.top + w.bottom) / 2
            if let line = lines.last, abs(line.map { ($0.top + $0.bottom) / 2 }.reduce(0, +) / CGFloat(line.count) - mid) < h * 0.5 {
                lines[lines.count - 1].append(w)
            } else { lines.append([w]) }
        }
        return lines.map { line in
            var cells = [String](), cell = "", right: CGFloat?
            for w in line.sorted(by: { $0.left < $1.left }) {
                let letter = max(1, (w.right - w.left) / CGFloat(max(1, w.text.count)))
                if let r = right, w.left - r > letter * 2.2 { cells.append(cell); cell = "" }
                cell += (cell.isEmpty ? "" : " ") + w.text
                right = w.right
            }
            cells.append(cell)
            return cells
        }
    }

    /// LibreOffice's program when it is installed.
    static var libreOffice: String? {
        ["/Applications/LibreOffice.app/Contents/MacOS/soffice", "/opt/homebrew/bin/soffice", "/usr/local/bin/soffice"]
            .first { FileManager.default.isExecutableFile(atPath: $0) }
    }

    static func office(_ input: String, output: String, job: ConverterJob) throws -> String {
        if (input as NSString).pathExtension.lowercased() == "txt" { return try textToPdf(input, output: output) }
        guard let soffice = libreOffice else { throw ConvertError("To turn Office files into PDF, install LibreOffice (free) and try again") }
        let work = (NSTemporaryDirectory() as NSString).appendingPathComponent("nexonic-office-\(UUID().uuidString)")
        try FileManager.default.createDirectory(atPath: work, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(atPath: work) }
        let copy = (work as NSString).appendingPathComponent("in." + (input as NSString).pathExtension.lowercased())
        try FileManager.default.copyItem(atPath: input, toPath: copy)
        let profile = URL(fileURLWithPath: (work as NSString).appendingPathComponent("profile")).absoluteString
        let r = Converter.run(soffice, ["--headless", "--norestore", "--nolockcheck", "--nodefault", "--nologo", "-env:UserInstallation=" + profile,
                                        "--convert-to", "pdf", "--outdir", work, copy], workDir: work)
        let pdf = (work as NSString).appendingPathComponent("in.pdf")
        guard r.code == 0, FileManager.default.fileExists(atPath: pdf) else { throw ConvertError("LibreOffice could not convert this file") }
        return try save(output) { try FileManager.default.copyItem(atPath: pdf, toPath: $0); return true }
    }
}

/// Standard error read on another thread while standard output is read here (so neither pipe fills up).
final class DataBox { var data = Data() }

/// A small ZIP writer (stored entries, no compression): enough for the Word and Excel files the converter makes.
enum Zip {
    private static let table: [UInt32] = (0..<256).map { n -> UInt32 in
        var c = UInt32(n)
        for _ in 0..<8 { c = (c & 1) != 0 ? 0xEDB8_8320 ^ (c >> 1) : c >> 1 }
        return c
    }

    static func crc32(_ data: Data) -> UInt32 {
        var c: UInt32 = 0xFFFF_FFFF
        for b in data { c = table[Int((c ^ UInt32(b)) & 0xFF)] ^ (c >> 8) }
        return c ^ 0xFFFF_FFFF
    }

    static func write(_ files: [(String, String)], to path: String) -> Bool {
        var out = Data(), central = Data()
        func u16(_ v: Int, _ d: inout Data) { d.append(UInt8(v & 0xFF)); d.append(UInt8((v >> 8) & 0xFF)) }
        func u32(_ v: UInt32, _ d: inout Data) { for s in [0, 8, 16, 24] { d.append(UInt8((v >> UInt32(s)) & 0xFF)) } }
        for (name, text) in files {
            let data = Data(text.utf8), nameData = Data(name.utf8), crc = crc32(data), offset = UInt32(out.count)
            u32(0x0403_4B50, &out); u16(20, &out); u16(0x0800, &out); u16(0, &out); u16(0, &out); u16(0x21, &out)
            u32(crc, &out); u32(UInt32(data.count), &out); u32(UInt32(data.count), &out); u16(nameData.count, &out); u16(0, &out)
            out.append(nameData); out.append(data)
            u32(0x0201_4B50, &central); u16(20, &central); u16(20, &central); u16(0x0800, &central); u16(0, &central); u16(0, &central); u16(0x21, &central)
            u32(crc, &central); u32(UInt32(data.count), &central); u32(UInt32(data.count), &central); u16(nameData.count, &central)
            u16(0, &central); u16(0, &central); u16(0, &central); u16(0, &central); u32(0, &central); u32(offset, &central)
            central.append(nameData)
        }
        let start = UInt32(out.count)
        out.append(central)
        u32(0x0605_4B50, &out); u16(0, &out); u16(0, &out); u16(files.count, &out); u16(files.count, &out)
        u32(UInt32(central.count), &out); u32(start, &out); u16(0, &out)
        return FileManager.default.createFile(atPath: path, contents: out)
    }
}

/// One conversion: what it does, its state and progress (updated on the main thread for the window).
final class ConverterJob: ObservableObject, Identifiable {
    let id = UUID()
    let inputs: [String]
    let action: ConvertAction
    let options: ConvertOptions
    @Published var state = ConvertState.queued
    @Published var progress = 0.0
    @Published var output: String?
    @Published var error: String?
    var process: Process?
    private(set) var cancelRequested = false

    init(inputs: [String], action: ConvertAction, options: ConvertOptions) {
        self.inputs = inputs; self.action = action; self.options = options
    }

    var title: String {
        let name = (inputs[0] as NSString).lastPathComponent
        return inputs.count == 1 ? name : "\(name) + \(inputs.count - 1)"
    }

    var task: String {
        switch action {
        case .compress: return "Make smaller"
        case .trim: return "Cut part"
        case .join: return "Join"
        case .addSound: return "Replace the sound"
        case .frames: return "Pictures from video"
        case .pdfMerge: return "Merge PDFs"
        case .pdfSplit: return "Split PDF"
        case .pdfPages: return "Keep pages"
        case .pdfToText: return "PDF to text"
        case .pdfToWord: return "PDF to Word"
        case .pdfToExcel: return "PDF to Excel"
        case .imagesToPdf: return "Pictures to PDF"
        case .pdfPagesAsPictures: return "Pages as pictures"
        case .officeToPdf: return "Office to PDF"
        case .pdfDelete: return "Delete pages"
        case .pdfInsert: return "Insert pages"
        case .combine: return options.format == "docx" ? "Combine into Word" : "Combine into PDF"
        case .cut: return "Cut"
        case .splitMedia: return "Split into pieces"
        case .convert:
            let r = Converter.route(.convert, inputs[0], options.format)
            if r != .convert { return ConverterJob(inputs: inputs, action: r, options: options).task }
            return "→ " + Converter.fileExtension(options.format).uppercased() + (options.format == "mp4-hevc" ? " (H.265)" : "")
        }
    }

    /// The part of the whole job a step reports into (cut and split run several steps).
    var span: (Double, Double) = (0, 1)

    func report(_ p: Double) {
        let v = span.0 + min(1, max(0, p)) * (span.1 - span.0)
        DispatchQueue.main.async { if v - self.progress >= 0.01 || v >= 1 { self.progress = v } }
    }

    func cancel() {
        cancelRequested = true
        process?.terminate()
    }
}

/// Conversions waiting and running, two at a time. Used from the main thread only.
final class ConverterQueue: ObservableObject {
    static let shared = ConverterQueue()
    @Published private(set) var jobs = [ConverterJob]()
    /// Files sent from the download list's "More Options" to the Converter tab.
    @Published var incoming = [String]()
    private var running = 0
    private let parallel = 2

    var working: Int { jobs.filter { $0.state == .queued || $0.state == .converting }.count }

    /// Called on the main thread when a job is done, failed or cancelled (the extension's "Convert with Nexonic" waits for it).
    var onFinished: ((ConverterJob) -> Void)?

    @discardableResult
    func add(_ inputs: [String], _ action: ConvertAction, _ options: ConvertOptions) -> ConverterJob {
        let job = ConverterJob(inputs: inputs, action: action, options: options)
        jobs.insert(job, at: 0)
        pump()
        return job
    }

    func cancel(_ job: ConverterJob) {
        if job.state == .queued { job.state = .cancelled; objectWillChange.send(); onFinished?(job) } else { job.cancel() }
    }

    private func finished(_ job: ConverterJob, output: String?, failure: String?, cancelled: Bool) {
        if cancelled { job.state = .cancelled }
        else if let output { job.output = output; job.progress = 1; job.state = .done }
        else { job.error = failure ?? "The file could not be converted"; job.state = .failed }
        running -= 1
        objectWillChange.send()
        onFinished?(job)
        pump()
    }

    func clearFinished() {
        jobs.removeAll { $0.state == .done || $0.state == .failed || $0.state == .cancelled }
    }

    private func pump() {
        while running < parallel, let next = jobs.last(where: { $0.state == .queued }) {
            next.state = .converting
            running += 1
            objectWillChange.send()
            let job = next
            Task.detached(priority: .userInitiated) {
                var output: String?, failure: String?, cancelled = false
                do { output = try Converter.convert(job) }
                catch is CancellationError { cancelled = true }
                catch { failure = error.localizedDescription }
                if job.cancelRequested { cancelled = true }
                let result = output, problem = failure, stopped = cancelled
                await MainActor.run { self.finished(job, output: result, failure: problem, cancelled: stopped) }
            }
        }
    }
}
