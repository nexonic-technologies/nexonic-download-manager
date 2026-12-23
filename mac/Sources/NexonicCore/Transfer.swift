import CFNetwork
import Foundation

/// A switch read and set from any thread.
final class Flag: @unchecked Sendable {
    private let lock = NSLock()
    private var value = false
    var on: Bool {
        get { lock.lock(); defer { lock.unlock() }; return value }
        set { lock.lock(); value = newValue; lock.unlock() }
    }
}

/// One download: probes the server, splits the file into byte ranges and downloads them in parallel straight into one
/// file next to where it will be saved ("name.nxpart"), splits the largest remaining range whenever a connection frees
/// up and retries failed ranges. When everything has arrived the file is only renamed, so even huge downloads finish at
/// once and never need twice their size on disk. Downloads started before 0.19 keep their part files and are joined.
/// All state changes happen on `queue`; `onChange` is called with a copy of the record after each change.
public final class Transfer: NSObject, URLSessionDataDelegate, @unchecked Sendable {
    public private(set) var record: DownloadRecord
    public var onChange: (@Sendable (DownloadRecord) -> Void)?

    private let connections: Int
    private let limiter: SpeedLimiter
    /// This download's own limit, on top of the shared one (set any time; 0 = none).
    public let ownLimiter = SpeedLimiter()
    private let proxy: ProxySettings
    private let sortIntoCategories: Bool
    private let queue: DispatchQueue
    private var session: URLSession!
    private var running: [Int: Running] = [:]  // by task identifier
    private var attempts: [Int: Int] = [:]  // by segment id
    private var stopping = false
    /// Set by pause and discard before their turn on the queue, so a speed limit's wait there ends at once.
    private let halted = Flag()
    private var probeTask: Int?
    /// The direct link from the debrid service (asked for again on every start); the site's cookies are not sent to it.
    private var debridURL: URL?
    private var lastNotify = Date.distantPast
    private var governor: ConnectionGovernor!
    private var refusals: [Int: TimeInterval?] = [:]  // tasks the server refused (429/503), by task identifier
    private var badStatus: [Int: Int] = [:]  // tasks stopped because of an HTTP error answer, by task identifier
    private var lastSync: [Int: Date] = [:]  // when each running part last made its bytes durable, by task identifier
    private static let syncEvery: TimeInterval = 2
    private var pacer: DispatchSourceTimer?

    private struct Running {
        let task: URLSessionDataTask
        let segmentID: Int
        let handle: FileHandle
        let from: Int64  // first byte asked for (checked against the answer's Content-Range)
        let writtenAtStart: Int64
    }

    private var partsFolder: URL { AppPaths.parts.appendingPathComponent(record.id.uuidString, isDirectory: true) }
    /// Written straight into one file (0.19+), or into one part file per range (started by an older version).
    private var singleFile: Bool { record.workFile != nil }
    /// The in-progress file's name ends with this until the download is complete.
    public static let workSuffix = ".nxpart"
    private static let resumeOverlap: Int64 = 256 * 1024

    /// Removes what an unfinished download left on disk: the part files and the "name.nxpart" file.
    public static func deleteTemporaryFiles(_ r: inout DownloadRecord) {
        try? FileManager.default.removeItem(at: AppPaths.parts.appendingPathComponent(r.id.uuidString, isDirectory: true))
        if r.status != .finished, let work = r.workFile {
            try? FileManager.default.removeItem(atPath: work)
            r.workFile = nil
        }
    }

    private func targetFolder() -> URL {
        CategoryRules.targetFolder(record.folder, fileName: record.fileName, url: record.url.absoluteString, sortBuiltIn: sortIntoCategories)
    }

    private let options: TransferOptions

    public init(record: DownloadRecord, connections: Int, limiter: SpeedLimiter, sortIntoCategories: Bool = false,
                proxy: ProxySettings = ProxySettings(), options: TransferOptions = TransferOptions()) {
        self.options = options
        self.record = record
        self.proxy = proxy
        self.connections = max(1, min(256, connections))
        self.limiter = limiter
        self.sortIntoCategories = sortIntoCategories
        queue = DispatchQueue(label: "nexonic.transfer.\(record.id.uuidString)")
        super.init()
        governor = ConnectionGovernor(auto: options.autoConnections, maximum: self.connections)
        ownLimiter.setLimit(bytesPerSecond: (record.speedLimitKBps ?? 0) * 1024)
        let config = Network.configuration(proxy: proxy)
        config.httpMaximumConnectionsPerHost = 256
        config.timeoutIntervalForRequest = TimeInterval(options.readTimeoutSeconds)  // a silent connection is retried
        config.httpShouldSetCookies = false
        config.httpCookieAcceptPolicy = .never
        config.requestCachePolicy = .reloadIgnoringLocalCacheData
        let delegateQueue = OperationQueue()
        delegateQueue.maxConcurrentOperationCount = 1
        delegateQueue.underlyingQueue = queue
        session = URLSession(configuration: config, delegate: self, delegateQueue: delegateQueue)
    }

    // MARK: control

    public func start() {
        halted.on = false
        queue.async { self.begin() }
    }

    public func pause() {
        halted.on = true
        queue.async {
            guard self.record.status.isActive || self.record.status == .queued else { return }
            self.stopping = true
            self.record.status = .paused
            self.cancelAll()
            DiskSpace.release(self.record.id)
            self.notify(force: true)
        }
    }

    /// Stops and removes part files. The finished file (if any) is kept.
    public func discard() {
        halted.on = true
        queue.async {
            self.stopping = true
            self.cancelAll()
            self.session.invalidateAndCancel()
            DiskSpace.release(self.record.id)
            Transfer.deleteTemporaryFiles(&self.record)
        }
    }

    // MARK: start / resume

    private func request(range: String?, ifRange: String? = nil) -> URLRequest {
        var req = URLRequest(url: debridURL ?? record.url)
        req.setValue("identity", forHTTPHeaderField: "Accept-Encoding")
        if let range { req.setValue(range, forHTTPHeaderField: "Range") }
        // With If-Range the server sends the whole (new) file instead of a part of it if the file changed.
        if range != nil, let ifRange, !ifRange.isEmpty { req.setValue(ifRange, forHTTPHeaderField: "If-Range") }
        if let ref = record.referrer, !ref.isEmpty { req.setValue(ref, forHTTPHeaderField: "Referer") }
        if let ua = record.userAgent, !ua.isEmpty { req.setValue(ua, forHTTPHeaderField: "User-Agent") }
        if debridURL == nil, let cookies = record.cookies, !cookies.isEmpty { req.setValue(cookies, forHTTPHeaderField: "Cookie") }
        return req
    }

    private func begin(resolved: Bool = false) {
        if let down = Adapters.problem() { return fail(down.errorDescription ?? "") }
        // Debrid (Settings → Connection): a fresh direct link first, for the sites listed there only.
        if !resolved, Debrid.applies(record.url) {
            record.status = .probing
            record.error = nil
            notify(force: true)
            let url = record.url, proxy = proxy
            Task {
                do {
                    let direct = try await Debrid.resolve(url, proxy: proxy)
                    self.queue.async { self.debridURL = direct; self.begin(resolved: true) }
                } catch {
                    self.queue.async { self.fail(error.localizedDescription) }
                }
            }
            return
        }
        stopping = false
        record.status = .probing
        record.error = nil
        record.retryAt = nil
        notify(force: true)
        // The probe is stopped as soon as the headers arrive, so a server that ignores ranges does not send the file.
        launchProbe(range: "bytes=0-0")
    }

    private func launchProbe(range: String?) {
        let task = session.dataTask(with: request(range: range))
        probeTask = task.taskIdentifier
        task.resume()
    }

    private func probed(_ response: HTTPURLResponse?, error: Error?) {
        guard !stopping else { return }
        guard let response, error == nil else {
            return fail(error.map(AutoRetry.describe) ?? "No response from the server", temporary: error.map(AutoRetry.isTemporary) ?? true)
        }
        if response.statusCode == 401 { return fail("The server asks for a user name and password (use Properties → Login)") }
        if response.statusCode == 407 { return fail("The proxy asks for a user name and password (Settings → Connection)") }
        if [403, 404, 410].contains(response.statusCode), hasProgress { return expired(response.statusCode) }
        guard (200..<300).contains(response.statusCode) else {
            return fail(AutoRetry.status(response.statusCode), temporary: AutoRetry.isTemporaryStatus(response.statusCode))
        }
        // An expired link that sends you back to the site's web page: keep what was downloaded and wait for a fresh link,
        // instead of deleting it and saving the page as the file.
        if response.statusCode == 200, record.acceptsRanges, hasProgress, notTheFile(response) { return expired(200) }
        record.autoRetries = nil  // the server answers again: the next problem waits only a short time
        var size: Int64?
        var ranges = false
        if response.statusCode == 206, let cr = response.value(forHTTPHeaderField: "Content-Range"),
           let total = cr.split(separator: "/").last, let n = Int64(total) {
            size = n
            ranges = true
        } else if response.expectedContentLength >= 0 {
            size = response.expectedContentLength
        }
        if let name = FileNames.fromContentDisposition(response.value(forHTTPHeaderField: "Content-Disposition")),
           record.fileName == FileNames.fromURL(record.url) {
            record.fileName = name
        }
        let validator = Network.validator(response)
        // Resume only into the same file: same size and, when the server names its version, the same ETag/Last-Modified.
        var canResume = !record.segments.isEmpty && ranges && record.acceptsRanges && size != nil && size == record.size
            && Network.sameVersion(record.validator, validator)
        let fm = FileManager.default
        if canResume, let work = record.workFile, !fm.fileExists(atPath: work) { canResume = false }  // the .nxpart was deleted
        if canResume, !singleFile, !fm.fileExists(atPath: partsFolder.path) { canResume = false }
        if canResume, singleFile {
            // Only what was synchronized to the disk counts (older lists: everything but the last 256 KB of each part).
            for i in record.segments.indices {
                let w = record.segments[i].written
                record.segments[i].written = record.segments[i].durable.map { min(max(0, $0), w) } ?? max(0, w - min(w, Transfer.resumeOverlap))
                record.segments[i].durable = record.segments[i].written
            }
            if let total = record.size, let work = record.workFile,
               let problem = DiskSpace.problem(URL(fileURLWithPath: work).deletingLastPathComponent(), size: total,
                                               already: record.segments.reduce(0) { $0 + $1.written }, excluding: record.id) {
                return fail(problem)
            }
        } else if canResume {
            for i in record.segments.indices {
                let file = partURL(record.segments[i].id)
                let onDisk = (try? FileManager.default.attributesOfItem(atPath: file.path)[.size] as? Int64) ?? 0
                let len = record.segments[i].length ?? onDisk
                record.segments[i].written = min(onDisk, len)
                truncate(file, to: record.segments[i].written)
            }
        } else {
            Transfer.deleteTemporaryFiles(&record)
            let folder = targetFolder()
            do { try fm.createDirectory(at: folder, withIntermediateDirectories: true) } catch {
                return fail("Cannot create the folder \(folder.path): \(error.localizedDescription)")
            }
            if let size, let problem = DiskSpace.problem(folder, size: size, excluding: record.id) { return fail(problem) }
            let work = FileNames.unique(record.fileName + Transfer.workSuffix, in: folder)
            guard fm.createFile(atPath: work.path, contents: nil) else { return fail("Cannot write to \(work.path)") }
            record.workFile = work.path
            record.size = size
            record.acceptsRanges = ranges
            record.validator = validator
            // The server's own hash of the whole file, when it gives one: checked when the download finishes.
            if (record.checksum ?? "").trimmingCharacters(in: .whitespaces).isEmpty, let hash = ServerHash.from(response) { record.checksum = hash }
            record.segments = SegmentPlanner.plan(size: ranges ? size : nil, connections: ranges ? governor.allowed : 1, minSegment: options.minSegment)
            if !ranges, let size { record.segments = [Segment(id: 0, start: 0, end: size - 1)] }
        }
        if !singleFile { try? FileManager.default.createDirectory(at: partsFolder, withIntermediateDirectories: true) }
        record.status = .downloading
        // Later downloads on the same volume count the space this one still needs.
        if let total = record.size, let work = record.workFile {
            DiskSpace.reserve(record.id, folder: URL(fileURLWithPath: work).deletingLastPathComponent(),
                              bytes: total - record.segments.reduce(0) { $0 + $1.written })
        }
        notify(force: true)
        if size == 0 { finishIfDone(); return }
        for seg in record.segments.filter({ !$0.isComplete }).prefix(governor.allowed) { launch(seg.id) }
        startPacer()
        finishIfDone()
    }

    /// Twice a second: the governor measures, then connections are opened up to what it allows (parts waiting after a
    /// refusal first, then halves of the largest remaining parts).
    private func startPacer() {
        pacer?.cancel()
        let t = DispatchSource.makeTimerSource(queue: queue)
        t.schedule(deadline: .now() + 0.5, repeating: 0.5)
        t.setEventHandler { [weak self] in
            guard let self, !self.stopping, self.record.status == .downloading else { return }
            self.governor.tick(now: Date(), running: self.running.count)
            self.fill()
        }
        pacer = t
        t.resume()
    }

    /// Refused parts are not asked for again before the server's wait ends.
    private var resting: [Int: Date] = [:]
    /// During a wait, at most one replacement connection per sample.
    private var lastQuietOpen = Date.distantPast

    private func fill() {
        guard !stopping else { return }
        let now = Date()
        let quiet = now < governor.quietUntil
        // While the server's wait runs, nothing grows, but a finished connection is still replaced (one per sample) as
        // long as others are being served: idling them would only slow the download down.
        // When the server named no wait, its refusal only meant "too many at once": with nothing running a connection
        // opens again (after a short pause), and a free connection takes over a refused part at once.
        let unnamed = !governor.serverNamedWait
        if quiet {
            if running.isEmpty, unnamed {
                guard now.timeIntervalSince(lastQuietOpen) >= 2 else { return }
                lastQuietOpen = now
            } else {
                guard !running.isEmpty, running.count < governor.allowed,
                      now.timeIntervalSince(lastQuietOpen) >= ConnectionGovernor.sample else { return }
                lastQuietOpen = now
            }
        }
        let limit = quiet ? min(governor.allowed, running.count + 1) : governor.allowed
        let busy = Set(running.values.map(\.segmentID))
        let mayTakeResting = unnamed && running.count < governor.allowed
        for seg in record.segments where !seg.isComplete && !busy.contains(seg.id) && running.count < limit {
            if !mayTakeResting, let until = resting[seg.id], until > now { continue }
            launch(seg.id)
        }
        while record.acceptsRanges && running.count < limit {
            let before = running.count
            splitAndLaunch()
            if running.count == before { break }
        }
    }

    private func partURL(_ id: Int) -> URL { partsFolder.appendingPathComponent("\(id).part") }

    private func truncate(_ url: URL, to length: Int64) {
        if !FileManager.default.fileExists(atPath: url.path) { FileManager.default.createFile(atPath: url.path, contents: nil) }
        if let h = try? FileHandle(forWritingTo: url) {
            try? h.truncate(atOffset: UInt64(length))
            try? h.close()
        }
    }

    private func launch(_ segmentID: Int) {
        guard !stopping, let i = record.segments.firstIndex(where: { $0.id == segmentID }) else { return }
        // Never two connections for one part: a retry scheduled after an error and the pacer filling free connections
        // can both pick the same part, and two writers counting into one part finish it with gaps (right size, wrong bytes).
        guard !record.segments[i].isComplete, !running.values.contains(where: { $0.segmentID == segmentID }) else { return }
        if let down = Adapters.problem() { return fail(down.errorDescription ?? "") }
        let seg = record.segments[i]
        if !record.acceptsRanges { record.segments[i].written = 0 }
        let handle: FileHandle
        if let work = record.workFile {
            // Every range writes its own place in the one file; only a download without ranges starts it over.
            let file = URL(fileURLWithPath: work)
            if !record.acceptsRanges { truncate(file, to: 0) }
            guard let h = try? FileHandle(forWritingTo: file) else { return fail("Cannot write to \(file.path)") }
            do { try h.seek(toOffset: UInt64(seg.start + record.segments[i].written)) } catch {
                return fail("Cannot write to \(file.path): \(error.localizedDescription)")
            }
            handle = h
        } else {
            let file = partURL(seg.id)
            truncate(file, to: record.segments[i].written)
            guard let h = try? FileHandle(forWritingTo: file) else { return fail("Cannot write to \(file.path)") }
            _ = try? h.seekToEnd()
            handle = h
        }
        var range: String?
        let from = seg.start + record.segments[i].written
        if record.acceptsRanges {
            range = seg.end >= 0 ? "bytes=\(from)-\(seg.end)" : "bytes=\(from)-"
        }
        let task = session.dataTask(with: request(range: range, ifRange: record.validator))
        running[task.taskIdentifier] = Running(task: task, segmentID: seg.id, handle: handle, from: from,
                                               writtenAtStart: record.segments[i].written)
        task.resume()
    }

    private func cancelAll() {
        pacer?.cancel()
        pacer = nil
        for r in running.values {
            r.task.cancel()
            try? r.handle.close()
        }
        running.removeAll()
    }

    // MARK: URLSession delegate (runs on `queue`)

    public func urlSession(_ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
                           newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void) {
        var next = request
        if let url = next.url, !Network.sameSite(url, record.url) {
            next.setValue(nil, forHTTPHeaderField: "Cookie")  // cookies only go to the original host (and never to plain http)
            next.setValue(nil, forHTTPHeaderField: "Authorization")
        }
        completionHandler(next)
    }

    public func urlSession(_ session: URLSession, task: URLSessionTask, didReceive challenge: URLAuthenticationChallenge,
                           completionHandler: @escaping (URLSession.AuthChallengeDisposition, URLCredential?) -> Void) {
        let space = challenge.protectionSpace
        let methods = [NSURLAuthenticationMethodHTTPBasic, NSURLAuthenticationMethodHTTPDigest, NSURLAuthenticationMethodNTLM,
                       NSURLAuthenticationMethodDefault]
        guard challenge.previousFailureCount == 0, methods.contains(space.authenticationMethod) else {
            return completionHandler(.performDefaultHandling, nil)
        }
        if space.isProxy() {
            guard !proxy.username.isEmpty else { return completionHandler(.performDefaultHandling, nil) }
            return completionHandler(.useCredential, URLCredential(user: proxy.username, password: proxy.password, persistence: .forSession))
        }
        // The login is only ever given to the download's own server (same host, port and https), never after a redirect.
        if let user = record.username, !user.isEmpty, Network.sameSpace(space, record.url) {
            return completionHandler(.useCredential, URLCredential(user: user, password: record.password ?? "", persistence: .forSession))
        }
        completionHandler(.performDefaultHandling, nil)
    }

    public func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive response: URLResponse,
                           completionHandler: @escaping (URLSession.ResponseDisposition) -> Void) {
        if dataTask.taskIdentifier == probeTask {
            probeTask = nil
            completionHandler(.cancel)
            if let http = response as? HTTPURLResponse, http.statusCode == 416,
               http.value(forHTTPHeaderField: "Content-Range")?.trimmingCharacters(in: .whitespaces).lowercased() == "bytes */0",
               dataTask.originalRequest?.value(forHTTPHeaderField: "Range") != nil, !stopping {
                launchProbe(range: nil)
            } else {
                probed(response as? HTTPURLResponse, error: nil)
            }
            return
        }
        let http = response as? HTTPURLResponse
        let code = http?.statusCode ?? 0
        let wantsRange = record.acceptsRanges
        if code == 200, wantsRange, let http, notTheFile(http), hasProgress {
            // A web page instead of the file (an expired download link sends you back to the site's page): keep
            // everything and wait for a fresh link, never "the file changed".
            completionHandler(.cancel)
            return expired(200)
        }
        if code == 200, wantsRange, let v = record.validator, !v.isEmpty, let http, !Network.sameVersion(v, Network.validator(http)) {
            // If-Range said the file changed: never write the new file's bytes after the old one's.
            completionHandler(.cancel)
            return fileChanged()
        }
        if code == 206, let run = running[dataTask.taskIdentifier],
           !Network.rangeMatches(http?.value(forHTTPHeaderField: "Content-Range"), from: run.from, size: record.size) {
            completionHandler(.cancel)  // a different part than asked for: retried, never written
            return
        }
        if ConnectionGovernor.isRefusal(code) {
            // Too many connections for this server: this part waits (nothing is lost) and the rest slow down.
            refusals.updateValue(ConnectionGovernor.retryAfter(http?.value(forHTTPHeaderField: "Retry-After")), forKey: dataTask.taskIdentifier)
            completionHandler(.cancel)
            return
        }
        if code == 206 || (code == 200 && !wantsRange) {
            completionHandler(.allow)
        } else {
            if code >= 400 { badStatus[dataTask.taskIdentifier] = code }
            completionHandler(.cancel)
        }
    }

    public func urlSession(_ session: URLSession, dataTask: URLSessionDataTask, didReceive data: Data) {
        guard let run = running[dataTask.taskIdentifier], let i = record.segments.firstIndex(where: { $0.id == run.segmentID }) else {
            return
        }
        // Kill switch: the chosen adapter disconnected, so stop at once instead of continuing on another one.
        if let down = Adapters.problem() { return fail(down.errorDescription ?? "") }
        var chunk = data
        let left = record.segments[i].remaining
        if Int64(chunk.count) > left { chunk = chunk.prefix(Int(left)) }
        if !chunk.isEmpty {
            do { try run.handle.write(contentsOf: chunk) } catch {
                return fail(AutoRetry.isDiskFull(error) ? AutoRetry.describe(error) : "Writing failed: \(error.localizedDescription)")
            }
            record.segments[i].written += Int64(chunk.count)
            governor.received(chunk.count)
            // Every few seconds the bytes so far are made durable, so a power cut never leaves unwritten bytes counted.
            let id = dataTask.taskIdentifier, now = Date()
            if singleFile, record.acceptsRanges, now.timeIntervalSince(lastSync[id] ?? .distantPast) > Transfer.syncEvery {
                if lastSync[id] != nil, (try? run.handle.synchronize()) != nil { record.segments[i].durable = record.segments[i].written }
                lastSync[id] = now
            }
        }
        if record.segments[i].isComplete {
            dataTask.cancel()  // the range may have been shortened by a split
        } else {
            // Holding this (serial) delegate queue makes the connection stop reading, which is what limits the speed. Never
            // for longer than half the time a silent connection is given, or the others would be started again.
            SpeedLimiter.hold(chunk.count, limiter, ownLimiter, longest: max(5, Double(options.readTimeoutSeconds) / 2)) { !halted.on }
        }
        notify()
    }

    public func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        if task.taskIdentifier == probeTask {
            probeTask = nil
            if !stopping { probed(nil, error: error) }
            return
        }
        guard let run = running.removeValue(forKey: task.taskIdentifier) else { return }
        // Everything this connection wrote reaches the disk before the part counts it as durable.
        let synced = (try? run.handle.synchronize()) != nil
        try? run.handle.close()
        lastSync.removeValue(forKey: task.taskIdentifier)
        if synced, let k = record.segments.firstIndex(where: { $0.id == run.segmentID }) { record.segments[k].durable = record.segments[k].written }
        let refusal = refusals.removeValue(forKey: task.taskIdentifier)
        let status = badStatus.removeValue(forKey: task.taskIdentifier)
        guard !stopping, let i = record.segments.firstIndex(where: { $0.id == run.segmentID }) else { return }
        // 403 on an extra connection while others download: the server allows fewer connections (mail.ru and others
        // answer 403, not 429). The part waits and the download continues on fewer connections. When the link really
        // ran out, the last connection is refused too and it counts as expired below.
        if status == 403, !running.isEmpty, !record.segments[i].isComplete {
            governor.refused(now: Date(), retryAfter: nil)
            resting[run.segmentID] = governor.quietUntil
            return
        }
        // A signed address that ran out after part of the file arrived: retrying can't help, a fresh link can.
        if let status, [403, 404, 410].contains(status), hasProgress { return expired(status) }
        if let status, !AutoRetry.isTemporaryStatus(status), !record.segments[i].isComplete { return fail(AutoRetry.status(status)) }
        if let retryAfter = refusal, !record.segments[i].isComplete {
            governor.refused(now: Date(), retryAfter: retryAfter)
            resting[run.segmentID] = governor.quietUntil
            if !running.isEmpty { return }  // the pacer starts this part again when the server is ready
            let wait = max(1, governor.quietUntil.timeIntervalSinceNow)
            let id = run.segmentID
            queue.asyncAfter(deadline: .now() + wait) { [weak self] in
                guard let self, !self.stopping, !self.running.values.contains(where: { $0.segmentID == id }) else { return }
                self.launch(id)
            }
            return
        }
        var seg = record.segments[i]
        if seg.end < 0, error == nil {  // unknown size: the stream ended normally
            seg.end = seg.start + seg.written - 1
            record.segments[i] = seg
            record.size = seg.written
        }
        if record.segments[i].isComplete || record.size == 0 {
            splitAndLaunch()
            finishIfDone()
            return
        }
        // Progress that is kept (ranges) earns fresh retries; without ranges every retry starts over, so it doesn't.
        if record.acceptsRanges, record.segments[i].written > run.writtenAtStart { attempts[seg.id] = 0 }
        let n = (attempts[seg.id] ?? 0) + 1
        attempts[seg.id] = n
        guard n <= options.retries else {
            if let status { return fail(AutoRetry.status(status), temporary: true) }
            return fail(error.map(AutoRetry.describe) ?? "A part of the file could not be downloaded",
                        temporary: error.map(AutoRetry.isTemporary) ?? true)
        }
        let delay = min(30, pow(2, Double(n - 1)))
        queue.asyncAfter(deadline: .now() + delay) { [weak self] in self?.launch(seg.id) }
    }

    private func splitAndLaunch() {
        guard record.acceptsRanges, running.count < governor.allowed else { return }
        let nextID = (record.segments.map(\.id).max() ?? 0) + 1
        guard let split = SegmentPlanner.splitLargest(record.segments, nextID: nextID, minSegment: options.minSegment) else { return }
        record.segments[split.index].end = split.newEnd
        record.segments.append(split.added)
        launch(split.added.id)
    }

    // MARK: finish

    private func finishIfDone() {
        guard !stopping, running.isEmpty, record.status == .downloading,
              record.size == 0 || (!record.segments.isEmpty && record.segments.allSatisfy(\.isComplete)) else { return }
        if let work = record.workFile { finishSingleFile(URL(fileURLWithPath: work)) } else { joinParts() }
    }

    /// Everything has arrived in the .nxpart file: check its size and give it its real name.
    private func finishSingleFile(_ work: URL) {
        let fm = FileManager.default
        let length = ((try? fm.attributesOfItem(atPath: work.path)[.size]) as? NSNumber)?.int64Value ?? 0
        if let size = record.size {
            if length < size {
                // Never keep a short file: the next Resume downloads it again from the start.
                record.segments = []
                Transfer.deleteTemporaryFiles(&record)
                return fail("Size check failed: expected \(size) bytes, got \(length). Resume to download it again")
            }
            if length > size { truncate(work, to: size) }
        }
        var target = FileNames.unique(record.fileName, in: work.deletingLastPathComponent())
        // A scanner or indexer can hold a file that was just closed for a moment: try a few times.
        var tries = 0
        while true {
            do { try fm.moveItem(at: work, to: target); break } catch {
                tries += 1
                guard tries < 10, fm.fileExists(atPath: work.path), !stopping else {
                    return fail("Saving the file failed: \(error.localizedDescription)")
                }
                Thread.sleep(forTimeInterval: 1)
                target = FileNames.unique(record.fileName, in: work.deletingLastPathComponent())
            }
        }
        record.workFile = nil
        try? fm.removeItem(at: partsFolder)
        complete(target)
    }

    /// Downloads started before 0.19: copies the part files into the final file, showing progress.
    private func joinParts() {
        let fm = FileManager.default
        let folder = targetFolder()
        let total = record.size ?? record.segments.reduce(0) { $0 + $1.written }
        do { try fm.createDirectory(at: folder, withIntermediateDirectories: true) } catch {
            return fail("Joining the parts failed: \(error.localizedDescription)")
        }
        if let problem = DiskSpace.problem(folder, size: total) { return fail(problem) }
        let target = FileNames.unique(record.fileName, in: folder)
        do {
            fm.createFile(atPath: target.path, contents: nil)
            let out = try FileHandle(forWritingTo: target)
            defer { try? out.close() }
            var copied: Int64 = 0
            for seg in record.segments.sorted(by: { $0.start < $1.start }) {
                let input = try FileHandle(forReadingFrom: partURL(seg.id))
                defer { try? input.close() }
                while let block = try input.read(upToCount: 4 << 20), !block.isEmpty {
                    if stopping { throw CocoaError(.userCancelled) }
                    try out.write(contentsOf: block)
                    copied += Int64(block.count)
                    record.videoStep = total > 0 ? "Joining parts… \(copied * 100 / total)%" : "Joining parts…"
                    notify()
                }
            }
            let written = try out.offset()
            if let size = record.size, Int64(written) != size {
                throw CocoaError(.fileWriteUnknown, userInfo: [NSLocalizedDescriptionKey: "size check failed: expected \(size) bytes, got \(written)"])
            }
        } catch {
            // Keep the parts so Resume can try again, and never leave a half-written file behind.
            try? fm.removeItem(at: target)
            record.videoStep = nil
            if stopping { return }
            return fail("Joining the parts failed: \(error.localizedDescription)")
        }
        record.videoStep = nil
        try? fm.removeItem(at: partsFolder)
        complete(target)
    }

    private func complete(_ target: URL) {
        pacer?.cancel()
        pacer = nil
        DiskSpace.release(record.id)
        if let expected = record.checksum, let (algorithm, hex) = Checksum.parse(expected) {
            let actual = (try? Checksum.compute(algorithm, file: target)) ?? ""
            record.checksumResult = actual == hex ? "\(algorithm.rawValue) matches" : "\(algorithm.rawValue) does not match (got \(actual))"
            if actual != hex { record.error = "The checksum does not match: the file may be damaged or not the one expected" }
        }
        record.savedPath = target.path
        record.fileName = target.lastPathComponent
        record.status = .finished
        record.finished = Date()
        AutoRetry.clear(&record)
        notify(force: true)
        session.finishTasksAndInvalidate()
    }

    /// The file on the server is not the one this download started with: start again from the beginning next time.
    private func fileChanged() {
        guard !stopping else { return }
        fail("The file changed on the server since this download started. Resume to download the new version from the start")
        record.segments = []
        record.validator = nil
        Transfer.deleteTemporaryFiles(&record)
        notify(force: true)
    }

    /// Stops with an error. A temporary one is tried again later by the app (see AutoRetry), from where it stopped.
    private func fail(_ message: String, temporary: Bool = false) {
        stopping = true
        cancelAll()
        DiskSpace.release(record.id)
        record.status = .failed
        if temporary {
            AutoRetry.plan(&record)
            record.error = AutoRetry.waitingMessage(message, startsOver: !record.acceptsRanges)
        } else {
            AutoRetry.clear(&record)
            record.error = message
        }
        notify(force: true)
    }

    private var hasProgress: Bool { record.segments.contains { $0.written > 0 } }

    /// A web page, or a different length than the file: not the file this download is fetching.
    private func notTheFile(_ response: HTTPURLResponse) -> Bool {
        let type = (response.value(forHTTPHeaderField: "Content-Type") ?? "").lowercased()
        let name = record.fileName.lowercased()
        if type.hasPrefix("text/html"), !name.hasSuffix(".html"), !name.hasSuffix(".htm") { return true }
        if let size = record.size, size > 0, response.expectedContentLength > 0, response.expectedContentLength != size { return true }
        return false
    }

    /// The address stopped working part-way: keep everything and wait for a fresh link (Refresh Link, or the same file
    /// clicked again in the browser, which continues it).
    /// Automatic tries before a refused link (403/404/410 part-way) counts as expired. Some file hosts refuse a
    /// connection now and then while the link still works (a later Resume continued it), so it is tried again first;
    /// a link that really ran out is refused by the check before every try and stops after these.
    public static let expiryChecks = 3

    private func expired(_ code: Int) {
        guard !stopping else { return }
        if (record.autoRetries ?? 0) < Self.expiryChecks {
            return fail(code == 200 ? "The server sent a web page instead of the file" : "The server refused the link (HTTP \(code))", temporary: true)
        }
        stopping = true
        cancelAll()
        DiskSpace.release(record.id)
        AutoRetry.clear(&record)
        record.awaitingRefresh = true
        record.status = .paused
        record.error = (code == 200 ? "The link has expired (the server sent its web page instead of the file)" : "The link has expired (HTTP \(code))") + ". Open the page in your browser and click the download again, or use Refresh Link: it continues from where it stopped"
        notify(force: true)
    }

    private func notify(force: Bool = false) {
        let now = Date()
        guard force || now.timeIntervalSince(lastNotify) > 0.25 else { return }
        lastNotify = now
        onChange?(record)
    }
}

public enum Network {
    /// Same server and no step down from https: cookies and logins may be sent there.
    public static func sameSite(_ url: URL, _ origin: URL) -> Bool {
        func port(_ u: URL) -> Int { u.port ?? (u.scheme?.lowercased() == "https" ? 443 : 80) }
        let downgrade = origin.scheme?.lowercased() == "https" && url.scheme?.lowercased() != "https"
        return url.host?.lowercased() == origin.host?.lowercased() && port(url) == port(origin) && !downgrade
    }

    /// A login challenge from the download's own server: same host and port, and https if the download is https.
    public static func sameSpace(_ space: URLProtectionSpace, _ origin: URL) -> Bool {
        let scheme = origin.scheme?.lowercased() ?? ""
        let port = origin.port ?? (scheme == "https" ? 443 : 80)
        let proto = space.protocol?.lowercased() ?? ""
        return space.host.lowercased() == origin.host?.lowercased() && space.port == port
            && !(scheme == "https" && proto != "https")
    }

    /// The file's version as the server names it: a strong ETag, else Last-Modified (nil if neither).
    public static func validator(_ response: HTTPURLResponse) -> String? {
        if let tag = response.value(forHTTPHeaderField: "ETag"), !tag.isEmpty, !tag.hasPrefix("W/") { return tag }
        if let lm = response.value(forHTTPHeaderField: "Last-Modified"), !lm.isEmpty { return lm }
        return nil
    }

    /// A saved partial file can be reused only when both responses identify the same version.
    public static func sameVersion(_ saved: String?, _ now: String?) -> Bool { saved?.isEmpty == false && saved == now }

    /// A 206 answer must start where we asked and belong to a file of the expected size ("bytes 5-9/10").
    public static func rangeMatches(_ header: String?, from: Int64, size: Int64?) -> Bool {
        guard let header, let m = header.range(of: #"bytes\s+(\d+)-(\d+)/(\d+|\*)"#, options: .regularExpression) else { return false }
        let parts = header[m].dropFirst(6).split(whereSeparator: { $0 == "-" || $0 == "/" }).map { String($0).trimmingCharacters(in: .whitespaces) }
        guard parts.count == 3, let start = Int64(parts[0]), start == from else { return false }
        if let size, let total = Int64(parts[2]) { return total == size }
        return true
    }

    /// Session settings with the chosen proxy.
    public static func configuration(proxy: ProxySettings) -> URLSessionConfiguration {
        let config = URLSessionConfiguration.default
        let host = proxy.host.trimmingCharacters(in: .whitespaces)
        switch proxy.mode {
        case .system:
            break
        case .none:
            config.connectionProxyDictionary = [:]
        case .http where !host.isEmpty:
            config.connectionProxyDictionary = [
                kCFNetworkProxiesHTTPEnable as String: 1, kCFNetworkProxiesHTTPProxy as String: host,
                kCFNetworkProxiesHTTPPort as String: proxy.port,
                kCFNetworkProxiesHTTPSEnable as String: 1, kCFNetworkProxiesHTTPSProxy as String: host,
                kCFNetworkProxiesHTTPSPort as String: proxy.port,
            ]
        case .socks where !host.isEmpty:
            var d: [AnyHashable: Any] = [
                kCFNetworkProxiesSOCKSEnable as String: 1, kCFNetworkProxiesSOCKSProxy as String: host,
                kCFNetworkProxiesSOCKSPort as String: proxy.port,
            ]
            if !proxy.username.isEmpty {
                d[kCFStreamPropertySOCKSUser as String] = proxy.username
                d[kCFStreamPropertySOCKSPassword as String] = proxy.password
            }
            config.connectionProxyDictionary = d
        case .pac where !host.isEmpty:
            // A script from a web address or a file decides the proxy for each address (macOS evaluates it).
            let script = host.hasPrefix("/") ? URL(fileURLWithPath: host).absoluteString : host
            config.connectionProxyDictionary = [
                kCFNetworkProxiesProxyAutoConfigEnable as String: 1,
                kCFNetworkProxiesProxyAutoConfigURLString as String: script,
            ]
        default:
            break
        }
        return config
    }
}
