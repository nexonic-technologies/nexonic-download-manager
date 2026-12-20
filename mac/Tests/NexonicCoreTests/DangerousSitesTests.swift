import XCTest
@testable import NexonicCore

final class DangerousSitesTests: XCTestCase {
    override func tearDown() { DangerousSites.use(nil) }

    func testMatchesTheSiteAndItsSubdomainsOnly() {
        DangerousSites.use(["evil.test"])
        XCTAssertTrue(DangerousSites.contains(URL(string: "https://evil.test/setup.exe")!))
        XCTAssertTrue(DangerousSites.contains(URL(string: "http://cdn.EVIL.test/a.zip")!))
        XCTAssertFalse(DangerousSites.contains(URL(string: "https://notevil.test/")!))
    }

    func testHexIsLowercaseSha256() {
        XCTAssertEqual(DangerousSites.hex(Data()), "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855")
    }
}
