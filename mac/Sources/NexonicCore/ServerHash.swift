import Foundation

/// The whole file's hash as the server states it, so every download can be checked without typing a checksum:
/// `Repr-Digest`/`Digest` (RFC 9530 / 3230) and Google Cloud Storage's `x-goog-hash`, which describe the whole file even
/// on a range answer. `Content-MD5` is left out: on a range answer it covers only the part sent. Same as Windows/Linux.
public enum ServerHash {
    /// "sha256:…" / "md5:…" (hex), the strongest one offered, or nil.
    public static func from(_ response: HTTPURLResponse) -> String? {
        var found: [(rank: Int, value: String)] = []
        for name in ["Repr-Digest", "Digest", "x-goog-hash"] {
            if let v = response.value(forHTTPHeaderField: name) { found += parse(v) }
        }
        return found.max(by: { $0.rank < $1.rank })?.value
    }

    public static func parse(_ header: String) -> [(rank: Int, value: String)] {
        var out: [(rank: Int, value: String)] = []
        for item in header.split(separator: ",") {
            guard let eq = item.firstIndex(of: "=") else { continue }
            let algo = item[..<eq].trimmingCharacters(in: .whitespaces).lowercased()
            let b64 = item[item.index(after: eq)...].trimmingCharacters(in: CharacterSet(charactersIn: " :\""))
            let spec: (Int, String, Int)
            switch algo {
            case "sha-512": spec = (4, "sha512", 64)
            case "sha-256": spec = (3, "sha256", 32)
            case "md5": spec = (1, "md5", 16)
            default: continue
            }
            guard let raw = Data(base64Encoded: b64), raw.count == spec.2 else { continue }
            out.append((spec.0, "\(spec.1):" + raw.map { String(format: "%02x", $0) }.joined()))
        }
        return out
    }
}
