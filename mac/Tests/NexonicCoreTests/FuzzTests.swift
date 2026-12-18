import Foundation
@testable import NexonicCore
import XCTest

/// Random-input tests: every parser that reads text from outside (servers, feeds, pasted lists, the video engine, curl
/// commands, file names) gets thousands of damaged versions of real examples. Swift reports a crash (an index out of
/// range, a forced unwrap of nothing) by stopping the whole test run, so a crash fails the check as well. Each call must
/// also finish within two seconds. Pull requests use a fixed seed; the nightly Fuzz workflow sets NDM_FUZZ_SEED and
/// NDM_FUZZ_ROUNDS to try new inputs. The seed and the input are printed before each parser runs when NDM_FUZZ_TRACE=1,
/// so the input that crashed can be found.
final class FuzzTests: XCTestCase {
    static let seeds = [
        "curl 'https://example.com/a.zip' -H 'Cookie: a=b' -H 'Referer: https://x' --compressed -o out.zip -u user:pw --data-raw 'x=1'",
        "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360,CODECS=\"avc1,mp4a\"\nlow.m3u8\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",URI=\"a.m3u8\"\n",
        "#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\",IV=0x00112233445566778899aabbccddeeff\n#EXT-X-MAP:URI=\"init.mp4\",BYTERANGE=\"100@0\"\n#EXTINF:4.0,\n#EXT-X-BYTERANGE:1000@100\nseg1.ts\n#EXT-X-ENDLIST\n",
        "<rss><channel><item><title>Show S01E02 1080p</title><enclosure url=\"https://x/a.torrent\" length=\"123\"/><link>https://x</link><guid>1</guid><pubDate>Mon, 01 Jan 2024 00:00:00 GMT</pubDate></item></channel></rss>",
        "<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><title>a</title><link href=\"https://x/b.zip\"/><id>q</id></entry></feed>",
        "https://a.com/x.zip\nhttps://b.com/y.zip\thttp://c/d e https://x/[01-10].jpg",
        "{\"tag_name\":\"v1.2.3\",\"html_url\":\"https://x\",\"assets\":[{\"name\":\"a\",\"browser_download_url\":\"https://g\",\"digest\":\"sha256:ab\"}],\"body\":\"## 1.2.3\\n- x\"}",
        "{\"_type\":\"playlist\",\"title\":\"t\",\"entries\":[{\"url\":\"https://y/1\",\"title\":\"a\",\"id\":\"1\",\"ie_key\":\"Youtube\"},{\"id\":\"2\"}]}",
        "{\"id\":\"1\",\"url\":\"https://www.youtube.com/watch?v=1\",\"title\":\"x\",\"duration\":12.5,\"playlist_uploader\":\"me\",\"timestamp\":1700000000}",
        "Some org:1.2.3.4-1.2.3.255\n001.002.003.004 - 001.002.003.010 , 000 , x\n# c\n::1-::ff",
        "sha-256=:AAAA:, md5=:BBBB:",
        "attachment; filename*=UTF-8''%E2%82%AC%20rates.pdf; filename=\"=?UTF-8?B?w6kudHh0?=\"",
        "Mon-Fri 09:00-17:00 300\nDaily 23:00-07:00 0\nweekends 10:00-12:00 50",
        "GET /v1/downloads HTTP/1.1\r\nHost: 127.0.0.1:47813\r\nAuthorization: Bearer abc\r\nContent-Length: 5\r\n\r\nhello",
        "sha256 e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
    ]

    static let pieces = [
        "\"", "'", "\\", "\n", "\r", "%", "%%", "=:", ":", "@", "-", "--", "<", ">", "&", "&#x0;", "]]>", "\u{202E}", "\u{0}",
        "99999999999999999999", "-1", "\u{0663}", "\u{1F389}", "\t", " ", "#EXT-X-STREAM-INF:", "BYTERANGE=", "0x", "${", "{", "}",
        "[", "]", "1e308", "NaN", "-0", "=?", "?=", "''", "\r\n\r\n", "Content-Length: 99999999999999999999",
    ]

    /// A small random generator with a fixed sequence for a given seed (SystemRandomNumberGenerator can't be seeded).
    struct Rng {
        var state: UInt64
        mutating func next(_ n: Int) -> Int {
            state = state &* 6364136223846793005 &+ 1442695040888963407
            return Int((state >> 33) % UInt64(max(n, 1)))
        }
    }

    static func mutate(_ rng: inout Rng, _ s: String) -> String {
        var c = Array(s.unicodeScalars)
        for _ in 0..<(1 + rng.next(7)) {
            let at = c.isEmpty ? 0 : rng.next(c.count)
            switch rng.next(5) {
            case 0: if !c.isEmpty { c.removeSubrange(at..<min(c.count, at + 1 + rng.next(5))) }
            case 1: c.insert(contentsOf: pieces[rng.next(pieces.count)].unicodeScalars, at: at)
            case 2: var v = rng.next(0x3000); if (0xD800...0xDFFF).contains(v) { v = 0x41 }; c.insert(Unicode.Scalar(UInt32(v))!, at: at)
            case 3: if !c.isEmpty { c[at] = Unicode.Scalar(UInt8(32 + rng.next(95))) }
            default: c.insert(contentsOf: c[at..<min(c.count, at + 1 + rng.next(29))], at: at)
            }
        }
        var out = String.UnicodeScalarView()
        out.append(contentsOf: c)
        return String(out)
    }

    static let parsers: [(String, (String) -> Void)] = [
        ("curl", { _ = CurlCommand.parse($0) }),
        ("curl split", { _ = try? CurlCommand.split($0) }),
        ("hls", { _ = try? HLS.parse($0, base: URL(string: "https://h/p/index.m3u8")!) }),
        ("feeds", { _ = try? Feeds.parse(Data($0.utf8)) }),
        ("feed size", { _ = Feeds.parseSize($0) }),
        ("episode", { _ = Feeds.episodeKey($0) }),
        ("links", { _ = Links.split($0) }),
        ("unwrap", { if let u = URL(string: $0) { _ = Links.unwrap(u) } }),
        ("direct", { if let u = URL(string: $0) { _ = Links.direct(u) } }),
        ("download lists", { _ = DownloadLists.read($0) }),
        ("updates", { _ = Updates.parse(Data($0.utf8)) }),
        ("playlists", { _ = Playlists.parse(Data($0.utf8)) }),
        ("profile batch line", { _ = ProfileBatch.parseLine($0) }),
        ("instagram page", { _ = InstagramPage.read($0) }),
        ("blocklist", { _ = try? TorrentBlocklist.parse(Data($0.utf8)) }),
        ("server hash", { _ = ServerHash.parse($0) }),
        ("content disposition", { _ = FileNames.fromContentDisposition($0) }),
        ("name from link", { if let u = URL(string: $0) { _ = FileNames.fromURL(u) } }),
        ("sanitize", { _ = FileNames.sanitize($0) }),
        ("batch pattern", { _ = BatchPattern.count($0) }),
        ("speed schedule", { _ = SpeedSchedule.parse($0) }),
        ("checksum", { _ = Checksum.parse($0) }),
        ("categories", { _ = CustomCategory.parse($0) }),
        ("file types", { _ = FileTypes.parse($0) }),
        ("remote request", { _ = RemoteHTTP.parse(Data($0.utf8)) }),
        ("backup", { _ = try? Backup.parse(Data($0.utf8)) }),
    ]

    func testParsersSurviveDamagedInput() {
        let env = ProcessInfo.processInfo.environment
        let seed = env["NDM_FUZZ_SEED"].flatMap { UInt64($0) } ?? 20261218
        let rounds = env["NDM_FUZZ_ROUNDS"].flatMap { Int($0) } ?? 300
        let trace = env["NDM_FUZZ_TRACE"] == "1"
        var rng = Rng(state: seed)
        var slow: [String] = []
        for _ in 0..<rounds {
            for example in Self.seeds {
                let input = Self.mutate(&rng, example)
                for (name, run) in Self.parsers {
                    if trace { print("NDM_FUZZ_SEED=\(seed) \(name): \(input.debugDescription)") }
                    let start = Date()
                    run(input)
                    let ms = Date().timeIntervalSince(start) * 1000
                    if ms > 2000, slow.count < 20 { slow.append("\(name): \(Int(ms)) ms — input \(input.debugDescription)") }
                }
            }
        }
        XCTAssert(slow.isEmpty, "NDM_FUZZ_SEED=\(seed) NDM_FUZZ_ROUNDS=\(rounds)\n" + slow.joined(separator: "\n"))
    }
}
