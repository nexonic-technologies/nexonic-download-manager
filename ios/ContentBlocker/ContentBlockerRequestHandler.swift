import Foundation

/// Safari content blocker: hands Safari this extension's rule list (webkit-ads.json or webkit-privacy.json, named by
/// NexonicRuleList in Info.plist). Safari compiles it and blocks ads, trackers and leftover ad boxes on every site.
final class ContentBlockerRequestHandler: NSObject, NSExtensionRequestHandling {
    func beginRequest(with context: NSExtensionContext) {
        let name = Bundle.main.object(forInfoDictionaryKey: "NexonicRuleList") as? String ?? "webkit-ads"
        let item = NSExtensionItem()
        if let url = Bundle.main.url(forResource: name, withExtension: "json"), let attachment = NSItemProvider(contentsOf: url) {
            item.attachments = [attachment]
        }
        context.completeRequest(returningItems: [item], completionHandler: nil)
    }
}
