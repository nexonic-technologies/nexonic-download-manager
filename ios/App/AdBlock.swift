import NexonicKit
import SafariServices
import WebKit

/// Built-in ad blocker for the in-app browser. The rule lists (built by adblock/build.mjs from the filter lists) ship
/// inside the three Safari content-blocker extensions; the browser compiles the same files once per app version and
/// WebKit keeps the compiled lists, so later launches load them at once. Element hiding is part of the lists.
enum AdBlock {
    static let mainLists = ["webkit-ads", "webkit-privacy", "webkit-annoyances"]
    /// Lists for one language's sites (in the app itself, used by the in-app browser only).
    static let regions = ["de": "region-de", "fr": "region-fr", "nl": "region-nl", "it": "region-it", "es": "region-es",
                          "pt": "region-pt", "zh": "region-zh", "ru": "region-ru", "uk": "region-ru", "be": "region-ru", "kk": "region-ru"]
    static var regionList: String? {
        let code = Locale.current.language.languageCode?.identifier.lowercased() ?? ""
        return regions[code].map { "webkit-\($0)" }
    }
    static var lists: [String] { mainLists + (regionList.map { [$0] } ?? []) }
    /// Safari extensions, in the same order as `lists`.
    static let safariExtensions = ["com.nexonic.downloadmanager.adblock", "com.nexonic.downloadmanager.privacy", "com.nexonic.downloadmanager.annoyances"]

    static var enabled: Bool {
        get { UserDefaults.standard.object(forKey: "adblock") as? Bool ?? true }
        set { UserDefaults.standard.set(newValue, forKey: "adblock") }
    }

    /// Sites (like example.com) where the user turned the ad blocker off.
    static var allowedSites: Set<String> {
        get { Set(UserDefaults.standard.stringArray(forKey: "adblockAllowed") ?? []) }
        set { UserDefaults.standard.set(newValue.sorted(), forKey: "adblockAllowed") }
    }

    @MainActor private static var compiled: [WKContentRuleList] = []
    @MainActor private static var loading: Task<[WKContentRuleList], Never>?

    /// The compiled rule lists; compiles them the first time (a few seconds, off the main thread inside WebKit).
    @MainActor
    static func ruleLists() async -> [WKContentRuleList] {
        if !compiled.isEmpty { return compiled }
        if let loading { return await loading.value }
        let task = Task { @MainActor () -> [WKContentRuleList] in
            guard let store = WKContentRuleListStore.default() else { return [] }
            let version = (Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0") + "."
                + (Bundle.main.object(forInfoDictionaryKey: "CFBundleVersion") as? String ?? "0")
            var out: [WKContentRuleList] = []
            var keep: Set<String> = []
            for name in lists {
                guard let url = file(name) else { continue }
                let values = try? url.resourceValues(forKeys: [.fileSizeKey, .contentModificationDateKey])
                let stamp = Int(values?.contentModificationDate?.timeIntervalSince1970 ?? 0)
                let id = "nexonic-\(name)-\(version)-\(values?.fileSize ?? 0)-\(stamp)"
                keep.insert(id)
                if let list = try? await store.nxLookUp(id) { out.append(list); continue }
                guard let json = try? String(contentsOf: url, encoding: .utf8),
                      let list = try? await store.nxCompile(id, json) else { continue }
                out.append(list)
            }
            // Lists compiled for older app versions are removed.
            for old in await store.nxIdentifiers() ?? [] where old.hasPrefix("nexonic-") && !keep.contains(old) {
                try? await store.nxRemove(old)
            }
            return out
        }
        loading = task
        compiled = await task.value
        loading = nil
        return compiled
    }

    /// Forgets the compiled lists, so the browser compiles newly downloaded ones (see AdBlockUpdates).
    @MainActor static func reset() { compiled = [] }

    /// A rule file: a newer copy downloaded between releases, else the content-blocker extension that carries it, else
    /// the app itself.
    static func file(_ name: String) -> URL? {
        let updated = AdBlockUpdates.folder.appendingPathComponent("\(name).json")
        if FileManager.default.fileExists(atPath: updated.path) { return updated }
        if let plugins = Bundle.main.builtInPlugInsURL,
           let items = try? FileManager.default.contentsOfDirectory(at: plugins, includingPropertiesForKeys: nil) {
            for appex in items where appex.pathExtension == "appex" {
                let url = appex.appendingPathComponent("\(name).json")
                if FileManager.default.fileExists(atPath: url.path) { return url }
            }
        }
        return Bundle.main.url(forResource: name, withExtension: "json")
    }

    static func site(of url: URL?) -> String? {
        guard let host = url?.host?.lowercased(), !host.isEmpty else { return nil }
        let h = host.hasPrefix("www.") ? String(host.dropFirst(4)) : host
        let parts = h.split(separator: ".")
        guard parts.count > 2 else { return h }
        let secondLevel: Set<Substring> = ["co", "com", "net", "org", "gov", "ac", "edu", "ne", "or", "go"]
        let n = secondLevel.contains(parts[parts.count - 2]) && parts.last!.count == 2 ? 3 : 2
        return parts.suffix(n).joined(separator: ".")
    }

    static func isAllowed(_ url: URL?) -> Bool {
        guard let host = url?.host?.lowercased() else { return false }
        return allowedSites.contains { host == $0 || host.hasSuffix("." + $0) }
    }

    /// Whether each Safari extension is turned on in the Settings app.
    static func safariState() async -> [Bool] {
        var out: [Bool] = []
        for id in safariExtensions {
            let on = await withCheckedContinuation { (c: CheckedContinuation<Bool, Never>) in
                SFContentBlockerManager.getStateOfContentBlocker(withIdentifier: id) { state, _ in c.resume(returning: state?.isEnabled ?? false) }
            }
            out.append(on)
        }
        return out
    }
}

private extension WKContentRuleListStore {
    func nxLookUp(_ id: String) async throws -> WKContentRuleList? {
        try await withCheckedThrowingContinuation { c in
            lookUpContentRuleList(forIdentifier: id) { list, error in
                if let list { c.resume(returning: list) } else if let error { c.resume(throwing: error) } else { c.resume(returning: nil) }
            }
        }
    }

    func nxCompile(_ id: String, _ json: String) async throws -> WKContentRuleList? {
        try await withCheckedThrowingContinuation { c in
            compileContentRuleList(forIdentifier: id, encodedContentRuleList: json) { list, error in
                if let list { c.resume(returning: list) } else { c.resume(throwing: error ?? CocoaError(.fileReadCorruptFile)) }
            }
        }
    }

    func nxIdentifiers() async -> [String]? {
        await withCheckedContinuation { c in getAvailableContentRuleListIdentifiers { c.resume(returning: $0) } }
    }

    func nxRemove(_ id: String) async throws {
        try await withCheckedThrowingContinuation { (c: CheckedContinuation<Void, Error>) in
            removeContentRuleList(forIdentifier: id) { error in if let error { c.resume(throwing: error) } else { c.resume() } }
        }
    }
}
