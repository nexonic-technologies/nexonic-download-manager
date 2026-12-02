import Foundation

/// Downloads that stop for a temporary reason (the network dropped, the Mac slept, the server was briefly unavailable)
/// are tried again by themselves, from where they stopped: after 30 seconds, then 1, 2, 4 and every 5 minutes, and at
/// once when the network comes back or the Mac wakes. Pausing the download, or a final error (the file is gone, the
/// login is wrong, the disk is full), stops the retries. The same rules as the Windows and Linux apps.
public enum AutoRetry {
    /// The wait before retry number `n` (1 = the first).
    public static func delay(_ n: Int) -> TimeInterval {
        n <= 1 ? 30 : TimeInterval(min(300, 30 << min(n - 1, 4)))
    }

    public static func plan(_ r: inout DownloadRecord, now: Date = Date()) {
        let n = (r.autoRetries ?? 0) + 1
        r.autoRetries = n
        r.retryAt = now.addingTimeInterval(delay(n))
    }

    /// No more automatic retries (the download finished, or was paused or resumed by hand).
    public static func clear(_ r: inout DownloadRecord) {
        r.retryAt = nil
        r.autoRetries = nil
    }

    public static func waiting(_ r: DownloadRecord) -> Bool { r.status == .failed && r.retryAt != nil }

    public static func due(_ r: DownloadRecord, now: Date = Date()) -> Bool {
        guard waiting(r), let at = r.retryAt else { return false }
        return at <= now
    }

    /// Server answers worth waiting for: timeouts, too busy, and server-side failures.
    public static func isTemporaryStatus(_ code: Int) -> Bool { [408, 425, 429].contains(code) || (500...599).contains(code) }

    /// True for problems that usually go away by themselves.
    public static func isTemporary(_ error: Error) -> Bool {
        if isDiskFull(error) { return false }
        if let u = error as? URLError {
            switch u.code {
            case .notConnectedToInternet, .networkConnectionLost, .timedOut, .cannotConnectToHost, .cannotFindHost,
                 .dnsLookupFailed, .secureConnectionFailed, .internationalRoamingOff, .callIsActive, .dataNotAllowed,
                 .cannotLoadFromNetwork, .backgroundSessionWasDisconnected, .cancelled, .badServerResponse, .zeroByteResource:
                return true
            default: return false
            }
        }
        let ns = error as NSError
        return ns.domain == NSPOSIXErrorDomain && [Int(ECONNRESET), Int(ETIMEDOUT), Int(ENETDOWN), Int(ENETUNREACH),
                                                   Int(EHOSTUNREACH), Int(ECONNABORTED), Int(EPIPE)].contains(ns.code)
    }

    /// The disk (or the user's quota on it) is full.
    public static func isDiskFull(_ error: Error) -> Bool {
        var e: NSError? = error as NSError
        while let x = e {
            if x.domain == NSCocoaErrorDomain && x.code == NSFileWriteOutOfSpaceError { return true }
            if x.domain == NSPOSIXErrorDomain && (x.code == Int(ENOSPC) || x.code == Int(EDQUOT)) { return true }
            e = x.userInfo[NSUnderlyingErrorKey] as? NSError
        }
        return false
    }

    /// A short, plain message for an error, instead of the system's own text.
    public static func describe(_ error: Error) -> String {
        if isDiskFull(error) { return "The disk is full. Free up some space, then resume: nothing downloaded so far is lost" }
        if let u = error as? URLError {
            switch u.code {
            case .notConnectedToInternet, .dataNotAllowed, .internationalRoamingOff: return "No network connection"
            case .cannotFindHost, .dnsLookupFailed: return "The server's name could not be found (no internet connection?)"
            case .timedOut: return "The server did not answer"
            case .cannotConnectToHost: return "The server refused the connection"
            case .secureConnectionFailed, .serverCertificateUntrusted, .serverCertificateHasBadDate,
                 .serverCertificateNotYetValid, .serverCertificateHasUnknownRoot: return "The secure connection to the server failed"
            case .networkConnectionLost, .cancelled: return "The connection was lost"
            default: break
            }
        }
        return error.localizedDescription
    }

    /// A plain message for an HTTP answer that stopped the download.
    public static func status(_ code: Int) -> String {
        switch code {
        case 401: return "The server asks for a user name and password (use Properties → Login)"
        case 403: return "The server refused the download (HTTP 403)"
        case 404, 410: return "The file is no longer on the server (HTTP \(code))"
        case 407: return "The proxy asks for a user name and password (Settings → Connection)"
        case 429: return "The server is busy (HTTP 429)"
        case 500...599: return "The server had a problem (HTTP \(code))"
        default: return "The server answered HTTP \(code)"
        }
    }

    /// The message shown while a download waits for its next try.
    public static func waitingMessage(_ reason: String, startsOver: Bool) -> String {
        startsOver ? "\(reason). Trying again automatically; this server can't resume, so the file starts over"
                   : "\(reason). Trying again automatically from where it stopped"
    }

    /// "Retrying in 25 s" while a download waits.
    public static func countdown(_ r: DownloadRecord, now: Date = Date()) -> String {
        let left = max(0, Int((r.retryAt ?? now).timeIntervalSince(now).rounded(.up)))
        if left == 0 { return String(localized: "Retrying…") }
        return left < 60 ? String(format: String(localized: "Retrying in %d s"), left)
                         : String(format: String(localized: "Retrying in %d min"), (left + 59) / 60)
    }
}
