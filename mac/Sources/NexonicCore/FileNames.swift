import Foundation

public enum FileNames {
    /// File name from a Content-Disposition header (`filename*=UTF-8''…` wins over `filename="…"`).
    public static func fromContentDisposition(_ header: String?) -> String? {
        guard let header, !header.isEmpty else { return nil }
        for part in header.split(separator: ";").map({ $0.trimmingCharacters(in: .whitespaces) }) {
            let lower = part.lowercased()
            if lower.hasPrefix("filename*=") {
                var value = String(part.dropFirst("filename*=".count)).trimmingCharacters(in: CharacterSet(charactersIn: "\""))
                if let r = value.range(of: "''") { value = String(value[r.upperBound...]) }
                if let decoded = value.removingPercentEncoding, !decoded.isEmpty { return sanitize(decoded) }
            }
        }
        for part in header.split(separator: ";").map({ $0.trimmingCharacters(in: .whitespaces) }) where part.lowercased().hasPrefix("filename=") {
            let value = String(part.dropFirst("filename=".count)).trimmingCharacters(in: CharacterSet(charactersIn: "\" "))
            if !value.isEmpty { return sanitize(value) }
        }
        return nil
    }

    public static func fromURL(_ url: URL) -> String {
        let last = url.lastPathComponent.removingPercentEncoding ?? url.lastPathComponent
        return sanitize(last.isEmpty || last == "/" ? (url.host ?? "download") : last)
    }

    /// Removes path separators, control characters and leading dots; keeps names at most 200 UTF-8 bytes.
    public static func sanitize(_ name: String) -> String {
        var cleaned = name.unicodeScalars.map { s -> Character in
            if s == "/" || s == ":" || s == "\\" || CharacterSet.controlCharacters.contains(s) { return "_" }
            return Character(s)
        }.reduce(into: "") { $0.append($1) }
        cleaned = cleaned.trimmingCharacters(in: .whitespacesAndNewlines)
        while cleaned.hasPrefix(".") { cleaned.removeFirst() }
        if cleaned.isEmpty { cleaned = "download" }
        return shorten(cleaned, maxBytes: maxNameBytes)
    }

    /// File systems allow 255 bytes per name (UTF-8 on APFS); room is left for " (12)" and ".part".
    public static let maxNameBytes = 200

    /// Cuts a name to at most `maxBytes` UTF-8 bytes, keeping a short extension and whole characters.
    public static func shorten(_ name: String, maxBytes: Int) -> String {
        if name.utf8.count <= maxBytes { return name }
        var ext = (name as NSString).pathExtension
        if ext.count > 15 || ext.utf8.count > maxBytes / 2 { ext = "" }
        let stem = ext.isEmpty ? name : String(name.dropLast(ext.count + 1))
        let room = maxBytes - (ext.isEmpty ? 0 : ext.utf8.count + 1)
        var cut = ""
        var used = 0
        for ch in stem {
            let n = String(ch).utf8.count
            if used + n > room { break }
            cut.append(ch)
            used += n
        }
        while let last = cut.last, last == "." || last == " " { cut.removeLast() }
        if cut.isEmpty { cut = "download" }
        return ext.isEmpty ? cut : "\(cut).\(ext)"
    }

    /// "file.zip" → "file (1).zip" … until the name is free in `folder`.
    public static func unique(_ name: String, in folder: URL, fileManager: FileManager = .default) -> URL {
        var candidate = folder.appendingPathComponent(name)
        let ext = (name as NSString).pathExtension
        let stem = (name as NSString).deletingPathExtension
        var n = 1
        while fileManager.fileExists(atPath: candidate.path) {
            candidate = folder.appendingPathComponent(ext.isEmpty ? "\(stem) (\(n))" : "\(stem) (\(n)).\(ext)")
            n += 1
        }
        return candidate
    }
}
