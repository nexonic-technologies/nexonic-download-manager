import WebKit
import XCTest

/// The ad-block rule files must compile in WebKit: one bad rule and Safari and the browser drop the whole list.
final class AdBlockTests: XCTestCase {
    @MainActor
    func testRuleListsCompileInWebKit() async throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = try XCTUnwrap(WKContentRuleListStore(url: folder))
        let regional = (Bundle(for: AdBlockTests.self).urls(forResourcesWithExtension: "json", subdirectory: nil) ?? [])
            .map { $0.deletingPathExtension().lastPathComponent }.filter { $0.hasPrefix("webkit-region-") }.sorted()
        XCTAssertEqual(regional.count, 8, "regional lists in the test bundle")
        for name in ["webkit-ads", "webkit-privacy", "webkit-annoyances"] + regional {
            let url = try XCTUnwrap(Bundle(for: AdBlockTests.self).url(forResource: name, withExtension: "json"), name)
            let json = try String(contentsOf: url, encoding: .utf8)
            let rules = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(json.utf8)) as? [[String: Any]], name)
            XCTAssertGreaterThan(rules.count, name.contains("region") ? 100 : 1000, name)
            XCTAssertLessThan(rules.count, 150_000, name)
            let compiled: WKContentRuleList? = try await withCheckedThrowingContinuation { c in
                store.compileContentRuleList(forIdentifier: name, encodedContentRuleList: json) { list, error in
                    if let error { c.resume(throwing: error) } else { c.resume(returning: list) }
                }
            }
            XCTAssertNotNil(compiled, name)
        }
    }
}
