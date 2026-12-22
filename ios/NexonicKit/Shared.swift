import Foundation

/// The folder the app and the Share extension share (an App Group). Unsigned test builds have no App Group:
/// then the app's own folder is used, which is enough for the app and the tests.
public enum AppGroup {
    /// The App Group that builds from this project (Xcode, build-ipa.sh) are signed with.
    public static let builtID = "group.com.nexonic.downloadmanager"

    /// The App Group this copy was signed with. Tools that sign the app with a person's own Apple ID (xtool,
    /// AltStore, Sideloadly) give it a new name, which is "group." and the app's new bundle ID.
    public static let id: String = {
        let names = candidates(bundleID: Bundle.main.bundleIdentifier, isExtension: Bundle.main.bundleURL.pathExtension == "appex")
        return names.first { FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: $0) != nil } ?? builtID
    }()

    /// The names to try, in order: the built one, then "group." + the app's bundle ID. The Share extension's bundle
    /// ID is the app's with ".share" added (at the end, or before the suffix a signing tool adds).
    public static func candidates(bundleID: String?, isExtension: Bool) -> [String] {
        var names = [builtID]
        guard var bundle = bundleID, !bundle.isEmpty else { return names }
        if isExtension {
            if bundle.hasSuffix(".share") { bundle.removeLast(".share".count) }
            else if let r = bundle.range(of: ".share.", options: .backwards) { bundle.replaceSubrange(r, with: ".") }
        }
        let derived = "group." + bundle
        if derived != builtID { names.append(derived) }
        return names
    }

    public static var folder: URL {
        if let url = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: id) { return url }
        let url = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appendingPathComponent("Shared", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }

    /// True when this build has the App Group (signed builds); unsigned test builds don't.
    public static var available: Bool { FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: id) != nil }

    public static var defaults: UserDefaults { UserDefaults(suiteName: id) ?? .standard }
}

/// Tells the other process (app or Share extension) that the download list changed.
public enum Changes {
    static let name = "com.nexonic.downloadmanager.changed" as CFString

    public static func post() {
        CFNotificationCenterPostNotification(CFNotificationCenterGetDarwinNotifyCenter(), CFNotificationName(name), nil, nil, true)
    }
}

public final class ChangeObserver {
    private let block: () -> Void

    public init(_ block: @escaping () -> Void) {
        self.block = block
        let observer = Unmanaged.passUnretained(self).toOpaque()
        CFNotificationCenterAddObserver(CFNotificationCenterGetDarwinNotifyCenter(), observer, { _, observer, _, _, _ in
            guard let observer else { return }
            // Darwin notifications arrive on the main thread, so the observer is alive here; the hop to the main
            // queue holds it weakly, so a notification queued just before the observer goes away does nothing.
            let me = Unmanaged<ChangeObserver>.fromOpaque(observer).takeUnretainedValue()
            DispatchQueue.main.async { [weak me] in me?.block() }
        }, Changes.name, nil, .deliverImmediately)
    }

    deinit {
        CFNotificationCenterRemoveEveryObserver(CFNotificationCenterGetDarwinNotifyCenter(), Unmanaged.passUnretained(self).toOpaque())
    }
}

/// Settings shared by the app and the Share extension.
public enum SharedSettings {
    /// Stop pages and downloads from sites known to spread malware (on unless turned off).
    public static var blockDangerous: Bool {
        get { AppGroup.defaults.object(forKey: "blockDangerous") as? Bool ?? true }
        set { AppGroup.defaults.set(newValue, forKey: "blockDangerous") }
    }
    public static var wifiOnly: Bool {
        get { AppGroup.defaults.bool(forKey: "wifiOnly") }
        set { AppGroup.defaults.set(newValue, forKey: "wifiOnly") }
    }
    /// Save into Files › Nexonic › Video, Music, Documents… (on by default, like the desktop apps).
    public static var categoryFolders: Bool {
        get { AppGroup.defaults.object(forKey: "categoryFolders") as? Bool ?? true }
        set { AppGroup.defaults.set(newValue, forKey: "categoryFolders") }
    }
}
