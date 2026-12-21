import Foundation

/// "Copy Problem Report": what a bug report needs about one download, safe to paste in public. It names only the
/// server (never the full link, which can hold tokens), and never cookies, logins, passwords or folders. Same as the
/// Windows and Linux apps.
public enum ProblemReport {
    public static func text(_ r: DownloadRecord, appVersion: String) -> String {
        let host = r.url.host.map { "\(r.url.scheme ?? "https")://\($0)" } ?? "(not a web link)"
        let parts = r.segments.count, done = r.segments.filter(\.isComplete).count
        let durable = r.segments.reduce(Int64(0)) { $0 + ($1.durable ?? 0) }
        let kind = r.torrent != nil ? "torrent" : r.siteVideo == true ? "site video" : r.isStream == true ? "stream" : r.gallery == true ? "gallery" : "file"
        let v = r.validator ?? ""
        let validator = v.isEmpty ? "none" : (v.hasPrefix("\"") || v.hasPrefix("W/")) ? "ETag" : "Last-Modified"
        let os = ProcessInfo.processInfo.operatingSystemVersionString
        let f = DateFormatter()
        f.dateFormat = "yyyy-MM-dd HH:mm"
        var status = "\(r.status)"
        if r.awaitingRefresh == true { status += " (waiting for a fresh link)" }
        if r.retryAt != nil { status += " (retry \(r.autoRetries ?? 0) planned)" }
        let checksum = r.checksumResult ?? ((r.checksum ?? "").isEmpty ? "none" : "not checked yet")
        return [
            "Nexonic Download Manager \(appVersion) on macOS \(os)",
            "Server: \(host)",
            "Kind: \(kind)",
            "Status: \(status)",
            "Error: \(scrub(r.error) ?? "none")",
            "Size: \(r.size.map { "\($0) bytes" } ?? "unknown"), received \(r.received) bytes, on disk for sure \(durable) bytes",
            "Can resume: \(r.acceptsRanges ? "yes" : "no"), file version by: \(validator)",
            "Parts: \(done) of \(parts) complete; checksum: \(checksum)",
            "Added: \(f.string(from: r.added))" + (r.finished.map { ", finished \(f.string(from: $0))" } ?? ""),
        ].joined(separator: "\n")
    }

    /// Error texts can quote a link: only its server is kept.
    static func scrub(_ text: String?) -> String? {
        // Links keep only their site: no path or query, no user:password@ and no magnet details.
        guard let text, let re = try? NSRegularExpression(pattern: #"(?i)\b(https?|ftp)://(?:[^/\s"'<>@]*@)?([^/\s"'<>@]+)[^\s"'<>]*"#),
              let magnet = try? NSRegularExpression(pattern: #"(?i)\bmagnet:\?[^\s"'<>]*"#) else { return text }
        let sited = re.stringByReplacingMatches(in: text, range: NSRange(text.startIndex..., in: text), withTemplate: "$1://$2/…")
        return magnet.stringByReplacingMatches(in: sited, range: NSRange(sited.startIndex..., in: sited), withTemplate: "magnet:…")
    }
}
