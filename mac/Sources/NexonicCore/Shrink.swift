import Compression
import Foundation
import CoreGraphics
import ImageIO
import UniformTypeIdentifiers

// "Make smaller" for PDFs and Office files (Word, Excel, PowerPoint and OpenDocument). The pictures inside are saved again
// as smaller JPEGs (PNGs stay PNGs, only smaller in size); everything else (text, fonts, links, bookmarks, forms, tables)
// is copied byte for byte, so it stays exactly as it was. The same steps as the Windows and Linux apps
// (windows/Core/Shrink.cs).

/// How much smaller: light keeps the most quality, strong makes the smallest file.
public enum ShrinkLevel: Int, CaseIterable, Sendable { case light, medium, strong }

/// A picture inside a PDF or an Office file: JPEG or PNG bytes, or 8-bit grey or RGB pixels.
public enum PictureKind: Sendable { case jpeg, png, gray, rgb }

public struct ShrinkPicture {
    public let data: Data
    public let kind: PictureKind
    public let width: Int
    public let height: Int

    public init(_ data: Data, _ kind: PictureKind, width: Int, height: Int) {
        self.data = data; self.kind = kind; self.width = width; self.height = height
    }
}

/// Makes a picture smaller for a level, or returns nil when it can't.
public typealias PictureShrinker = (ShrinkPicture, ShrinkLevel) -> Data?

public struct ShrinkError: LocalizedError {
    public let message: String
    public init(_ message: String) { self.message = message }
    public var errorDescription: String? { message }
}

public enum Shrink {
    /// The biggest PDF or Office file that is made smaller (it is worked on in memory).
    public static let maxInput: Int64 = 1024 * 1024 * 1024

    /// Longest side of a picture inside a document, in pixels.
    public static func maxSide(_ l: ShrinkLevel) -> Int { [2400, 1700, 1200][l.rawValue] }
    /// JPEG quality, 0-100.
    public static func jpegQuality(_ l: ShrinkLevel) -> Int { [80, 65, 45][l.rawValue] }

    // MARK: pictures with ImageIO

    /// A smaller JPEG (or a smaller PNG for a PNG), made with ImageIO.
    public static func imageIO(_ p: ShrinkPicture, _ level: ShrinkLevel) -> Data? {
        let side = maxSide(level)
        let image: CGImage?
        switch p.kind {
        case .jpeg, .png:
            guard let source = CGImageSourceCreateWithData(p.data as CFData, nil) else { return nil }
            let options: [CFString: Any] = [
                kCGImageSourceCreateThumbnailFromImageAlways: true,
                kCGImageSourceThumbnailMaxPixelSize: min(side, max(p.width, p.height)),
                kCGImageSourceCreateThumbnailWithTransform: false,
                kCGImageSourceShouldCacheImmediately: true,
            ]
            image = CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary)
        case .gray, .rgb:
            let components = p.kind == .gray ? 1 : 3
            guard p.data.count >= p.width * p.height * components, let provider = CGDataProvider(data: p.data as CFData) else { return nil }
            let space = components == 1 ? CGColorSpaceCreateDeviceGray() : CGColorSpaceCreateDeviceRGB()
            guard let full = CGImage(width: p.width, height: p.height, bitsPerComponent: 8, bitsPerPixel: 8 * components,
                                     bytesPerRow: p.width * components, space: space, bitmapInfo: CGBitmapInfo(rawValue: CGImageAlphaInfo.none.rawValue),
                                     provider: provider, decode: nil, shouldInterpolate: true, intent: .defaultIntent) else { return nil }
            image = scaled(full, side, gray: components == 1)
        }
        guard let picture = image else { return nil }
        let out = NSMutableData()
        let png = p.kind == .png
        guard let dest = CGImageDestinationCreateWithData(out, (png ? UTType.png : UTType.jpeg).identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(dest, picture, png ? nil : [kCGImageDestinationLossyCompressionQuality: Double(jpegQuality(level)) / 100] as CFDictionary)
        return CGImageDestinationFinalize(dest) ? out as Data : nil
    }

    static func scaled(_ image: CGImage, _ side: Int, gray: Bool) -> CGImage? {
        let longest = max(image.width, image.height)
        guard longest > side else { return image }
        let w = max(1, image.width * side / longest), h = max(1, image.height * side / longest)
        let space = gray ? CGColorSpaceCreateDeviceGray() : CGColorSpaceCreateDeviceRGB()
        let info = gray ? CGImageAlphaInfo.none.rawValue : CGImageAlphaInfo.noneSkipLast.rawValue
        guard let ctx = CGContext(data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: 0, space: space, bitmapInfo: info) else { return nil }
        ctx.interpolationQuality = .high
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        return ctx.makeImage()
    }

    // MARK: Office files

    static let mediaFolders = ["word/media/", "ppt/media/", "xl/media/", "Pictures/"]

    /// A Word, Excel, PowerPoint or OpenDocument file with its pictures made smaller.
    public static func office(_ data: Data, _ level: ShrinkLevel, pictures: PictureShrinker?,
                              progress: ((Double) -> Void)? = nil, cancelled: () -> Bool = { false }) throws -> Data {
        var entries = try OfficeZip.read([UInt8](data))
        // OpenDocument: "mimetype" first and stored, as the format asks.
        if let i = entries.firstIndex(where: { $0.name == "mimetype" }), i > 0 { entries.insert(entries.remove(at: i), at: 0) }
        var out = OfficeZip.Writer()
        for (i, e) in entries.enumerated() {
            if cancelled() { throw CancellationError() }
            progress?(Double(i) / Double(entries.count))
            var bytes = e.data
            let mimetype = e.name == "mimetype"
            if !mimetype, let pictures, mediaFolders.contains(where: { e.name.hasPrefix($0) }) {
                bytes = smallerPicture(e.name, bytes, level, pictures) ?? bytes
            }
            out.add(e.name, bytes, compress: !mimetype, dosTime: e.dosTime, dosDate: e.dosDate)
        }
        progress?(1)
        return Data(out.finish())
    }

    static func smallerPicture(_ name: String, _ bytes: [UInt8], _ level: ShrinkLevel, _ pictures: PictureShrinker) -> [UInt8]? {
        let ext = (name as NSString).pathExtension.lowercased()
        var smaller: Data?
        if ["jpg", "jpeg"].contains(ext), bytes.count > 20_000, [1, 3].contains(jpegComponents(bytes)), let s = jpegSize(bytes) {
            smaller = pictures(ShrinkPicture(Data(bytes), .jpeg, width: s.w, height: s.h), level)
        } else if ext == "png", bytes.count > 20_000, let s = pngSize(bytes), max(s.w, s.h) > maxSide(level) {
            smaller = pictures(ShrinkPicture(Data(bytes), .png, width: s.w, height: s.h), level)
        }
        guard let made = smaller, Double(made.count) < Double(bytes.count) * 0.9 else { return nil }
        return [UInt8](made)
    }

    static func pngSize(_ d: [UInt8]) -> (w: Int, h: Int)? {
        guard d.count > 24, d[0] == 0x89, d[1] == 0x50, d[12] == 0x49, d[13] == 0x48 else { return nil }
        return (Int(bigEndian(d, 16, 4)), Int(bigEndian(d, 20, 4)))
    }

    /// The number of colour components of a JPEG (from its frame header), or 0.
    public static func jpegComponents(_ d: [UInt8]) -> Int {
        guard let f = jpegFrame(d), f + 9 < d.count else { return 0 }
        return Int(d[f + 9])
    }

    public static func jpegSize(_ d: [UInt8]) -> (w: Int, h: Int)? {
        guard let f = jpegFrame(d), f + 9 <= d.count else { return nil }
        return (Int(bigEndian(d, f + 7, 2)), Int(bigEndian(d, f + 5, 2)))
    }

    static func jpegFrame(_ d: [UInt8]) -> Int? {
        guard d.count >= 4, d[0] == 0xFF, d[1] == 0xD8 else { return nil }
        var i = 2
        while i + 4 <= d.count {
            guard d[i] == 0xFF else { return nil }
            let m = d[i + 1]
            if m == 0xFF { i += 1; continue }
            if m == 0xD8 || m == 0x01 || (0xD0...0xD7).contains(m) { i += 2; continue }
            if (0xC0...0xCF).contains(m) && m != 0xC4 && m != 0xC8 && m != 0xCC { return i }
            i += 2 + Int(bigEndian(d, i + 2, 2))
        }
        return nil
    }

    static func bigEndian(_ d: [UInt8], _ at: Int, _ n: Int) -> UInt64 {
        var v: UInt64 = 0
        for i in 0..<n where at + i < d.count { v = v << 8 | UInt64(d[at + i]) }
        return v
    }

    // MARK: PDFs

    /// The PDF written again: pictures as smaller JPEGs, uncompressed streams compressed, a new cross-reference stream.
    public static func pdf(_ data: Data, _ level: ShrinkLevel, pictures: PictureShrinker?,
                           progress: ((Double) -> Void)? = nil, cancelled: () -> Bool = { false }) throws -> Data {
        let b = [UInt8](data)
        let pdf = try PdfFile(b)
        var objects = [(Int, PdfObject)]()
        var masks = Set<Int>()
        for (n, e) in pdf.offsets {
            guard let at = e, let obj = try? pdf.object(at: at.offset), obj.number == n else { continue }
            objects.append((n, obj))
            if obj.value.kind == .dict {
                for key in ["SMask", "Mask"] { if let m = obj.value.get(key), m.kind == .ref { masks.insert(m.refNumber) } }
            }
        }
        objects.sort { $0.0 < $1.0 }

        var out = [UInt8]()
        out.reserveCapacity(b.count / 2)
        let head = String(decoding: b.prefix(8), as: UTF8.self)
        let header = head.hasPrefix("%PDF-2.") || (head.hasPrefix("%PDF-1.") && ["5", "6", "7"].contains(String(head.suffix(1)))) ? head : "%PDF-1.5"
        out += Array((header + "\n%").utf8) + [0xE2, 0xE3, 0xCF, 0xD3, 0x0A]
        var written = [Int: (offset: Int, gen: Int)]()
        for (i, (n, obj)) in objects.enumerated() {
            if cancelled() { throw CancellationError() }
            progress?(Double(i) / Double(objects.count))
            let v = obj.value
            if v.kind == .dict, v.get("Type")?.isName("XRef") == true || v.get("Linearized") != nil { continue }
            written[n] = (out.count, obj.generation)
            out += Array("\(n) \(obj.generation) obj\n".utf8)
            if let span = obj.stream {
                var payload = Array(b[span.start..<span.end])
                if let changed = shrinkStream(pdf, n, v, payload, masks, level, pictures) {
                    out += changed.dict
                    payload = changed.payload
                } else if pdf.intValue(v.get("Length")) == payload.count {
                    out += b[v.start..<v.end]
                } else {
                    out += setKeys(v, ["Length": Array(String(payload.count).utf8)])
                }
                out += Array("\nstream\n".utf8) + payload + Array("\nendstream\nendobj\n".utf8)
            } else {
                out += b[obj.bodyStart..<obj.bodyEnd]
                out += Array("\nendobj\n".utf8)
            }
        }

        let highest = (Array(written.keys) + Array(pdf.packed.keys) + [0]).max()!
        guard highest < PdfFile.maxObject else { throw ShrinkError("This PDF can't be made smaller: it numbers its parts past 8 million") }
        let xref = highest + 1
        let size = xref + 1
        let xrefOffset = out.count
        var rows = [UInt8](repeating: 0, count: size * 7)
        func row(_ at: Int, _ type: UInt8, _ a: Int, _ g: Int) {
            rows[at] = type
            for k in 0..<4 { rows[at + 1 + k] = UInt8(truncatingIfNeeded: a >> (8 * (3 - k))) }
            rows[at + 5] = UInt8(truncatingIfNeeded: g >> 8); rows[at + 6] = UInt8(truncatingIfNeeded: g)
        }
        for n in 0..<size {
            if n == xref { row(n * 7, 1, xrefOffset, 0) }
            else if let w = written[n] { row(n * 7, 1, w.offset, min(w.gen, 65535)) }
            else if let p = pdf.packed[n], written[p.stream] != nil { row(n * 7, 2, p.stream, p.index) }
            else { row(n * 7, 0, 0, n == 0 ? 65535 : 0) }
        }
        let z = Flate.compress(rows)
        out += Array("\(xref) 0 obj\n<< /Type /XRef /Size \(size) /W [1 4 2] /Filter /FlateDecode /Length \(z.count)".utf8)
        for key in ["Root", "Info", "ID"] {
            if let t = pdf.trailer.get(key) { out += Array(" /\(key) ".utf8) + t.raw }
        }
        out += Array(" >>\nstream\n".utf8) + z + Array("\nendstream\nendobj\nstartxref\n\(xrefOffset)\n%%EOF\n".utf8)
        progress?(1)
        return Data(out)
    }

    static func shrinkStream(_ pdf: PdfFile, _ n: Int, _ d: PdfValue, _ payload: [UInt8], _ masks: Set<Int>, _ level: ShrinkLevel,
                             _ pictures: PictureShrinker?) -> (dict: [UInt8], payload: [UInt8])? {
        guard d.kind == .dict else { return nil }
        let filters = pdf.filters(d)
        if d.get("Subtype")?.isName("Image") == true {
            guard let pictures, !masks.contains(n), d.get("ImageMask") == nil, d.get("Decode") == nil, d.get("SMaskInData") == nil else { return nil }
            if d.get("Mask")?.kind == .array { return nil }  // colour-key masks need the exact colours
            let w = pdf.intValue(d.get("Width")) ?? 0, h = pdf.intValue(d.get("Height")) ?? 0
            let bpc = pdf.intValue(d.get("BitsPerComponent"))
            // Sizes past 100,000 pixels are not real pictures; they would also overflow w * h * colours.
            guard w > 0, h > 0, w <= 100_000, h <= 100_000, w * h >= 64 * 64, payload.count >= 20_000, let filters else { return nil }
            let colours = pdf.colourCount(d.get("ColorSpace"))
            guard let unwrapped = PdfFile.unwrap(filters, payload) else { return nil }
            let (rest, bytes) = unwrapped
            let smaller: Data?
            let expected: Int
            if rest.count == 1 && (rest[0] == "DCTDecode" || rest[0] == "DCT") {
                let comps = jpegComponents(bytes)
                guard comps == 1 || comps == 3, colours == nil || colours == comps else { return nil }
                smaller = pictures(ShrinkPicture(Data(bytes), .jpeg, width: w, height: h), level)
                expected = comps
            } else if (rest.isEmpty || (rest.count == 1 && (rest[0] == "FlateDecode" || rest[0] == "Fl"))), bpc == 8, let c = colours, c == 1 || c == 3 {
                guard var raw = pdf.decode(d, payload), raw.count >= w * h * c else { return nil }
                if raw.count > w * h * c { raw = Array(raw[0..<(w * h * c)]) }
                smaller = pictures(ShrinkPicture(Data(raw), c == 1 ? .gray : .rgb, width: w, height: h), level)
                expected = c
            } else { return nil }
            guard let made = smaller, Double(made.count) <= Double(payload.count) * 0.9 else { return nil }
            let jpeg = [UInt8](made)
            guard let size = jpegSize(jpeg) else { return nil }
            var changes = [String: [UInt8]]()
            if jpegComponents(jpeg) != expected {
                // A grey picture saved as a colour JPEG: fine for plain grey, which becomes plain RGB. Others stay as they are.
                guard expected == 1, let cs = pdf.resolve(d.get("ColorSpace")), cs.kind == .name, ["DeviceGray", "G", "CalGray"].contains(cs.text) else { return nil }
                changes["ColorSpace"] = Array("/DeviceRGB".utf8)
            }
            changes["Filter"] = Array("/DCTDecode".utf8)
            changes["Width"] = Array(String(size.w).utf8)
            changes["Height"] = Array(String(size.h).utf8)
            changes["BitsPerComponent"] = Array("8".utf8)
            changes["Length"] = Array(String(jpeg.count).utf8)
            return (setKeys(d, changes, remove: ["DecodeParms"]), jpeg)
        }
        // Without loss: streams stored without any compression.
        guard let filters, filters.isEmpty, payload.count >= 1024 else { return nil }
        if let t = d.get("Type"), t.kind == .name, ["Metadata", "XRef", "ObjStm"].contains(t.text) { return nil }
        let packed = Flate.compress(payload)
        guard Double(packed.count) <= Double(payload.count) * 0.9 else { return nil }
        return (setKeys(d, ["Filter": Array("/FlateDecode".utf8), "Length": Array(String(packed.count).utf8)]), packed)
    }

    /// A dictionary written again with some values changed (or added) and some keys removed.
    static func setKeys(_ d: PdfValue, _ changes: [String: [UInt8]], remove: Set<String> = []) -> [UInt8] {
        var o = Array("<<".utf8)
        var seen = Set<String>()
        for item in d.items {
            if remove.contains(item.key) { continue }
            if changes[item.key] != nil, !seen.insert(item.key).inserted { continue }
            o.append(0x0A)
            o.append(contentsOf: item.keyRaw)
            o.append(0x20)
            o.append(contentsOf: changes[item.key] ?? item.value.raw)
        }
        for key in changes.keys.sorted() where !seen.contains(key) { o += Array("\n/\(key) ".utf8) + changes[key]! }
        return o + Array("\n>>".utf8)
    }
}

// MARK: - Deflate (Apple's Compression via NSData) and zlib framing

enum Flate {
    /// zlib-wrapped deflate (what PDFs call FlateDecode).
    static func compress(_ data: [UInt8]) -> [UInt8] {
        let raw = (try? (Data(data) as NSData).compressed(using: .zlib) as Data).map { [UInt8]($0) } ?? []
        var a: UInt32 = 1, b: UInt32 = 0
        for x in data {
            a = (a + UInt32(x)) % 65521
            b = (b + a) % 65521
        }
        let adler = b << 16 | a
        var out: [UInt8] = [0x78, 0xDA]
        out.append(contentsOf: raw)
        for shift in [24, 16, 8, 0] { out.append(UInt8(truncatingIfNeeded: adler >> UInt32(shift))) }
        return out
    }

    /// Raw deflate (ZIP entries).
    static func deflate(_ data: [UInt8]) -> [UInt8]? {
        (try? (Data(data) as NSData).compressed(using: .zlib) as Data).map { [UInt8]($0) }
    }

    /// The most one stream may unpack to. A small file can hold a "zip bomb" that unpacks to gigabytes; such a stream
    /// is left as it is (PDF) or the file is refused (Office) instead of filling the memory.
    public static let maxInflated = 256 * 1024 * 1024

    private struct TooBig: Error {}

    /// True when raw deflate data unpacks to more than `max` bytes (counted as it unpacks; nothing is kept).
    static func unpacksBeyond(_ data: [UInt8], _ max: Int) -> Bool {
        var total = 0
        do {
            let filter = try OutputFilter(.decompress, using: .zlib) { chunk in
                total += chunk?.count ?? 0
                if total > max { throw TooBig() }
            }
            try filter.write(Data(data))
            try filter.finalize()
        } catch {}
        return total > max
    }

    static func inflateRaw(_ data: [UInt8]) -> [UInt8]? {
        if data.isEmpty { return [] }
        if unpacksBeyond(data, maxInflated) { return nil }
        return (try? (Data(data) as NSData).decompressed(using: .zlib) as Data).map { [UInt8]($0) }
    }

    /// zlib-wrapped: the two header bytes are skipped (and the checksum at the end ignored).
    static func inflate(_ data: [UInt8]) -> [UInt8]? {
        guard data.count >= 2 else { return nil }
        let start = (data[0] & 0x0F) == 8 && (UInt16(data[0]) << 8 | UInt16(data[1])) % 31 == 0 ? 2 : 0
        let body = Array(data[start...])
        if let whole = inflateRaw(body) { return whole }
        return data.count > start + 4 ? inflateRaw(Array(body.dropLast(4))) : nil
    }
}

// MARK: - ZIP (for Office files): reads stored and deflated entries, writes deflated ones

enum OfficeZip {
    struct Entry { let name: String; let data: [UInt8]; let dosTime: UInt16; let dosDate: UInt16 }

    static func u16(_ b: [UInt8], _ i: Int) -> Int { Int(b[i]) | Int(b[i + 1]) << 8 }
    static func u32(_ b: [UInt8], _ i: Int) -> Int { u16(b, i) | u16(b, i + 2) << 16 }

    static func read(_ b: [UInt8]) throws -> [Entry] {
        let bad = ShrinkError("This file can't be read: it isn't a complete Office file")
        var end = -1
        var i = b.count - 22
        while i >= max(0, b.count - 65_557) { if b[i] == 0x50, b[i + 1] == 0x4B, b[i + 2] == 5, b[i + 3] == 6 { end = i; break }; i -= 1 }
        guard end >= 0 else { throw bad }
        let count = u16(b, end + 10)
        var p = u32(b, end + 16)
        var entries = [Entry]()
        for _ in 0..<count {
            guard p + 46 <= b.count, u32(b, p) == 0x0201_4B50 else { throw bad }
            let method = u16(b, p + 10), time = UInt16(u16(b, p + 12)), date = UInt16(u16(b, p + 14))
            let packed = u32(b, p + 20), nameLength = u16(b, p + 28), extra = u16(b, p + 30), comment = u16(b, p + 32)
            let local = u32(b, p + 42)
            guard packed != 0xFFFF_FFFF, local != 0xFFFF_FFFF, p + 46 + nameLength <= b.count else { throw ShrinkError("Files this large can't be made smaller yet") }
            let name = String(decoding: b[(p + 46)..<(p + 46 + nameLength)], as: UTF8.self)
            p += 46 + nameLength + extra + comment
            guard local + 30 <= b.count, u32(b, local) == 0x0403_4B50 else { throw bad }
            let start = local + 30 + u16(b, local + 26) + u16(b, local + 28)
            guard start + packed <= b.count else { throw bad }
            let raw = Array(b[start..<(start + packed)])
            let data: [UInt8]
            switch method {
            case 0: data = raw
            case 8:
                if Flate.unpacksBeyond(raw, Flate.maxInflated) {
                    throw ShrinkError("This file can't be made smaller: a part of it unpacks to more than 256 MB")
                }
                guard let d = Flate.inflateRaw(raw) else { throw bad }
                data = d
            default: throw ShrinkError("This file uses a kind of compression that can't be read")
            }
            if name.hasSuffix("/") && data.isEmpty { entries.append(Entry(name: name, data: [], dosTime: time, dosDate: date)); continue }
            entries.append(Entry(name: name, data: data, dosTime: time, dosDate: date))
        }
        return entries
    }

    struct Writer {
        var out = [UInt8]()
        var central = [UInt8]()
        var count = 0

        static func le16(_ v: Int) -> [UInt8] { [UInt8(truncatingIfNeeded: v), UInt8(truncatingIfNeeded: v >> 8)] }
        static func le32(_ v: Int) -> [UInt8] { le16(v) + le16(v >> 16) }

        mutating func add(_ name: String, _ data: [UInt8], compress: Bool, dosTime: UInt16, dosDate: UInt16) {
            let packed = compress ? Flate.deflate(data) : nil
            let useDeflate = packed != nil && packed!.count < data.count
            let body = useDeflate ? packed! : data
            let crc = ShrinkCRC.of(data)
            let n = Array(name.utf8)
            // version, flags (UTF-8 names), method, time, date, CRC, sizes, name length, extra length
            var common = [UInt8]()
            for v in [20, 0x0800, useDeflate ? 8 : 0, Int(dosTime), Int(dosDate)] { common.append(contentsOf: Self.le16(v)) }
            for v in [Int(crc), body.count, data.count] { common.append(contentsOf: Self.le32(v)) }
            common.append(contentsOf: Self.le16(n.count))
            common.append(contentsOf: Self.le16(0))
            let offset = out.count
            out.append(contentsOf: Self.le32(0x0403_4B50))
            out.append(contentsOf: common)
            out.append(contentsOf: n)
            out.append(contentsOf: body)
            central.append(contentsOf: Self.le32(0x0201_4B50))
            central.append(contentsOf: Self.le16(20))
            central.append(contentsOf: common)
            for _ in 0..<3 { central.append(contentsOf: Self.le16(0)) }  // comment, disk, internal attributes
            central.append(contentsOf: Self.le32(0))  // external attributes
            central.append(contentsOf: Self.le32(offset))
            central.append(contentsOf: n)
            count += 1
        }

        mutating func finish() -> [UInt8] {
            let start = out.count
            var all = out
            all.append(contentsOf: central)
            all.append(contentsOf: Self.le32(0x0605_4B50))
            for v in [0, 0, count, count] { all.append(contentsOf: Self.le16(v)) }
            all.append(contentsOf: Self.le32(central.count))
            all.append(contentsOf: Self.le32(start))
            all.append(contentsOf: Self.le16(0))
            return all
        }
    }
}

enum ShrinkCRC {
    static let table: [UInt32] = (0..<256).map { i -> UInt32 in
        var c = UInt32(i)
        for _ in 0..<8 { c = c & 1 != 0 ? 0xEDB8_8320 ^ (c >> 1) : c >> 1 }
        return c
    }

    static func of(_ data: [UInt8]) -> UInt32 {
        var c: UInt32 = 0xFFFF_FFFF
        for x in data { c = table[Int((c ^ UInt32(x)) & 0xFF)] ^ (c >> 8) }
        return c ^ 0xFFFF_FFFF
    }
}

// MARK: - Just enough of a PDF reader: values, objects, cross-reference data and Flate/ASCII filters

enum PdfKind { case dict, array, string, name, number, ref, keyword, junk }

final class PdfValue {
    let kind: PdfKind
    let buffer: [UInt8]
    let start: Int
    var end: Int
    var text = ""
    var number = 0.0
    var refNumber = 0
    var items = [(key: String, keyRaw: [UInt8], value: PdfValue)]()
    var elements = [PdfValue]()

    init(_ kind: PdfKind, _ buffer: [UInt8], _ start: Int, _ end: Int) {
        self.kind = kind; self.buffer = buffer; self.start = start; self.end = end
    }

    var raw: [UInt8] { Array(buffer[start..<end]) }
    func get(_ key: String) -> PdfValue? { items.first { $0.key == key }?.value }
    func isName(_ n: String) -> Bool { kind == .name && text == n }
    var isInt: Bool { kind == .number && number == number.rounded(.down) && abs(number) < Double(Int32.max) }
}

struct PdfObject {
    let number: Int
    let generation: Int
    let value: PdfValue
    let bodyStart: Int
    let bodyEnd: Int
    let stream: (start: Int, end: Int)?
}

final class PdfFile {
    let b: [UInt8]
    var offsets = [Int: (offset: Int, gen: Int)?]()
    var packed = [Int: (stream: Int, index: Int)]()
    var trailer: PdfValue!
    var objectStreams = [Int: (index: [(number: Int, offset: Int)], data: [UInt8])]()

    init(_ data: [UInt8]) throws {
        b = data
        var t: PdfValue?
        do { t = try readXref() } catch { offsets.removeAll(); packed.removeAll() }
        if t?.get("Root") == nil || offsets.isEmpty { t = try rebuild() }
        trailer = t
        if trailer.get("Encrypt") != nil { throw ShrinkError("This PDF is protected with a password") }
    }

    // values

    static func white(_ c: UInt8) -> Bool { c == 0 || c == 9 || c == 10 || c == 12 || c == 13 || c == 32 }
    static func delim(_ c: UInt8) -> Bool { "()<>[]{}/%".utf8.contains(c) }

    static func skip(_ b: [UInt8], _ p: Int) -> Int {
        var p = p
        while p < b.count {
            if white(b[p]) { p += 1 } else if b[p] == 0x25 { while p < b.count && b[p] != 10 && b[p] != 13 { p += 1 } } else { break }
        }
        return p
    }

    static func regular(_ b: [UInt8], _ p: Int) -> Int {
        var p = p
        while p < b.count && !white(b[p]) && !delim(b[p]) { p += 1 }
        return p
    }

    static func starts(_ b: [UInt8], _ p: Int, _ s: String) -> Bool {
        let u = Array(s.utf8)
        guard p + u.count <= b.count else { return false }
        for i in 0..<u.count where b[p + i] != u[i] { return false }
        return true
    }

    /// One value at p ("n g R" becomes a reference); its end is where the next one starts.
    static func parse(_ b: [UInt8], _ at: Int, depth: Int = 0) throws -> PdfValue {
        guard depth < 200 else { throw ShrinkError("This PDF can't be read: values nested too deeply") }
        var p = skip(b, at)
        guard p < b.count else { throw ShrinkError("This PDF can't be read: it ends too early") }
        let s = p
        let c = b[p]
        if starts(b, p, "<<") {
            p += 2
            let v = PdfValue(.dict, b, s, s)
            while true {
                p = skip(b, p)
                guard p < b.count else { throw ShrinkError("This PDF can't be read: a dictionary has no end") }
                if starts(b, p, ">>") { p += 2; break }
                if b[p] != 0x2F { p = try parse(b, p, depth: depth + 1).end; continue }
                let key = try parse(b, p, depth: depth + 1)
                p = skip(b, key.end)
                if starts(b, p, ">>") { p += 2; break }
                let value = try parse(b, p, depth: depth + 1)
                p = value.end
                v.items.append((key: key.text, keyRaw: key.raw, value: value))
            }
            v.end = p
            return v
        }
        if c == 0x5B {
            p += 1
            let v = PdfValue(.array, b, s, s)
            while true {
                p = skip(b, p)
                guard p < b.count else { throw ShrinkError("This PDF can't be read: an array has no end") }
                if b[p] == 0x5D { p += 1; break }
                let e = try parse(b, p, depth: depth + 1)
                p = e.end
                v.elements.append(e)
            }
            v.end = p
            return v
        }
        if c == 0x28 {
            var level = 0
            while p < b.count {
                if b[p] == 0x5C { p += 2; continue }
                if b[p] == 0x28 { level += 1 } else if b[p] == 0x29 { level -= 1; if level == 0 { break } }
                p += 1
            }
            return PdfValue(.string, b, s, min(p + 1, b.count))
        }
        if c == 0x3C {
            guard let e = b[p...].firstIndex(of: 0x3E) else { throw ShrinkError("This PDF can't be read: a string has no end") }
            return PdfValue(.string, b, s, e + 1)
        }
        if c == 0x2F {
            p = regular(b, p + 1)
            let v = PdfValue(.name, b, s, p)
            var text = String(decoding: b[(s + 1)..<p], as: UTF8.self)
            if text.contains("#") {
                var out = [UInt8](), i = s + 1
                while i < p {
                    if b[i] == 0x23, i + 2 < p + 1, let x = UInt8(String(decoding: b[(i + 1)..<min(p, i + 3)], as: UTF8.self), radix: 16) { out.append(x); i += 3 }
                    else { out.append(b[i]); i += 1 }
                }
                text = String(decoding: out, as: UTF8.self)
            }
            v.text = text
            return v
        }
        let e = regular(b, p)
        if e == p { return PdfValue(.junk, b, s, p + 1) }
        let token = String(decoding: b[p..<e], as: UTF8.self)
        p = e
        if token.contains(where: \.isNumber), let number = Double(token), !token.contains("e"), !token.contains("E"), !token.lowercased().contains("n") {
            if !token.contains("."), number >= 0, number < Double(Int32.max) {
                let q = skip(b, p), e2 = regular(b, q)
                if e2 > q, b[q..<e2].allSatisfy({ $0 >= 0x30 && $0 <= 0x39 }) {
                    let r = skip(b, e2)
                    if r < b.count, b[r] == 0x52, r + 1 >= b.count || white(b[r + 1]) || delim(b[r + 1]) {
                        let v = PdfValue(.ref, b, s, r + 1)
                        v.refNumber = Int(number)
                        return v
                    }
                }
            }
            let v = PdfValue(.number, b, s, p)
            v.number = number
            return v
        }
        let v = PdfValue(.keyword, b, s, p)
        v.text = token
        return v
    }

    // objects

    func object(at offset: Int) throws -> PdfObject {
        guard offset >= 0, offset < b.count else { throw ShrinkError("an object is outside the file") }
        let n = try Self.parse(b, offset), g = try Self.parse(b, n.end), kw = try Self.parse(b, g.end)
        guard n.isInt, g.isInt, kw.kind == .keyword, kw.text == "obj" else { throw ShrinkError("no object at \(offset)") }
        let bodyStart = Self.skip(b, kw.end)
        let value = try Self.parse(b, bodyStart)
        var bodyEnd = value.end
        let p = Self.skip(b, value.end)
        var stream: (start: Int, end: Int)?
        if value.kind == .dict, Self.starts(b, p, "stream") {
            var start = p + 6
            if start < b.count, b[start] == 13 { start += 1 }
            if start < b.count, b[start] == 10 { start += 1 }
            let end: Int
            if let l = intValue(value.get("Length")), l >= 0, start + l <= b.count, endstream(at: start + l) { end = start + l }
            else {
                guard let e = index(of: "endstream", from: start) else { throw ShrinkError("a stream has no end") }
                var last = e
                while last > start, b[last - 1] == 10 || b[last - 1] == 13 { last -= 1 }
                end = last
            }
            stream = (start: start, end: end)
            bodyEnd = end
        }
        return PdfObject(number: Int(n.number), generation: Int(g.number), value: value, bodyStart: bodyStart, bodyEnd: bodyEnd, stream: stream)
    }

    func endstream(at p: Int) -> Bool { Self.starts(b, Self.skipWhite(b, p), "endstream") }

    static func skipWhite(_ b: [UInt8], _ p: Int) -> Int {
        var p = p
        while p < b.count && white(b[p]) { p += 1 }
        return p
    }

    func index(of s: String, from: Int) -> Int? {
        let u = Array(s.utf8)
        var i = from
        while i + u.count <= b.count {
            if b[i] == u[0], Self.starts(b, i, s) { return i }
            i += 1
        }
        return nil
    }

    func get(_ number: Int) -> PdfValue? {
        if let e = offsets[number] { return e.flatMap { try? object(at: $0.offset).value } }
        if let p = packed[number], let os = try? objectStream(p.stream), p.index < os.index.count {
            return try? Self.parse(os.data, os.index[p.index].offset)
        }
        return nil
    }

    func resolve(_ v: PdfValue?) -> PdfValue? { v?.kind == .ref ? get(v!.refNumber) : v }

    func intValue(_ v: PdfValue?) -> Int? {
        guard let x = resolve(v), x.isInt else { return nil }
        return Int(x.number)
    }

    func objectStream(_ number: Int) throws -> (index: [(number: Int, offset: Int)], data: [UInt8]) {
        if let known = objectStreams[number] { return known }
        objectStreams[number] = ([], [])  // a stream that names itself ends here
        guard let e = offsets[number], let at = e else { return ([], []) }
        let obj = try object(at: at.offset)
        guard let span = obj.stream else { return ([], []) }
        let data = decode(obj.value, Array(b[span.start..<span.end])) ?? []
        // A negative count or a number that is not a whole number would stop the app (Swift traps on them).
        let count = max(0, intValue(obj.value.get("N")) ?? 0), first = intValue(obj.value.get("First")) ?? 0
        var index = [(number: Int, offset: Int)](), p = 0
        for _ in 0..<count {
            guard let a = try? Self.parse(data, p), let o = try? Self.parse(data, a.end), a.isInt, o.isInt else { break }
            index.append((number: Int(a.number), offset: first + Int(o.number)))
            p = o.end
        }
        objectStreams[number] = (index, data)
        return (index, data)
    }

    // cross-reference data

    func readXref() throws -> PdfValue? {
        guard let at = lastIndex(of: "startxref") else { throw ShrinkError("no startxref") }
        let offset = try Self.parse(b, at + 9)
        guard offset.isInt else { throw ShrinkError("bad startxref") }
        var first: PdfValue?
        var seen = Set<Int>()
        var next: Int? = Int(offset.number)
        while let pos = next, pos >= 0, pos < b.count, seen.insert(pos).inserted {
            let t = try readSection(pos, hybrid: true)
            if first == nil { first = t }
            next = intValue(t.get("Prev"))
        }
        return first
    }

    func lastIndex(of s: String) -> Int? {
        let u = Array(s.utf8)
        var i = b.count - u.count
        while i >= 0 { if b[i] == u[0], Self.starts(b, i, s) { return i }; i -= 1 }
        return nil
    }

    /// Object numbers past this are not real (a PDF has at most a few million objects); the table written at the end
    /// has seven bytes for each number up to the highest, so a huge one would need gigabytes.
    static let maxObject = 8_000_000

    func add(_ n: Int, _ at: (offset: Int, gen: Int)?) {
        guard (0...Self.maxObject).contains(n) else { return }
        if offsets[n] == nil && packed[n] == nil { offsets[n] = .some(at) }
    }

    func readSection(_ pos: Int, hybrid: Bool, fillFree: Bool = false) throws -> PdfValue {
        var p = Self.skip(b, pos)
        if Self.starts(b, p, "xref") {
            p += 4
            while true {
                p = Self.skip(b, p)
                if Self.starts(b, p, "trailer") { p += 7; break }
                let first = try Self.parse(b, p), count = try Self.parse(b, first.end)
                guard first.isInt, count.isInt, count.number >= 0 else { throw ShrinkError("bad cross-reference table") }
                p = Self.skip(b, count.end)
                for i in 0..<Int(count.number) {
                    guard p + 18 <= b.count, let off = Int(String(decoding: b[p..<(p + 10)], as: UTF8.self)),
                          let gen = Int(String(decoding: b[(p + 11)..<(p + 16)], as: UTF8.self)) else { throw ShrinkError("bad cross-reference entry") }
                    let n = Int(first.number) + i
                    add(n, b[p + 17] == 0x6E ? (offset: off, gen: gen) : nil)
                    p += 20
                    if p - 1 < b.count, b[p - 1] != 10, b[p - 1] != 13, b[p - 1] != 32 { p -= 1 }
                }
            }
            let t = try Self.parse(b, p)
            // A hybrid file: objects packed in object streams are "free" in the table and listed in this stream.
            if hybrid, let stm = intValue(t.get("XRefStm")) { _ = try? readSection(stm, hybrid: false, fillFree: true) }
            return t
        }
        let obj = try object(at: pos)
        guard obj.value.get("Type")?.isName("XRef") == true, let span = obj.stream else { throw ShrinkError("not a cross-reference stream") }
        let d = obj.value
        guard let data = decode(d, Array(b[span.start..<span.end])) else { throw ShrinkError("bad cross-reference stream") }
        // Only whole numbers in range: Int(…) of anything else would stop the app.
        let w = (resolve(d.get("W"))?.elements ?? []).map { $0.isInt ? Int($0.number) : -1 }
        guard w.count == 3, w.allSatisfy({ $0 >= 0 && $0 <= 8 }) else { throw ShrinkError("bad /W") }
        let size = intValue(d.get("Size")) ?? 0
        let idx = resolve(d.get("Index"))?.elements.map { $0.isInt ? Int($0.number) : 0 } ?? [0, size]
        let step = w.reduce(0, +)
        guard step > 0 else { throw ShrinkError("bad /W") }
        var r = 0
        func field(_ at: Int, _ len: Int) -> Int { var v = 0; for k in 0..<len { v = v << 8 | Int(data[at + k]) }; return v }
        var k = 0
        while k + 1 < idx.count {
            var n = idx[k]
            while n < idx[k] + idx[k + 1] && r + step <= data.count {
                let type = w[0] == 0 ? 1 : field(r, w[0])
                let f1 = field(r + w[0], w[1]), f2 = field(r + w[0] + w[1], w[2])
                defer { n += 1; r += step }
                guard (0...Self.maxObject).contains(n), f1 >= 0, f1 <= Self.maxObject || type == 1 else { continue }
                if packed[n] != nil { continue }
                if let had = offsets[n], had != nil || !fillFree || type == 0 { continue }
                if type == 1 { offsets[n] = .some((offset: f1, gen: f2)) }
                else if type == 2 { offsets[n] = nil; packed[n] = (stream: f1, index: f2) }
                else { offsets[n] = .some(nil) }
            }
            k += 2
        }
        return d
    }

    /// Damaged cross-reference data: every "n g obj" in the file (the last of each number wins).
    func rebuild() throws -> PdfValue {
        offsets.removeAll(); packed.removeAll(); objectStreams.removeAll()
        var t: PdfValue?
        var i = 0
        while i < b.count {
            // "n g obj" with n not following another digit
            if b[i] >= 0x30, b[i] <= 0x39, i == 0 || !(b[i - 1] >= 0x30 && b[i - 1] <= 0x39) {
                var j = i
                while j < b.count, b[j] >= 0x30, b[j] <= 0x39 { j += 1 }
                let n = Int(String(decoding: b[i..<j], as: UTF8.self))
                var k = j
                while k < b.count, Self.white(b[k]) { k += 1 }
                if k > j {
                    var m = k
                    while m < b.count, b[m] >= 0x30, b[m] <= 0x39 { m += 1 }
                    let g = Int(String(decoding: b[k..<m], as: UTF8.self))
                    var q = m
                    while q < b.count, Self.white(b[q]) { q += 1 }
                    if m > k, q > m, Self.starts(b, q, "obj"), q + 3 >= b.count || !(b[q + 3] >= 0x61 && b[q + 3] <= 0x7A), let n, let g,
                       n <= Self.maxObject {
                        offsets[n] = .some((offset: i, gen: g))
                        i = q + 3
                        continue
                    }
                }
                i = j
                continue
            }
            if b[i] == 0x74, Self.starts(b, i, "trailer"), let v = try? Self.parse(b, i + 7), v.kind == .dict, v.get("Root") != nil { t = v }
            i += 1
        }
        for (n, e) in offsets {
            guard let at = e, let obj = try? object(at: at.offset) else { continue }
            let type = obj.value.get("Type")
            if type?.isName("XRef") == true, obj.value.get("Root") != nil { t = obj.value }
            if type?.isName("ObjStm") == true, let os = try? objectStream(n) {
                for (k, item) in os.index.enumerated() where packed[item.number] == nil { packed[item.number] = (stream: n, index: k) }
            }
        }
        if t == nil {
            for n in offsets.keys.sorted() {
                if let v = get(n), v.kind == .dict, v.get("Type")?.isName("Catalog") == true {
                    t = try Self.parse(Array("<< /Root \(n) 0 R >>".utf8), 0)
                    break
                }
            }
        }
        guard let found = t else { throw ShrinkError("This PDF can't be read: it has no document catalogue") }
        return found
    }

    // filters

    /// The stream's filter names (empty when none), or nil when they can't be read.
    func filters(_ d: PdfValue) -> [String]? {
        guard let f = resolve(d.get("Filter")) else { return [] }
        if f.kind == .name { return [f.text] }
        if f.kind == .array, f.elements.allSatisfy({ $0.kind == .name }) { return f.elements.map(\.text) }
        return nil
    }

    /// The stream's data with its filters undone (only Flate, PNG predictors and the ASCII ones), or nil.
    func decode(_ d: PdfValue, _ data: [UInt8]) -> [UInt8]? {
        guard let names = filters(d), let unwrapped = Self.unwrap(names, data) else { return nil }
        let (rest, bytes) = unwrapped
        if rest.isEmpty { return bytes }
        guard rest.count == 1, rest[0] == "FlateDecode" || rest[0] == "Fl" else { return nil }
        var parms = resolve(d.get("DecodeParms"))
        if parms?.kind == .array { parms = parms!.elements.last.flatMap { resolve($0) } }
        guard let raw = Flate.inflate(bytes) else { return nil }
        return Self.unpredict(raw, parms)
    }

    static func unwrap(_ names: [String], _ data: [UInt8]) -> ([String], [UInt8])? {
        var i = 0
        var d = data
        while i < names.count, ["ASCII85Decode", "A85", "ASCIIHexDecode", "AHx"].contains(names[i]) {
            guard let x = names[i].hasPrefix("ASCII8") || names[i] == "A85" ? ascii85(d) : asciiHex(d) else { return nil }
            d = x
            i += 1
        }
        return (Array(names[i...]), d)
    }

    static func ascii85(_ data: [UInt8]) -> [UInt8]? {
        var o = [UInt8](), group: UInt64 = 0, n = 0
        var body = data[...]
        if let e = (0..<max(0, data.count - 1)).first(where: { data[$0] == 0x7E && data[$0 + 1] == 0x3E }) { body = data[0..<e] }
        for c in body {
            if white(c) { continue }
            if c == 0x7A && n == 0 { o += [0, 0, 0, 0]; continue }
            guard c >= 33, c <= 117 else { return nil }
            group = group * 85 + UInt64(c - 33)
            n += 1
            if n == 5 {
                guard group <= 0xFFFF_FFFF else { return nil }
                o += [UInt8(group >> 24), UInt8(group >> 16 & 0xFF), UInt8(group >> 8 & 0xFF), UInt8(group & 0xFF)]
                group = 0; n = 0
            }
        }
        if n == 1 { return nil }
        if n > 0 {
            for _ in n..<5 { group = group * 85 + 84 }
            let bytes = [UInt8(group >> 24 & 0xFF), UInt8(group >> 16 & 0xFF), UInt8(group >> 8 & 0xFF), UInt8(group & 0xFF)]
            o += bytes[0..<(n - 1)]
        }
        return o
    }

    static func asciiHex(_ data: [UInt8]) -> [UInt8]? {
        var o = [UInt8](), high: UInt8?
        for c in data {
            if c == 0x3E { break }
            if white(c) { continue }
            guard let v = UInt8(String(UnicodeScalar(c)), radix: 16) else { return nil }
            if let h = high { o.append(h << 4 | v); high = nil } else { high = v }
        }
        if let h = high { o.append(h << 4) }
        return o
    }

    /// Undoes PNG predictors (10-15). Nil for TIFF predictors or bad data.
    static func unpredict(_ data: [UInt8], _ parms: PdfValue?) -> [UInt8]? {
        func p(_ key: String, _ fallback: Int) -> Int { parms?.get(key).flatMap { $0.isInt ? Int($0.number) : nil } ?? fallback }
        let predictor = p("Predictor", 1)
        if predictor == 1 { return data }
        if predictor < 10 { return nil }
        let colours = p("Colors", 1), bpc = p("BitsPerComponent", 8), columns = p("Columns", 1)
        // Real values only: larger ones would overflow the products below, which stops the app.
        guard (1...32).contains(colours), [1, 2, 4, 8, 16].contains(bpc), (1...1_000_000).contains(columns) else { return nil }
        let bpp = max(1, colours * bpc / 8)
        let row = (colours * bpc * columns + 7) / 8
        guard row > 0 else { return nil }
        let rows = data.count / (row + 1)
        var o = [UInt8](repeating: 0, count: rows * row)
        var prev = [UInt8](repeating: 0, count: row)
        var line = [UInt8](repeating: 0, count: row)
        for r in 0..<rows {
            let i = r * (row + 1)
            let f = data[i]
            for x in 0..<row { line[x] = data[i + 1 + x] }
            for x in 0..<row {
                let a = x >= bpp ? Int(line[x - bpp]) : 0, up = Int(prev[x]), c = x >= bpp ? Int(prev[x - bpp]) : 0
                switch f {
                case 0: break
                case 1: line[x] = line[x] &+ UInt8(a)
                case 2: line[x] = line[x] &+ UInt8(up)
                case 3: line[x] = line[x] &+ UInt8((a + up) >> 1)
                case 4:
                    let pa = abs(up - c), pb = abs(a - c), pc = abs(a + up - 2 * c)
                    line[x] = line[x] &+ UInt8(pa <= pb && pa <= pc ? a : pb <= pc ? up : c)
                default: return nil
                }
            }
            o.replaceSubrange((r * row)..<((r + 1) * row), with: line)
            swap(&prev, &line)
        }
        return o
    }

    /// How many colour components a colour space has, when it's plain grey or RGB (directly or as ICC).
    func colourCount(_ v: PdfValue?) -> Int? {
        guard let cs = resolve(v) else { return nil }
        if cs.kind == .name {
            switch cs.text {
            case "DeviceRGB", "RGB", "CalRGB": return 3
            case "DeviceGray", "G", "CalGray": return 1
            default: return nil
            }
        }
        if cs.kind == .array, let first = cs.elements.first, first.kind == .name {
            switch first.text {
            case "CalRGB": return 3
            case "CalGray": return 1
            case "ICCBased":
                guard cs.elements.count > 1, cs.elements[1].kind == .ref, let e = offsets[cs.elements[1].refNumber], let at = e,
                      let n = try? intValue(object(at: at.offset).value.get("N")), n == 1 || n == 3 else { return nil }
                return n
            default: return nil
            }
        }
        return nil
    }
}
