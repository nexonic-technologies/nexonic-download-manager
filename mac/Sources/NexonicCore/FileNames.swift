import Foundation

public enum FileNames {
    /// File name from a Content-Disposition header (`filename*=UTF-8''…` wins over `filename="…"`).
    public static func fromContentDisposition(_ header: String?) -> String? {
        guard let header, !header.isEmpty else { return nil }
        let parts = dispositionParts(header)
        // filename*=charset'language'percent-encoded (RFC 5987)
        for (name, value) in parts where name.lowercased() == "filename*" {
            let pieces = value.split(separator: "'", maxSplits: 2, omittingEmptySubsequences: false)
            let charset = pieces.count == 3 ? pieces[0].trimmingCharacters(in: .whitespaces) : "UTF-8"
            let encoded = pieces.count == 3 ? String(pieces[2]) : value
            let decoded = unescape(encoded, latin1: charset.lowercased() == "iso-8859-1")
            if !decoded.isEmpty { return sanitize(decoded) }
        }
        for (name, value) in parts where name.lowercased() == "filename" {
            let v = value.trimmingCharacters(in: .whitespaces)
            if !v.isEmpty { return sanitize(repair(v)) }
        }
        return nil
    }

    /// Bytes as UTF-8, or nil when they are not valid UTF-8.
    private static func strictUTF8(_ bytes: [UInt8]) -> String? { String(bytes: bytes, encoding: .utf8) }

    /// The characters of a string read as Latin-1 bytes, or nil when one is above U+00FF.
    private static func latin1Bytes(_ s: String) -> [UInt8]? {
        var out: [UInt8] = []
        for u in s.unicodeScalars {
            guard u.value <= 0xFF else { return nil }
            out.append(UInt8(u.value))
        }
        return out
    }

    /// A plain filename="…" as servers really send it: MIME encoded words ("=?UTF-8?B?…?="), UTF-8 bytes that arrived
    /// read as Latin-1 ("Ã©" for "é"), or %-escapes ("%D8%A7"). Each is undone only when the result is valid text.
    static func repair(_ value: String) -> String {
        var v = value
        if let re = try? NSRegularExpression(pattern: "=\\?([^?\\s]+)\\?([BbQq])\\?([^?\\s]*)\\?=") {
            let ns = v as NSString
            var out = ""
            var last = 0
            for m in re.matches(in: v, range: NSRange(location: 0, length: ns.length)) {
                out += ns.substring(with: NSRange(location: last, length: m.range.location - last))
                let charset = ns.substring(with: m.range(at: 1)).lowercased()
                let kind = ns.substring(with: m.range(at: 2)).uppercased()
                let text = ns.substring(with: m.range(at: 3))
                let latin1 = charset == "iso-8859-1" || charset == "latin1"
                var decoded: String?
                if charset == "utf-8" || latin1 {
                    if kind == "B" {
                        decoded = Data(base64Encoded: text).flatMap { String(data: $0, encoding: latin1 ? .isoLatin1 : .utf8) }
                    } else {
                        let q = text.replacingOccurrences(of: "_", with: " ").replacingOccurrences(of: "=", with: "%")
                        decoded = unescape(q, latin1: latin1)
                    }
                }
                out += decoded ?? ns.substring(with: m.range)
                last = m.range.location + m.range.length
            }
            out += ns.substring(from: last)
            v = out
        }
        if v.unicodeScalars.contains(where: { $0.value >= 0x80 }), let b = latin1Bytes(v), let fixed = strictUTF8(b) { v = fixed }
        if v.range(of: "%[0-9A-Fa-f]{2}", options: .regularExpression) != nil {
            var bytes: [UInt8] = []
            let u = Array(v.utf8)
            var i = 0
            while i < u.count {
                if u[i] == UInt8(ascii: "%"), i + 2 < u.count, let hi = hex(u[i + 1]), let lo = hex(u[i + 2]) {
                    bytes.append(hi << 4 | lo)
                    i += 3
                } else {
                    bytes.append(u[i])
                    i += 1
                }
            }
            if let fixed = strictUTF8(bytes) { v = fixed }
        }
        return v
    }

    /// The header's name=value parameters, split at ';' outside quoted text (a quoted name may hold ';').
    static func dispositionParts(_ header: String) -> [(String, String)] {
        var list: [(String, String)] = []
        let c = Array(header)
        var i = 0
        while i < c.count {
            guard let eq = c[i...].firstIndex(of: "=") else { break }
            if let semi = c[i...].firstIndex(of: ";"), semi < eq { i = semi + 1; continue }  // "attachment" and the like
            let name = String(c[i..<eq]).trimmingCharacters(in: .whitespaces)
            i = eq + 1
            while i < c.count, c[i] == " " { i += 1 }
            var value = ""
            if i < c.count, c[i] == "\"" {
                i += 1
                while i < c.count, c[i] != "\"" {
                    if c[i] == "\\", i + 1 < c.count { i += 1 }
                    value.append(c[i])
                    i += 1
                }
                let next = i < c.count ? c[i...].firstIndex(of: ";") : nil
                i = next.map { $0 + 1 } ?? c.count
            } else {
                let next = c[i...].firstIndex(of: ";")
                value = String(c[i..<(next ?? c.count)]).trimmingCharacters(in: .whitespaces)
                i = next.map { $0 + 1 } ?? c.count
            }
            list.append((name, value))
        }
        return list
    }

    private static func hex(_ b: UInt8) -> UInt8? {
        switch b {
        case UInt8(ascii: "0")...UInt8(ascii: "9"): return b - UInt8(ascii: "0")
        case UInt8(ascii: "a")...UInt8(ascii: "f"): return b - UInt8(ascii: "a") + 10
        case UInt8(ascii: "A")...UInt8(ascii: "F"): return b - UInt8(ascii: "A") + 10
        default: return nil
        }
    }

    /// %-decoding as UTF-8 (or ISO-8859-1); a broken %-escape stays as it is.
    static func unescape(_ s: String, latin1: Bool) -> String {
        var bytes: [UInt8] = []
        let u = Array(s.utf8)
        var i = 0
        while i < u.count {
            if u[i] == UInt8(ascii: "%"), i + 2 < u.count, let hi = hex(u[i + 1]), let lo = hex(u[i + 2]) {
                bytes.append(hi << 4 | lo)
                i += 3
            } else {
                bytes.append(u[i])
                i += 1
            }
        }
        if latin1 { return String(bytes.map { Character(Unicode.Scalar($0)) }) }
        return String(decoding: bytes, as: UTF8.self)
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
