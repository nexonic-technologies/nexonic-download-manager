import XCTest
import PDFKit
@testable import NexonicCore

/// "Make smaller" for PDFs and Office files (the same cases as windows/Tests/ShrinkTests.cs).
final class ShrinkTests: XCTestCase {
    let w = 200, h = 150

    /// Noise pixels (they don't compress, so the picture is big).
    func pixels() -> [UInt8] {
        var seed: UInt32 = 1
        return (0..<(w * h * 3)).map { _ in seed = seed &* 1_103_515_245 &+ 12345; return UInt8(truncatingIfNeeded: seed >> 16) }
    }

    func fakeJpeg(_ w: Int, _ h: Int, components: Int = 3, padding: Int = 0) -> [UInt8] {
        var b: [UInt8] = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0, 0, 0xFF, 0xC0, 0x00, UInt8(8 + 3 * components), 8]
        b += [UInt8(h >> 8), UInt8(h & 0xFF), UInt8(w >> 8), UInt8(w & 0xFF), UInt8(components)]
        for i in 0..<components { b += [UInt8(i + 1), 0x11, 0] }
        b += [UInt8](repeating: 0, count: padding)
        return b + [0xFF, 0xD9]
    }

    /// A one-page PDF with text, a link and a picture (Flate with PNG predictors); classic table or packed objects.
    func makePdf(packed: Bool, encrypted: Bool = false) -> Data {
        let px = pixels()
        var predicted = [UInt8]()
        for y in 0..<h {
            let row = Array(px[(y * w * 3)..<((y + 1) * w * 3)])
            predicted.append(UInt8(y % 2))  // None and Sub rows
            for x in 0..<row.count { predicted.append(y % 2 == 1 && x >= 3 ? row[x] &- row[x - 3] : row[x]) }
        }
        let image = Flate.compress(predicted)
        let content = Array(("BT /F1 12 Tf 50 700 Td (Hello small) Tj ET\nq 200 0 0 150 50 400 cm /Im0 Do Q\n" + String(repeating: "% padding\n", count: 200)).utf8)
        let plain: [(Int, String)] = [
            (1, "<< /Type /Catalog /Pages 2 0 R >>"),
            (2, "<< /Type /Pages /Kids [3 0 R] /Count 1 >>"),
            (3, "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /XObject << /Im0 5 0 R >> /Font << /F1 6 0 R >> >> /Contents 4 0 R /Annots [7 0 R] >>"),
            (6, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
            (7, "<< /Type /Annot /Subtype /Link /Rect [50 690 200 715] /A << /S /URI /URI (https://example.com) >> >>"),
        ]
        var o = Array("%PDF-1.5\n".utf8)
        var offsets = [Int: Int]()
        func stream(_ n: Int, _ dict: String, _ data: [UInt8]) {
            offsets[n] = o.count
            o += Array("\(n) 0 obj\n\(dict.replacingOccurrences(of: "LEN", with: String(data.count)))\nstream\n".utf8)
            o += data
            o += Array("\nendstream\nendobj\n".utf8)
        }
        stream(4, "<< /Length LEN >>", content)
        stream(5, "<< /Type /XObject /Subtype /Image /Width \(w) /Height \(h) /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors 3 /Columns \(w) >> /Length LEN >>", image)
        let encrypt = encrypted ? " /Encrypt << /Filter /Standard /V 1 /R 2 /O <00> /U <00> /P -4 >>" : ""
        if !packed {
            for (n, body) in plain { offsets[n] = o.count; o += Array("\(n) 0 obj\n\(body)\nendobj\n".utf8) }
            let xref = o.count
            o += Array("xref\n0 8\n0000000000 65535 f\r\n".utf8)
            for n in 1..<8 { o += Array((String(repeating: "0", count: 10 - String(offsets[n]!).count) + "\(offsets[n]!) 00000 n\r\n").utf8) }
            o += Array("trailer\n<< /Size 8 /Root 1 0 R\(encrypt) >>\nstartxref\n\(xref)\n%%EOF\n".utf8)
            return Data(o)
        }
        var head = "", bodies = ""
        for (n, body) in plain { head += "\(n) \(bodies.utf8.count) "; bodies += body + "\n" }
        stream(8, "<< /Type /ObjStm /N \(plain.count) /First \(head.utf8.count) /Filter /FlateDecode /Length LEN >>", Flate.compress(Array((head + bodies).utf8)))
        var rows = [UInt8]()
        func row(_ t: Int, _ a: Int, _ b: Int) {
            rows.append(UInt8(t))
            for s in [24, 16, 8, 0] { rows.append(UInt8(truncatingIfNeeded: a >> s)) }
            rows += [UInt8(truncatingIfNeeded: b >> 8), UInt8(truncatingIfNeeded: b)]
        }
        let at = o.count
        let keys = plain.map(\.0)
        row(0, 0, 65535)
        for n in 1..<10 {
            if let k = keys.firstIndex(of: n) { row(2, 8, k) } else if n == 9 { row(1, at, 0) } else { row(1, offsets[n]!, 0) }
        }
        stream(9, "<< /Type /XRef /Size 10 /W [1 4 2] /Root 1 0 R\(encrypt) /Filter /FlateDecode /Length LEN >>", Flate.compress(rows))
        o += Array("startxref\n\(at)\n%%EOF\n".utf8)
        return Data(o)
    }

    func assertReadable(_ data: Data, file: StaticString = #filePath, line: UInt = #line) {
        guard let doc = PDFDocument(data: data) else { return XCTFail("not a PDF", file: file, line: line) }
        XCTAssertEqual(doc.pageCount, 1, file: file, line: line)
        XCTAssertTrue(doc.page(at: 0)?.string?.contains("Hello small") == true, file: file, line: line)
        XCTAssertEqual(doc.page(at: 0)?.annotations.count, 1, file: file, line: line)
    }

    func testPdfPicturesBecomeSmallerJpegsAndTheRestStays() throws {
        for packed in [false, true] {
            let source = makePdf(packed: packed)
            assertReadable(source)
            var seen = [ShrinkPicture]()
            let result = try Shrink.pdf(source, .strong, pictures: { p, _ in seen.append(p); return Data(self.fakeJpeg(p.width / 2, p.height / 2)) })
            XCTAssertEqual(seen.count, 1)
            XCTAssertEqual(seen.first?.kind, .rgb)
            XCTAssertEqual(seen.first.map { [UInt8]($0.data) }, pixels())  // the PNG predictors were undone
            XCTAssertLessThan(result.count, source.count / 4)
            let text = String(decoding: result, as: UTF8.self)
            XCTAssertTrue(text.contains("/DCTDecode"))
            XCTAssertTrue(text.contains("/Width \(w / 2)"))
            XCTAssertFalse(text.contains("/Predictor"))
            XCTAssertTrue(text.contains("/Type /XRef"))
        }
    }

    func testRealPicturesWithImageIO() throws {
        for packed in [false, true] {
            for level in ShrinkLevel.allCases {
                let source = makePdf(packed: packed)
                let result = try Shrink.pdf(source, level, pictures: Shrink.imageIO)
                XCTAssertLessThan(result.count, source.count)
                assertReadable(result)
            }
        }
    }

    func testWithoutPictureToolsStillCompressedWithoutLoss() throws {
        let source = makePdf(packed: false)
        let result = try Shrink.pdf(source, .medium, pictures: nil)
        assertReadable(result)
        XCTAssertFalse(String(decoding: result, as: UTF8.self).contains("(Hello small)"))
    }

    func testBrokenCrossReferencesAreRebuilt() throws {
        var broken = [UInt8](makePdf(packed: false))
        let marker = Array("startxref\n".utf8)
        var at = broken.count - marker.count
        while at > 0 && Array(broken[at..<(at + marker.count)]) != marker { at -= 1 }
        at += marker.count
        for i in at..<(at + 3) { broken[i] = 0x39 }
        let result = try Shrink.pdf(Data(broken), .light, pictures: Shrink.imageIO)
        assertReadable(result)
    }

    func testProtectedPdfsAreRefused() {
        XCTAssertThrowsError(try Shrink.pdf(makePdf(packed: false, encrypted: true), .medium, pictures: nil))
        XCTAssertThrowsError(try Shrink.pdf(makePdf(packed: true, encrypted: true), .medium, pictures: nil))
    }

    func testOfficePicturesBecomeSmallerAndTheFileStaysValid() throws {
        var zip = OfficeZip.Writer()
        zip.add("content.xml", Array("<office:document-content/>".utf8), compress: true, dosTime: 0, dosDate: 0x5A21)
        zip.add("mimetype", Array("application/vnd.oasis.opendocument.text".utf8), compress: false, dosTime: 0, dosDate: 0x5A21)
        zip.add("Pictures/photo.jpg", fakeJpeg(4000, 3000, padding: 50_000), compress: true, dosTime: 0, dosDate: 0x5A21)
        zip.add("Pictures/small.jpg", fakeJpeg(40, 30, padding: 100), compress: true, dosTime: 0, dosDate: 0x5A21)
        zip.add("Pictures/cmyk.jpg", fakeJpeg(4000, 3000, components: 4, padding: 50_000), compress: true, dosTime: 0, dosDate: 0x5A21)
        let source = Data(zip.finish())
        var seen = [ShrinkPicture]()
        let result = try Shrink.office(source, .medium, pictures: { p, _ in seen.append(p); return Data(self.fakeJpeg(p.width / 2, p.height / 2)) })
        XCTAssertEqual(seen.map(\.width), [4000])
        let back = try OfficeZip.read([UInt8](result))
        XCTAssertEqual(back.first?.name, "mimetype")
        XCTAssertEqual(back.count, 5)
        XCTAssertLessThan(back.first { $0.name == "Pictures/photo.jpg" }!.data.count, 100)
        XCTAssertGreaterThan(back.first { $0.name == "Pictures/cmyk.jpg" }!.data.count, 50_000)
        XCTAssertEqual(back.first { $0.name == "content.xml" }?.data, Array("<office:document-content/>".utf8))
        // "mimetype" is stored: its text is readable right after the first header.
        XCTAssertEqual(String(decoding: result[38..<46], as: UTF8.self), "applicat")
    }

    func testZipRoundTripAndCrc() throws {
        XCTAssertEqual(ShrinkCRC.of(Array("123456789".utf8)), 0xCBF4_3926)
        var zip = OfficeZip.Writer()
        let big = [UInt8](repeating: 65, count: 10_000)
        zip.add("a.txt", big, compress: true, dosTime: 0, dosDate: 0)
        let back = try OfficeZip.read(zip.finish())
        XCTAssertEqual(back.first?.data, big)
        XCTAssertEqual(Flate.inflate(Flate.compress(big)), big)
    }

    /// A "zip bomb" is noticed while it unpacks, before it fills the memory.
    func testAZipBombIsNoticed() {
        let zeros = [UInt8](repeating: 0, count: 4 * 1024 * 1024)
        guard let packed = Flate.deflate(zeros) else { return XCTFail("deflate failed") }
        XCTAssertTrue(Flate.unpacksBeyond(packed, 1024 * 1024))
        XCTAssertFalse(Flate.unpacksBeyond(packed, 8 * 1024 * 1024))
        XCTAssertEqual(Flate.inflateRaw(packed)?.count, zeros.count)
    }

    /// Broken and hostile files must end in an error, never stop the app: Swift traps on a bad index, an overflow or
    /// Int(…) of a huge number, so every one of these mutated PDFs and Office files has to come back (or throw).
    func testMutatedFilesNeverStopTheApp() throws {
        var seed: UInt64 = 0x9E37_79B9_7F4A_7C15
        func next(_ n: Int) -> Int {
            seed = seed &* 6_364_136_223_846_793_005 &+ 1_442_695_040_888_963_407
            return Int((seed >> 33) % UInt64(max(1, n)))
        }
        let tokens = ["-1", "-99", "0", "99999999999999999999", "2147483647", "4294967296", " R ", " obj ", "endobj", "stream\n",
                      "endstream", "/W [1 9 2]", "/W [0 0 0]", "/N -5", "/First -7", "/Index [0 -3]", "/Columns 99999999999",
                      "/Colors 2147483646", "/Predictor 15", "/Width 2147483646", "/Height 2147483646", "<<", ">>", "[", "]",
                      "#", "#4", "/", "(", ")", "<", ">", "xref\n0 -2\n", "trailer", "startxref\n-1\n", "1e400", "nan",
                      "\n9223372036854775807 0 obj\n<< >>\nendobj\n", "/Index [2147483000 1]", "/Size 2147483646"]
            .map { Array($0.utf8) }
        let seeds = [[UInt8](makePdf(packed: false)), [UInt8](makePdf(packed: true))]
        for _ in 0..<1500 {
            var b = seeds[next(seeds.count)]
            for _ in 0..<(1 + next(6)) {
                let at = next(b.count)
                switch next(5) {
                case 0: if !b.isEmpty { b[at] = UInt8(next(256)) }
                case 1: b.removeSubrange(at..<min(b.count, at + 1 + next(40)))
                case 2: b.insert(contentsOf: tokens[next(tokens.count)], at: at)
                case 3: b = Array(b[0..<at])
                default: if at < b.count, (0x30...0x39).contains(b[at]) { b.insert(contentsOf: Array("9999999999".utf8), at: at) }
                }
                if b.isEmpty { break }
            }
            _ = try? Shrink.pdf(Data(b), ShrinkLevel(rawValue: next(3)) ?? .medium,
                                pictures: { p, _ in Data(self.fakeJpeg(max(1, p.width / 2), max(1, p.height / 2))) })
        }
        var office = OfficeZip.Writer()
        office.add("mimetype", Array("application/vnd.oasis.opendocument.text".utf8), compress: false, dosTime: 0, dosDate: 0)
        office.add("content.xml", Array(String(repeating: "<p>Hello</p>", count: 200).utf8), compress: true, dosTime: 0, dosDate: 0)
        let zip = office.finish()
        for _ in 0..<1500 {
            var b = zip
            for _ in 0..<(1 + next(4)) {
                let at = next(b.count)
                switch next(3) {
                case 0: b[at] = UInt8(next(256))
                case 1: b[at] = 0xFF
                default: b = Array(b[0..<at])
                }
                if b.isEmpty { break }
            }
            _ = try? Shrink.office(Data(b), .medium, pictures: nil)
        }
    }
}
