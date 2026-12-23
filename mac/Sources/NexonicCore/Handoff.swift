import Foundation
#if canImport(FoundationNetworking)
import FoundationNetworking
#endif

/// Before the browser lets go of a download it handed over, the helper asks for the file once itself, with the
/// browser's cookies. A server that refuses that request, or answers with a web page, would refuse the app too (a link
/// that works once, a download started by a form, a link tied to the browser): the browser then keeps its download
/// instead of losing it. A slow server or a network problem is no answer, and the app takes the download as before.
public enum Handoff {
    public static let budget: TimeInterval = 5  // the extension waits 8 s for the answer

    /// Why the app couldn't fetch this file itself, or nil when it can (or it couldn't be told in time).
    public static func refused(_ job: DownloadJob, budget: TimeInterval = budget) -> String? {
        guard let url = URL(string: job.url), let scheme = url.scheme?.lowercased(), scheme == "http" || scheme == "https" else { return nil }
        let dangerous = "The link leads to a site known to spread malware"
        if DangerousSites.contains(url) { return dangerous }
        var request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalAndRemoteCacheData, timeoutInterval: budget)
        request.setValue("bytes=0-0", forHTTPHeaderField: "Range")
        request.setValue("identity", forHTTPHeaderField: "Accept-Encoding")
        if let agent = job.userAgent, !agent.isEmpty { request.setValue(agent, forHTTPHeaderField: "User-Agent") }
        if let cookies = job.cookies, !cookies.isEmpty { request.setValue(cookies, forHTTPHeaderField: "Cookie") }
        if let referrer = job.referrer, let r = URL(string: referrer), ["http", "https"].contains(r.scheme?.lowercased() ?? "") {
            request.setValue(referrer, forHTTPHeaderField: "Referer")
        }
        let configuration = URLSessionConfiguration.ephemeral
        configuration.httpShouldSetCookies = false
        configuration.timeoutIntervalForRequest = budget
        configuration.timeoutIntervalForResource = budget
        // A redirect to another host loses the browser's cookies, and one to a dangerous site is not followed.
        let guardian = SafeRedirects(origin: url)
        let session = URLSession(configuration: configuration, delegate: guardian, delegateQueue: nil)
        defer { session.invalidateAndCancel() }
        let done = DispatchSemaphore(value: 0)
        final class Answer: @unchecked Sendable { var response: HTTPURLResponse? }
        let answer = Answer()
        let task = session.dataTask(with: request) { _, response, _ in answer.response = response as? HTTPURLResponse; done.signal() }
        task.resume()
        guard done.wait(timeout: .now() + budget + 0.5) == .success, let response = answer.response else { task.cancel(); return nil }
        if guardian.dangerous.on { return dangerous }
        let code = response.statusCode
        if [401, 403, 404, 405, 410].contains(code) || (400..<500).contains(code) && code != 416 && code != 429 {
            return "The server refused Nexonic's own request (HTTP \(code))"
        }
        let type = (response.value(forHTTPHeaderField: "Content-Type") ?? "").lowercased()
        let name = (job.fileName ?? url.lastPathComponent).lowercased()
        if (200..<300).contains(code), type.hasPrefix("text/html"), !name.hasSuffix(".htm"), !name.hasSuffix(".html") {
            return "The server sent Nexonic a web page instead of the file"
        }
        return nil
    }
}
