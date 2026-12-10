import Foundation

/// Unpack when finished: a stop for "zip bombs". The system's ditto and tar tools have no limit of their own, so the
/// app watches the free space of the disk it unpacks to and stops the tool when the archive has written too much.
public enum UnpackLimit {
    /// The same limit as on Windows and Linux: 64 GB of unpacked data.
    public static let maxBytes: Int64 = 64 * 1024 * 1024 * 1024
    /// Unpacking stops before the disk is this close to full.
    public static let reserveBytes: Int64 = 1024 * 1024 * 1024

    /// Free bytes on the disk that holds `path`, or nil when that can't be read.
    public static func freeSpace(at path: String) -> Int64? {
        (try? FileManager.default.attributesOfFileSystem(forPath: path)[.systemFreeSize] as? NSNumber)?.int64Value
    }

    /// True when unpacking must stop: more than `maxBytes` written since it started (counted by the space used on the
    /// disk, so sizes the archive claims don't matter), or the disk almost full.
    public static func mustStop(freeAtStart: Int64, freeNow: Int64, maxBytes: Int64 = maxBytes, reserve: Int64 = reserveBytes) -> Bool {
        freeNow < reserve || freeAtStart - freeNow > maxBytes
    }
}
