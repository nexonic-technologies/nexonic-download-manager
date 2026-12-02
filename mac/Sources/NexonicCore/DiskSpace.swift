import Foundation

/// Checks before a big download is written: enough free space, and a drive that can hold a file that size.
public enum DiskSpace {
    /// The largest file a FAT32 drive can hold (4 GB minus one byte).
    public static let fat32Limit: Int64 = 4 * 1024 * 1024 * 1024 - 1
    private static let margin: Int64 = 64 * 1024 * 1024

    /// Why a file of `size` bytes can't be saved in `folder`, or nil when it can (or the drive can't be checked).
    /// `already` is what this download has written there so far.
    public static func problem(_ folder: URL, size: Int64, already: Int64 = 0, excluding me: UUID? = nil) -> String? {
        let keys: Set<URLResourceKey> = [.volumeAvailableCapacityForImportantUsageKey, .volumeAvailableCapacityKey,
                                         .volumeLocalizedFormatDescriptionKey, .volumeNameKey]
        guard let values = try? folder.resourceValues(forKeys: keys) else { return nil }
        let name = values.volumeName ?? "this drive"
        let format = values.volumeLocalizedFormatDescription ?? ""
        if size > fat32Limit, format.localizedCaseInsensitiveContains("FAT32") || format.localizedCaseInsensitiveContains("MS-DOS") {
            return "\(name) can't store files over 4 GB because it is formatted as FAT32 (MS-DOS). "
                + "Choose a folder on another drive, or reformat the drive as exFAT or APFS"
        }
        let free = values.volumeAvailableCapacityForImportantUsage ?? values.volumeAvailableCapacity.map(Int64.init)
        let need = size - already
        // Space the other running downloads on this volume still need: their files grow into it.
        let volume = (try? folder.resourceValues(forKeys: [.volumeIdentifierKey]))?.volumeIdentifier as? NSObject
        lock.lock()
        let others = reserved.filter { $0.key != me && volume != nil && $0.value.volume == volume }.reduce(Int64(0)) { $0 + $1.value.bytes }
        lock.unlock()
        if let free, need > 0, free < need + others + margin {
            return others > 0
                ? "Not enough free space on \(name): this download needs \(bytes(need)) more and other running downloads \(bytes(others)), \(bytes(free)) is free"
                : "Not enough free space on \(name): this download needs \(bytes(need)) more, \(bytes(free)) is free"
        }
        return nil
    }

    private static let lock = NSLock()
    private static var reserved: [UUID: (volume: NSObject, bytes: Int64)] = [:]

    /// A running download still needs this many bytes in this folder (checked by the downloads started after it).
    public static func reserve(_ id: UUID, folder: URL, bytes: Int64) {
        guard bytes > 0, let volume = (try? folder.resourceValues(forKeys: [.volumeIdentifierKey]))?.volumeIdentifier as? NSObject else {
            return release(id)
        }
        lock.lock()
        reserved[id] = (volume, bytes)
        lock.unlock()
    }

    public static func release(_ id: UUID) {
        lock.lock()
        reserved.removeValue(forKey: id)
        lock.unlock()
    }

    public static func bytes(_ n: Int64) -> String {
        n >= 1 << 30 ? String(format: "%.1f GB", Double(n) / Double(1 << 30)) : "\(max(1, n / (1 << 20))) MB"
    }
}
