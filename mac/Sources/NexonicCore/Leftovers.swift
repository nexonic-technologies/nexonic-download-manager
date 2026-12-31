import Foundation

/// Files the app made for itself and could not delete at the time: the work folders of updates and conversions that were
/// cut off by a crash or a shutdown.
public enum Leftovers {
    /// Run once at the start, in the background. Downloads and their parts are never touched.
    public static func clear(parts: URL, temporary: URL = FileManager.default.temporaryDirectory, now: Date = Date()) {
        SiteVideo.forgetOldDetails(in: parts, now: now)
        // Only names the app itself gives: "nexonic-", what it was for, and a random id.
        let own = "^nexonic-(update|convert|combine|part|office)-[0-9A-F]{8}(-[0-9A-F]{4}){3}-[0-9A-F]{12}$"
        let fm = FileManager.default
        for name in (try? fm.contentsOfDirectory(atPath: temporary.path)) ?? [] {
            guard name.range(of: own, options: .regularExpression) != nil else { continue }
            let path = temporary.appendingPathComponent(name)
            guard let changed = (try? fm.attributesOfItem(atPath: path.path))?[.modificationDate] as? Date,
                  now.timeIntervalSince(changed) > 24 * 3600 else { continue }
            try? fm.removeItem(at: path)
        }
    }
}
