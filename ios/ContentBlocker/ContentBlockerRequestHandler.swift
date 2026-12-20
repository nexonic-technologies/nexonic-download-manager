import Foundation

/// Safari content blocker: hands Safari this extension's rule list (webkit-ads.json or webkit-privacy.json, named by
/// NexonicRuleList in Info.plist). Safari compiles it and blocks ads, trackers and leftover ad boxes on every site.
final class ContentBlockerRequestHandler: NSObject, NSExtensionRequestHandling {
    func beginRequest(with context: NSExtensionContext) {
        let name = Bundle.main.object(forInfoDictionaryKey: "NexonicRuleList") as? String ?? "webkit-ads"
        let item = NSExtensionItem()
        // A newer copy the app downloaded between releases (App Group folder), else the one inside this extension.
        let updated = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: "group.com.nexonic.downloadmanager")?
            .appendingPathComponent("adblock/\(name).json")
        let file = updated.flatMap { FileManager.default.fileExists(atPath: $0.path) ? $0 : nil } ?? Bundle.main.url(forResource: name, withExtension: "json")
        if let url = file, let attachment = NSItemProvider(contentsOf: url) {
            item.attachments = [attachment]
        }
        context.completeRequest(returningItems: [item], completionHandler: nil)
    }
}
