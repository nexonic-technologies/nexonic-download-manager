using System.Net;
using System.Net.Http.Headers;

namespace Nexonic.Core;

/// <summary>
/// One download: probes the server, splits the file into byte ranges and downloads them in parallel straight into one
/// file next to where it will be saved ("name.nxpart"), splits the largest remaining range whenever a connection frees
/// up and retries failed ranges. When everything has arrived the file is only renamed, so even huge downloads finish
/// at once and never need twice their size on disk. Downloads started by versions before 0.19 keep their separate
/// part files and are joined at the end as before.
/// </summary>
public sealed class Transfer : IDownloader
{
    public DownloadRecord Record { get; }
    public event Action<DownloadRecord>? Changed;

    readonly int connections;
    readonly ConnectionGovernor governor;
    MirrorPool? pool;
    /// <summary>The sources of a multi-source download with their measured speeds (null for a single source).</summary>
    public List<(Uri Url, long Bytes, double BytesPerSecond, bool Used)>? Sources => pool?.Report();
    /// <summary>How many connections this download may use now (Auto grows it; refusals shrink it).</summary>
    public int AllowedConnections => governor.Allowed;
    readonly SpeedLimiter limiter;
    /// <summary>This download's own limit, on top of the shared one (0 = none).</summary>
    public SpeedLimiter OwnLimiter { get; } = new();
    readonly bool sortIntoCategories;
    readonly HttpClient http;
    Uri origin;
    readonly ProxySettings proxySettings;
    /// <summary>The address came from the debrid service: the original site's cookies are not sent to it.</summary>
    bool viaDebrid;
    CancellationTokenSource? cts;
    DateTime lastNotify = DateTime.MinValue;

    string PartsFolder => Path.Combine(AppPaths.Parts, Record.Id.ToString("N"));
    string PartPath(int id) => Path.Combine(PartsFolder, $"{id}.part");
    /// <summary>Written straight into one file (0.19+), or into one part file per range (started by an older version).</summary>
    bool SingleFile => Record.WorkFile != null;

    /// <summary>Removes what an unfinished download left on disk: the part files and the "name.nxpart" file.</summary>
    public static void DeleteTemporaryFiles(DownloadRecord r)
    {
        try { Directory.Delete(Path.Combine(AppPaths.Parts, r.Id.ToString("N")), true); } catch { }
        if (r.Status != DownloadStatus.Finished && r.WorkFile is { } work)
        {
            try { File.Delete(work); } catch { }
            r.WorkFile = null;
        }
    }

    string TargetFolder()
    {
        return FileCategories.TargetFolder(Record.Folder, Record.FileName, sortIntoCategories, Record.Url);
    }

    readonly TransferOptions options;

    public Transfer(DownloadRecord record, int connections, SpeedLimiter limiter, bool sortIntoCategories = false, ProxySettings? proxy = null,
        TransferOptions? options = null, bool autoConnections = false)
    {
        governor = new ConnectionGovernor(autoConnections, connections, DateTime.UtcNow);
        this.options = options ?? new TransferOptions(Retries: Network.Options.Retries, ReadTimeoutSeconds: Network.Options.ReadTimeoutSeconds);
        Record = record;
        this.connections = Math.Clamp(connections, 1, Limits.MaxConnections);
        this.limiter = limiter;
        this.sortIntoCategories = sortIntoCategories;
        origin = new Uri(record.Url);
        proxySettings = proxy ?? new ProxySettings();
        OwnLimiter.SetLimit((record.SpeedLimitKBps ?? 0) * 1024);
        var handler = Network.Handler(proxy ?? new ProxySettings());
        if (!string.IsNullOrEmpty(record.Username))
        {
            // The login is only ever offered to the download's own server, never to a host it redirects to.
            handler.Credentials = Network.CredentialsFor(origin, new NetworkCredential(record.Username, record.Password ?? ""));
            handler.PreAuthenticate = true;
        }
        http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public Task StartAsync()
    {
        cts = new CancellationTokenSource();
        return Task.Run(() => RunAsync(cts.Token));
    }

    public void Pause()
    {
        // Paused at the moment it finished: the file is already saved, so it stays Finished (never downloaded twice).
        if (Record.Status == DownloadStatus.Finished) return;
        Record.Status = DownloadStatus.Paused;
        cts?.Cancel();
        Notify(true);
    }

    public void Discard()
    {
        cts?.Cancel();
        DeleteTemporaryFiles(Record);
    }

    async Task RunAsync(CancellationToken ct)
    {
        try
        {
            Record.Status = DownloadStatus.Probing;
            Record.Error = null;
            Record.RetryAt = null;
            Notify(true);
            if (origin.Scheme is not ("http" or "https"))
                throw new InvalidOperationException("Only http and https links can be downloaded (FTP isn't supported yet)");
            // Debrid (Options → Debrid): a fresh direct link each time, so resuming never uses an expired one.
            if (Debrid.Applies(Record.Url))
            {
                origin = new Uri(await Debrid.ResolveAsync(Record.Url, proxySettings, ct));
                viaDebrid = true;
            }
            await ProbeAsync(ct);
            Record.AutoRetries = null;  // the server answers again: the next problem waits only a short time
            if (!viaDebrid && Record.AcceptsRanges && Record.Size is > 0 && Record.Mirrors is { Count: > 0 })
                pool = new MirrorPool(origin, await VerifyMirrorsAsync(ct));
            Record.Status = DownloadStatus.Downloading;
            Notify(true);
            await DownloadAllAsync(ct);
            if (SingleFile) Finish(); else Join();
        }
        catch (Exception) when (ct.IsCancellationRequested) { /* paused or removed */ }
        catch (LinkExpiredException e) when ((Record.AutoRetries ?? 0) < ExpiryChecks)
        {
            // Refused part-way: try again by itself from where it stopped. The check before the next try tells a
            // passing refusal (it continues) from a link that ran out (refused again, counted here).
            AutoRetry.Plan(Record, DateTime.UtcNow);
            Record.Error = AutoRetry.WaitingMessage(e.Code == 200 ? "The server sent a web page instead of the file" : $"The server refused the link (HTTP {e.Code})", false);
            Record.Status = DownloadStatus.Failed;
            Notify(true);
        }
        catch (LinkExpiredException e)
        {
            // The address stopped working part-way: keep everything and wait for a fresh link (Refresh Link, or the
            // same file clicked again in the browser, which continues it).
            AutoRetry.Clear(Record);
            Record.AwaitingRefresh = true;
            Record.Status = DownloadStatus.Paused;
            Record.Error = e.Message;
            Notify(true);
        }
        catch (Exception e)
        {
            if (e is FileChangedException)
            {
                // Never mix two versions of a file: the next Resume starts from the beginning.
                lock (Record.Segments) Record.Segments = new();
                Record.Validator = null;
                DeleteTemporaryFiles(Record);
            }
            var reason = AutoRetry.Describe(e);
            if (AutoRetry.IsTemporary(e))
            {
                AutoRetry.Plan(Record, DateTime.UtcNow);
                Record.Error = AutoRetry.WaitingMessage(reason, !Record.AcceptsRanges);
            }
            else
            {
                AutoRetry.Clear(Record);
                Record.Error = reason;
            }
            Record.Status = DownloadStatus.Failed;
            Notify(true);
        }
        finally
        {
            DiskSpace.Release(Record.Id);
        }
    }

    /// <summary>Options → Temporary folder (set by the app; empty = write straight into the download's folder).</summary>
    public static string WorkFolder { get; set; } = "";

    static string WorkFolderFor(string folder)
    {
        var t = WorkFolder.Trim();
        if (t.Length == 0) return folder;
        try { Directory.CreateDirectory(t); return Path.GetFullPath(t); } catch { return folder; }
    }

    static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar),
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    bool HasProgress()
    {
        lock (Record.Segments) return Record.Segments.Any(s => s.Written > 0);
    }

    /// <summary>
    /// A part's request, given up when the server accepts the connection but sends no answer within the read timeout
    /// (some file hosts do this under load). Without it the last parts waited forever and the download sat at 100%.
    /// The part is tried again like any other dropped connection.
    /// </summary>
    /// <summary>A web page, or a different length than the file: not the file this download is fetching.</summary>
    bool NotTheFile(HttpResponseMessage res)
    {
        var type = res.Content.Headers.ContentType?.MediaType ?? "";
        if (type.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) && !Record.FileName.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
            && !Record.FileName.EndsWith(".html", StringComparison.OrdinalIgnoreCase)) return true;
        return res.Content.Headers.ContentLength is long length && Record.Size is long size && size > 0 && length != size;
    }

    async Task<HttpResponseMessage> AnsweredAsync(string? range, CancellationToken ct, string? ifRange, Uri src)
    {
        using var answer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        answer.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, options.ReadTimeoutSeconds)));
        try { return await SendAsync(range, answer.Token, ifRange, src); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException($"The server did not answer for {Math.Max(5, options.ReadTimeoutSeconds)} seconds");
        }
    }

    Task<HttpResponseMessage> SendAsync(string? range, CancellationToken ct, string? ifRange = null, Uri? from = null) =>
        Network.SendAsync(http, from ?? origin, url =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
            if (range != null) req.Headers.TryAddWithoutValidation("Range", range);
            if (range != null && ifRange != null) req.Headers.TryAddWithoutValidation("If-Range", ifRange);
            if (!string.IsNullOrEmpty(Record.Referrer)) req.Headers.TryAddWithoutValidation("Referer", Record.Referrer);
            if (!string.IsNullOrEmpty(Record.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", Record.UserAgent);
            if (!viaDebrid) Network.AddPrivateHeaders(req, url, origin, Record.Cookies, null, null);
            return req;
        }, HttpCompletionOption.ResponseHeadersRead, ct);

    async Task ProbeAsync(CancellationToken ct)
    {
        using var res = await AnsweredAsync("bytes=0-0", ct, null, origin); // headers only; the body is never read
        if (Network.IsEmptyRange(res))
        {
            using var full = await AnsweredAsync(null, ct, null, origin);
            ProcessProbe(full);
            return;
        }
        ProcessProbe(res);
    }

    void ProcessProbe(HttpResponseMessage res)
    {
        var code = (int)res.StatusCode;
        if (code == 401) throw new InvalidOperationException("The server asks for a user name and password (use Properties → Login)");
        if (code == 407) throw new InvalidOperationException("The proxy asks for a user name and password (Options → Connection)");
        if (code is 403 or 404 or 410 && HasProgress()) throw new LinkExpiredException(code);
        if (!res.IsSuccessStatusCode) throw new HttpRequestException($"The server answered HTTP {code}", null, res.StatusCode);
        // An expired link that sends you back to the site's web page: keep what was downloaded and wait for a fresh link,
        // instead of deleting it and saving the page as the file.
        if (res.StatusCode == HttpStatusCode.OK && Record.AcceptsRanges && HasProgress() && NotTheFile(res)) throw new LinkExpiredException(200);
        long? size = null;
        var ranges = false;
        if (res.StatusCode == HttpStatusCode.PartialContent && res.Content.Headers.ContentRange?.Length is long total)
        {
            size = total;
            ranges = true;
        }
        else if (res.Content.Headers.ContentLength is >= 0 and var len) size = len;

        var validator = Network.Validator(res);
        // The raw header: the typed one is dropped when a server puts non-ASCII letters in it.
        var cd = res.Content.Headers.NonValidated.TryGetValues("Content-Disposition", out var cdv) ? string.Join(", ", cdv) : null;
        if (FileNames.FromContentDisposition(cd) is { } name && Record.FileName == FileNames.FromUrl(Record.Url)) Record.FileName = name;

        // A matching size alone cannot identify a file that changed between transfers.
        var canResume = Record.Segments.Count > 0 && ranges && Record.AcceptsRanges && size == Record.Size
            && Network.SameVersion(Record.Validator, validator);
        if (canResume && SingleFile && !File.Exists(Record.WorkFile)) canResume = false;  // the .nxpart file was deleted
        if (canResume && !SingleFile && !Directory.Exists(PartsFolder)) canResume = false;
        if (canResume && SingleFile)
        {
            // The last bytes written before the app stopped may not have reached the disk: fetch them again.
            // Only what was flushed to the disk counts (older lists: everything but the last 256 KB of each part).
            lock (Record.Segments)
                foreach (var s in Record.Segments)
                {
                    s.Written = s.Durable is long d ? Math.Clamp(d, 0, s.Written) : Math.Max(0, s.Written - Math.Min(s.Written, ResumeOverlap));
                    s.Durable = s.Written;
                }
            if (Record.Size is long full)
            {
                long have;
                lock (Record.Segments) have = Record.Segments.Sum(s => s.Written);
                if (DiskSpace.Problem(Path.GetDirectoryName(Record.WorkFile)!, full, have, Record.Id) is { } problem)
                    throw new InvalidOperationException(problem);
            }
        }
        else if (canResume)
        {
            foreach (var s in Record.Segments)
            {
                var onDisk = File.Exists(PartPath(s.Id)) ? new FileInfo(PartPath(s.Id)).Length : 0;
                s.Written = Math.Min(onDisk, s.Length ?? onDisk);
                using var f = new FileStream(PartPath(s.Id), FileMode.OpenOrCreate);
                f.SetLength(s.Written);
            }
        }
        else
        {
            DeleteTemporaryFiles(Record);
            var folder = TargetFolder();
            Directory.CreateDirectory(folder);
            if (size is long need && DiskSpace.Problem(folder, need, 0, Record.Id) is { } problem) throw new InvalidOperationException(problem);
            // Options → Temporary folder: the unfinished file lives on a fast drive and moves to its folder at the end.
            var workFolder = WorkFolderFor(folder);
            if (workFolder != folder && size is long need2 && DiskSpace.Problem(workFolder, need2, 0, Record.Id) is { } tempProblem)
                throw new InvalidOperationException(tempProblem + " (the temporary folder)");
            var work = FileNames.Unique(Record.FileName + WorkSuffix, workFolder);
            using (var f = new FileStream(work, FileMode.CreateNew, FileAccess.Write, FileShare.ReadWrite)) DiskSpace.MakeSparse(f);
            Record.WorkFile = work;
            Record.Size = size;
            Record.AcceptsRanges = ranges;
            Record.Validator = validator;
            // The server's own hash of the whole file, when it gives one: checked when the download finishes.
            if (string.IsNullOrWhiteSpace(Record.Checksum) && ServerHash.From(res) is { } hash) Record.Checksum = hash;
            lock (Record.Segments)
            {
                Record.Segments = ranges
                    ? SegmentPlanner.Plan(size, governor.Allowed, options.MinSegment)
                    : new() { new Segment { Id = 0, Start = 0, End = size is > 0 ? size.Value - 1 : -1, Durable = 0 } };
            }
        }
    }

    async Task DownloadAllAsync(CancellationToken outer)
    {
        // One failing part stops its siblings, and they are awaited before anything is cleaned up or reported.
        // A part the server refuses (429/503) is not a failure: it waits and continues later, from where it stopped.
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var ct = stop.Token;
        // Later downloads on the same drive count the space this one still needs.
        if (Record.Size is long total && (Record.WorkFile is { } wf ? Path.GetDirectoryName(wf) : TargetFolder()) is { } where)
        {
            long have;
            lock (Record.Segments) have = Record.Segments.Sum(s => s.Written);
            DiskSpace.Reserve(Record.Id, where, total - have);
        }
        var running = new Dictionary<Task, Segment>();
        var resting = new Dictionary<Segment, DateTime>();  // refused parts: not asked for again before the server's wait ends
        var lastQuietOpen = DateTime.MinValue;               // during a wait, at most one replacement per sample
        using var durability = new Durability(this);
        while (true)
        {
            if (Record.Size == 0 && running.Count == 0) return;
            var now = DateTime.UtcNow;
            governor.Tick(now, running.Count);
            durability.Tick();
            // While the server's wait runs, nothing grows, but a finished connection is still replaced as long as others are
            // being served: the server accepts that many, and idling them would only slow the download down.
            var quiet = now < governor.QuietUntil;
            if (!quiet || running.Count == 0 && !governor.ServerNamedWait
                || running.Count > 0 && running.Count < governor.Allowed && now - lastQuietOpen >= ConnectionGovernor.Sample)
            {
                // While waiting, open at most one connection now; otherwise up to the allowed number.
                var limit = quiet ? Math.Min(governor.Allowed, running.Count + 1) : governor.Allowed;
                if (quiet) lastQuietOpen = now;
                // A refused part rests until the server's wait ends. When the server named no wait, the refusal only
                // meant "too many at once": a connection below the allowed number takes the part over right away.
                var mayTakeResting = !governor.ServerNamedWait && running.Count < governor.Allowed;
                List<Segment> waiting;
                lock (Record.Segments)
                    waiting = Record.Segments.Where(s => !s.IsComplete && !running.ContainsValue(s)
                                                         && (mayTakeResting || !(resting.TryGetValue(s, out var until) && until > now))).ToList();
                foreach (var seg in waiting)
                {
                    if (running.Count >= (Record.AcceptsRanges ? limit : 1)) break;
                    running[SegmentAsync(seg, ct, running.Count > 0)] = seg;
                }
                // Spare connections take over half of the largest remaining part.
                while (Record.AcceptsRanges && running.Count < limit)
                {
                    Segment? added = null;
                    lock (Record.Segments)
                    {
                        var split = SegmentPlanner.SplitLargest(Record.Segments, Record.Segments.Max(s => s.Id) + 1, options.MinSegment);
                        if (split is { } sp)
                        {
                            Record.Segments[sp.Index].End = sp.NewEnd;
                            Record.Segments.Add(sp.Added);
                            added = sp.Added;
                        }
                    }
                    if (added == null) break;
                    running[SegmentAsync(added, ct, true)] = added;
                }
            }
            if (running.Count == 0)
            {
                bool left;
                lock (Record.Segments) left = Record.Segments.Any(s => !s.IsComplete);
                if (!left) return;
                // Nothing runs: "too many connections" no longer applies. Wait the server's own wait when it named one,
                // otherwise a short pause before trying with fewer connections.
                var pause = governor.ServerNamedWait ? governor.QuietUntil - DateTime.UtcNow : TimeSpan.FromSeconds(2);
                await Task.Delay(Max(TimeSpan.FromMilliseconds(200), pause), outer);
                if (!governor.ServerNamedWait) resting.Clear();
                continue;
            }
            var tick = Task.Delay(ConnectionGovernor.Sample, outer);
            var done = await Task.WhenAny(running.Keys.Append(tick));
            if (done == tick) { outer.ThrowIfCancellationRequested(); continue; }
            running.Remove(done, out var doneSegment);
            if (done.IsFaulted && done.Exception?.InnerException is RefusedException refused)
            {
                governor.Refused(DateTime.UtcNow, refused.RetryAfter);  // its part stays as it is and is picked up again
                if (doneSegment != null) resting[doneSegment] = governor.QuietUntil;
                continue;
            }
            if (done.IsFaulted || (done.IsCanceled && !outer.IsCancellationRequested))
            {
                stop.Cancel();
                try { await Task.WhenAll(running.Keys); } catch { /* stopped on purpose */ }
            }
            await done; // rethrows a final failure
        }
    }

    static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <param name="mayYield">Other parts are running: when the server refuses this one, give it back instead of retrying.</param>
    async Task SegmentAsync(Segment seg, CancellationToken ct, bool mayYield = false)
    {
        Interlocked.Increment(ref inFlight);
        try { await SegmentBodyAsync(seg, ct, mayYield); }
        finally { Interlocked.Decrement(ref inFlight); }
    }

    /// <summary>Connections working right now. Parts opened together reach the server in any order, so whether another
    /// connection is running is decided when the server answers, not when the part was started.</summary>
    int inFlight;
    bool OthersRunning => Volatile.Read(ref inFlight) > 1;

    async Task SegmentBodyAsync(Segment seg, CancellationToken ct, bool mayYield)
    {
        var buffer = new byte[256 * 1024];
        long writtenAtStart = -1;
        var refusals = 0;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (Record.AcceptsRanges && writtenAtStart >= 0 && seg.Written > writtenAtStart) attempt = 1; // kept progress: fresh retries
                writtenAtStart = seg.Written;
                if (!Record.AcceptsRanges) seg.Written = 0;
                string? range = null;
                var from = seg.Start + seg.Written;
                if (Record.AcceptsRanges) range = seg.End >= 0 ? $"bytes={from}-{seg.End}" : $"bytes={from}-";
                // Multi-source: this part comes from the fastest source measured so far.
                var src = Record.AcceptsRanges && pool != null ? pool.Take() : origin;
                var mirror = src != origin;
                var started = DateTime.UtcNow;
                var writtenBefore = seg.Written;
                var srcFailed = false;
                try
                {
                using var res = await AnsweredAsync(range, ct, mirror ? null : Network.IfRange(Record.Validator), src);
                if (mirror && res.StatusCode != HttpStatusCode.PartialContent && !ConnectionGovernor.IsRefusal(res.StatusCode))
                {
                    pool!.Drop(src);  // a mirror that cannot send parts is not used again
                    throw new IOException($"The mirror {src.Host} cannot send parts of the file (HTTP {(int)res.StatusCode})");
                }
                if (mirror && res.StatusCode == HttpStatusCode.PartialContent && !Network.RangeMatches(res.Content.Headers.ContentRange, from, Record.Size))
                {
                    pool!.Drop(src);  // a different file: never mixed in
                    throw new IOException($"The mirror {src.Host} has a different file");
                }
                if (Record.AcceptsRanges && res.StatusCode == HttpStatusCode.OK && !mirror)
                {
                    // A web page instead of the file (an expired download link sends you back to the site's page): keep
                    // everything and wait for a fresh link, never "the file changed".
                    if (NotTheFile(res) && HasProgress()) throw new LinkExpiredException(200);
                    // Only a different version is a changed file; the same version sent whole means this connection
                    // ignored the range (busy servers do that now and then), and the part is simply asked for again.
                    if (Network.IfRange(Record.Validator) != null && !Network.SameVersion(Record.Validator, Network.Validator(res)))
                        throw new FileChangedException();
                    // The whole file again instead of the part asked for: this connection ignored the range. Retried.
                    throw new IOException("The server sent the whole file instead of the part asked for");
                }
                var ok = res.StatusCode == HttpStatusCode.PartialContent || (res.StatusCode == HttpStatusCode.OK && !Record.AcceptsRanges);
                if (!ok && ConnectionGovernor.IsRefusal(res.StatusCode))
                {
                    var after = ConnectionGovernor.RetryAfter(res.Headers.RetryAfter, DateTime.UtcNow);
                    if (mayYield || OthersRunning) throw new RefusedException(after, (int)res.StatusCode);
                    governor.Refused(DateTime.UtcNow, after);
                    // The only connection: wait as long as asked (bounded), then try again without using up a retry.
                    await Task.Delay(Max(TimeSpan.FromSeconds(1), governor.QuietUntil - DateTime.UtcNow), ct);
                    attempt--;
                    refusals++;
                    if (refusals > 20) throw new HttpRequestException($"The server stayed busy (HTTP {(int)res.StatusCode})");
                    continue;
                }
                // 403 on an extra connection while others are downloading: the server allows fewer connections (mail.ru
                // and others answer 403, not 429). The part waits and the download continues on fewer connections. When
                // the link really ran out, the last connection is refused too and it counts as expired below.
                if (!ok && !mirror && res.StatusCode == HttpStatusCode.Forbidden && (mayYield || OthersRunning))
                    throw new RefusedException(null, 403);
                if (!ok && !mirror && (int)res.StatusCode is 403 or 404 or 410 && HasProgress())
                    throw new LinkExpiredException((int)res.StatusCode);  // a signed address that ran out: retrying can't help
                if (!ok) throw new HttpRequestException($"HTTP {(int)res.StatusCode}", null, res.StatusCode);
                if (res.StatusCode == HttpStatusCode.PartialContent && !Network.RangeMatches(res.Content.Headers.ContentRange, from, Record.Size))
                    throw new IOException("The server sent a different part of the file than asked for");
                await using var body = await res.Content.ReadAsStreamAsync(ct);
                await using var file = new FileStream(SingleFile ? Record.WorkFile! : PartPath(seg.Id), FileMode.OpenOrCreate,
                    FileAccess.Write, FileShare.ReadWrite, 1, true);  // unbuffered: every write reaches the system at once
                if (SingleFile)
                {
                    // Every range writes its own place in the one file; only a download without ranges starts it over.
                    if (!Record.AcceptsRanges) file.SetLength(0);
                    file.Seek(seg.Start + seg.Written, SeekOrigin.Begin);
                }
                else
                {
                    file.SetLength(seg.Written);
                    file.Seek(seg.Written, SeekOrigin.Begin);
                }
                // A connection that stays silent is dropped and tried again instead of waiting forever.
                using var silent = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    long left;
                    lock (Record.Segments) left = seg.Remaining;
                    if (left <= 0) return; // finished (possibly shortened by a split)
                    // The file is written unbuffered, so small network reads are gathered into one write of 64 KB or more.
                    var n = 0;
                    var want = (int)Math.Min(buffer.Length, left);
                    try
                    {
                        while (true)
                        {
                            silent.CancelAfter(TimeSpan.FromSeconds(options.ReadTimeoutSeconds));
                            var got = await body.ReadAsync(buffer.AsMemory(n, want - n), silent.Token);
                            n += got;
                            if (got == 0 || n >= want || n >= MinWrite) break;
                        }
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested && n == 0)
                    {
                        throw new IOException($"No data received for {options.ReadTimeoutSeconds} seconds");
                    }
                    catch (Exception) when (n > 0 && !ct.IsCancellationRequested)
                    {
                        // The connection broke after some bytes arrived: keep them, the next read reports the problem.
                    }
                    if (n == 0)
                    {
                        if (seg.End < 0)
                        {
                            lock (Record.Segments) seg.End = seg.Start + seg.Written - 1;
                            Record.Size = seg.Written;
                            return;
                        }
                        throw new IOException("The connection closed early");
                    }
                    await file.WriteAsync(buffer.AsMemory(0, n), ct);
                    lock (Record.Segments) seg.Written += n;
                    governor.Received(n);
                    Notify();
                    var a = limiter.Consume(n);
                    var b = OwnLimiter.Consume(n);
                    var wait = a > b ? a : b;
                    if (wait > TimeSpan.Zero) await Task.Delay(wait, ct);
                }
                }
                catch (Exception e) when (e is not OperationCanceledException and not RefusedException) { srcFailed = true; throw; }
                finally { pool?.Done(src, seg.Written - writtenBefore, DateTime.UtcNow - started, srcFailed); }
            }
            catch (Exception e) when (e is not FileChangedException and not RefusedException and not LinkExpiredException
                                      && !ct.IsCancellationRequested && !AutoRetry.IsDiskFull(e)
                                      && !(e is HttpRequestException { StatusCode: { } sc } && !AutoRetry.IsTemporaryStatus((int)sc))
                                      && (attempt < options.Retries || (Record.AcceptsRanges && seg.Written > writtenAtStart)))
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt - 1))), ct);
            }
        }
    }

    /// <summary>
    /// Mirrors are used only when they have exactly the same file: the same size, and the same bytes as the main address
    /// at the start, the middle and the end (64 KB each). Anything else is left out, so a wrong mirror can never get into the file.
    /// </summary>
    async Task<List<Uri>> VerifyMirrorsAsync(CancellationToken ct)
    {
        var size = Record.Size!.Value;
        var len = (int)Math.Min(64 * 1024, size);
        var starts = new[] { 0L, Math.Max(0, size / 2 - len / 2), Math.Max(0, size - len) }.Distinct().ToArray();
        async Task<byte[]?> Sample(Uri src, long at)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                using var res = await SendAsync($"bytes={at}-{at + len - 1}", timeout.Token, null, src);
                if (res.StatusCode != HttpStatusCode.PartialContent || !Network.RangeMatches(res.Content.Headers.ContentRange, at, size)) return null;
                var data = await res.Content.ReadAsByteArrayAsync(timeout.Token);
                return data.Length == len ? data : null;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException && !ct.IsCancellationRequested)
            {
                return null;
            }
        }
        var reference = await Task.WhenAll(starts.Select(at => Sample(origin, at)));
        if (reference.Any(r => r == null)) return new();  // the main address itself cannot be compared: use it alone
        var mirrors = MirrorPool.Clean(Record.Mirrors, Record.Url).Select(m => new Uri(m)).ToList();
        var ok = await Task.WhenAll(mirrors.Select(async m =>
        {
            for (var i = 0; i < starts.Length; i++)
                if (await Sample(m, starts[i]) is not { } got || !got.AsSpan().SequenceEqual(reference[i])) return false;
            return true;
        }));
        return mirrors.Where((_, i) => ok[i]).ToList();
    }

    /// <summary>The in-progress file's name ends with this until the download is complete.</summary>
    public const string WorkSuffix = ".nxpart";
    const long ResumeOverlap = 256 * 1024;
    static readonly TimeSpan DurableEvery = TimeSpan.FromSeconds(5);
    const int MinWrite = 64 * 1024;

    /// <summary>
    /// Written counts what was handed to the system; Durable what is surely on the disk. Every few seconds, one flush of
    /// the whole file (in the background, so no connection waits) makes everything written before it durable, so a
    /// power cut can never leave unwritten bytes counted as done. A download that finishes sooner never waits for it.
    /// </summary>
    sealed class Durability(Transfer t) : IDisposable
    {
        DateTime last = DateTime.UtcNow;
        Task? running;
        FileStream? handle;

        public void Tick()
        {
            if (!t.SingleFile || !t.Record.AcceptsRanges || running is { IsCompleted: false } || DateTime.UtcNow - last < DurableEvery) return;
            last = DateTime.UtcNow;
            List<(Segment Seg, long Upto)> marks;
            lock (t.Record.Segments) marks = t.Record.Segments.Select(s => (s, s.Written)).ToList();
            running = Task.Run(() =>
            {
                try
                {
                    handle ??= new FileStream(t.Record.WorkFile!, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1);
                    handle.Flush(true);
                    lock (t.Record.Segments)
                        foreach (var (seg, upto) in marks)
                            if (seg.Durable is not long d || upto > d) seg.Durable = upto;
                }
                catch { /* not flushed: the older marks stay, resuming fetches a little more */ }
            });
        }

        public void Dispose()
        {
            try { running?.Wait(TimeSpan.FromSeconds(30)); } catch { }
            try { handle?.Dispose(); } catch { }
        }
    }

    /// <summary>Everything has arrived in the .nxpart file: check its size and give it its real name.</summary>
    void Finish()
    {
        var work = Record.WorkFile!;
        var length = new FileInfo(work).Length;
        if (Record.Size is long size)
        {
            if (length < size)
            {
                // Never keep a short file: the next Resume downloads it again from the start.
                lock (Record.Segments) Record.Segments = new();
                DeleteTemporaryFiles(Record);
                throw new IOException($"Size check failed: expected {size} bytes, got {length}. Resume to download it again");
            }
            if (length > size) using (var f = new FileStream(work, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) f.SetLength(size);
        }
        // Written in the temporary folder: moved (copied, on another drive) into its own folder now.
        var final = Path.GetDirectoryName(work)!;
        var target = TargetFolder();
        if (!SameFolder(final, target))
        {
            Directory.CreateDirectory(target);
            if (DiskSpace.Problem(target, new FileInfo(work).Length, 0, Record.Id) is { } problem)
                throw new InvalidOperationException(problem + ". The finished file waits in the temporary folder: free up space, then resume");
            final = target;
            Record.VideoStep = "Moving to the download folder…";
            Notify(true);
        }
        target = FileNames.Unique(Record.FileName, final);
        // A virus scanner or indexer often holds a file that was just closed for a few seconds: wait for it.
        for (var tries = 1; ; tries++)
        {
            try { File.Move(work, target); break; }
            catch (IOException) when (tries < 30 && File.Exists(work) && cts?.IsCancellationRequested != true)
            {
                // A copy to another drive that broke off leaves no half file behind.
                if (File.Exists(target) && !SameFolder(Path.GetDirectoryName(work)!, final)) try { File.Delete(target); } catch { }
                Thread.Sleep(1000);
                target = FileNames.Unique(Record.FileName, final);
            }
            catch when (!SameFolder(Path.GetDirectoryName(work)!, final) && File.Exists(work))
            {
                if (File.Exists(target)) try { File.Delete(target); } catch { }
                Record.VideoStep = null;
                throw;
            }
        }
        Record.VideoStep = null;
        Record.WorkFile = null;
        try { Directory.Delete(PartsFolder, true); } catch { }
        Complete(target);
    }

    /// <summary>The address stopped working after part of the file arrived (a signed link that expired).</summary>
    sealed class LinkExpiredException(int code) : Exception(
        (code == 200 ? "The link has expired (the server sent its web page instead of the file)" : $"The link has expired (HTTP {code})")
        + ". Open the page in your browser and click the download again, or use Refresh Link: it continues from where it stopped")
    {
        public int Code { get; } = code;
    }

    /// <summary>
    /// Automatic tries before a refused link (403/404/410 part-way) counts as expired. Some file hosts refuse a
    /// connection now and then while the link still works (a later Resume continued it), so it is tried again first;
    /// a link that really ran out is refused by the check before every try and stops after these.
    /// </summary>
    public const int ExpiryChecks = 3;

    sealed class FileChangedException() : Exception(
        "The file changed on the server since this download started. Resume to download the new version from the start");

    /// <summary>Downloads started before 0.19: copies the part files into the final file, showing progress.</summary>
    void Join()
    {
        var folder = TargetFolder();
        Directory.CreateDirectory(folder);
        var total = Record.Size ?? Record.Segments.Sum(s => s.Written);
        if (DiskSpace.Problem(folder, total) is { } problem) throw new InvalidOperationException(problem);
        var target = FileNames.Unique(Record.FileName, folder);
        try
        {
            using var output = new FileStream(target, FileMode.CreateNew);
            var buffer = new byte[1 << 20];
            long copied = 0;
            foreach (var s in Record.Segments.OrderBy(s => s.Start))
            {
                using var input = File.OpenRead(PartPath(s.Id));
                int n;
                while ((n = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (cts?.IsCancellationRequested == true) throw new OperationCanceledException();
                    output.Write(buffer, 0, n);
                    copied += n;
                    Record.VideoStep = total > 0 ? $"Joining parts… {copied * 100 / total}%" : "Joining parts…";
                    Notify();
                }
            }
            if (Record.Size is long size && output.Length != size)
                throw new IOException($"Size check failed: expected {size} bytes, got {output.Length}");
        }
        catch
        {
            // Keep the parts so Resume can try again, and never leave a half-written file behind.
            try { File.Delete(target); } catch { }
            Record.VideoStep = null;
            throw;
        }
        Record.VideoStep = null;
        try { Directory.Delete(PartsFolder, true); } catch { }
        Complete(target);
    }

    void Complete(string target)
    {
        if (Checksum.Parse(Record.Checksum) != null)
        {
            Record.ChecksumResult = Checksum.Verify(Record.Checksum!, target);
            if (Record.ChecksumResult.Contains("does not match"))
                Record.Error = "The checksum does not match: the file may be damaged or not the one expected";
        }
        Record.SavedPath = target;
        Record.FileName = Path.GetFileName(target);
        Record.Status = DownloadStatus.Finished;
        Record.Finished = DateTime.Now;
        AutoRetry.Clear(Record);
        Notify(true);
        http.Dispose();
    }

    void Notify(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - lastNotify).TotalMilliseconds < 250) return;
        lastNotify = now;
        Changed?.Invoke(Record);
    }
}

public static class Network
{
    /// <summary>Advanced connection settings from Options (the app sets them when it starts and when they change).</summary>
    public static NetworkOptions Options { get; set; } = new();

    /// <summary>Same server and no step down from https: cookies and logins may be sent there.</summary>
    public static bool SameSite(Uri url, Uri origin) =>
        string.Equals(url.Host, origin.Host, StringComparison.OrdinalIgnoreCase) && url.Port == origin.Port
        && !(origin.Scheme == Uri.UriSchemeHttps && url.Scheme != Uri.UriSchemeHttps);

    /// <summary>Cookies and a Basic login, only for the download's own server.</summary>
    public static void AddPrivateHeaders(HttpRequestMessage req, Uri url, Uri origin, string? cookies, string? user, string? password)
    {
        if (!SameSite(url, origin)) return;
        if (!string.IsNullOrEmpty(cookies)) req.Headers.TryAddWithoutValidation("Cookie", cookies);
        if (!string.IsNullOrEmpty(user))
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{user}:{password}")));
    }

    /// <summary>A login that only answers challenges from the download's own server.</summary>
    public static ICredentials CredentialsFor(Uri origin, NetworkCredential login)
    {
        var cache = new CredentialCache();
        var prefix = new Uri(origin.GetLeftPart(UriPartial.Authority));
        foreach (var scheme in new[] { "Basic", "Digest", "NTLM", "Negotiate" }) cache.Add(prefix, scheme, login);
        return cache;
    }

    /// <summary>
    /// Sends a request and follows redirects by hand (at most 10, http/https only). `build` makes the request for each
    /// address, so private headers are decided per hop and never reach another host.
    /// </summary>
    public static async Task<HttpResponseMessage> SendAsync(HttpClient http, Uri start, Func<Uri, HttpRequestMessage> build,
        HttpCompletionOption option, CancellationToken ct)
    {
        var url = start;
        for (var hop = 0; hop < 10; hop++)
        {
            using var req = build(url);
            var res = await http.SendAsync(req, option, ct);
            var code = (int)res.StatusCode;
            if (code is >= 300 and < 400 && res.Headers.Location is { } loc)
            {
                url = loc.IsAbsoluteUri ? loc : new Uri(url, loc);
                res.Dispose();
                if (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)
                    throw new InvalidOperationException("Redirect to an unsupported address");
                continue;
            }
            return res;
        }
        throw new InvalidOperationException("Too many redirects");
    }

    /// <summary>The file's version as the server names it: a strong ETag, else Last-Modified (null if neither).</summary>
    public static string? Validator(HttpResponseMessage res)
    {
        if (res.Headers.ETag is { IsWeak: false } tag) return tag.Tag;
        if (res.Content.Headers.LastModified is { } lm) return lm.ToString("R");
        return null;
    }

    /// <summary>A saved partial file can be reused only when both responses identify the same version.</summary>
    public static bool SameVersion(string? saved, string? now) => !string.IsNullOrEmpty(saved) && saved == now;

    public static bool IsEmptyRange(HttpResponseMessage res) =>
        res.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable &&
        res.Content.Headers.ContentRange is { HasRange: false, Length: 0 } range &&
        range.Unit.Equals("bytes", StringComparison.OrdinalIgnoreCase);

    /// <summary>The If-Range value: the server then answers 200 with the whole file if it changed, never a wrong part.</summary>
    public static string? IfRange(string? validator) => string.IsNullOrEmpty(validator) ? null : validator;

    /// <summary>A 206 answer must start where we asked and belong to a file of the expected size.</summary>
    public static bool RangeMatches(ContentRangeHeaderValue? cr, long from, long? size) =>
        cr is { From: long f } && f == from && (size is not long s || cr.Length is not long total || total == s);

    /// <summary>Connection settings with the chosen proxy. Redirects are followed by hand so cookies never leave the original host.</summary>
    public static SocketsHttpHandler Handler(ProxySettings p)
    {
        var h = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            AutomaticDecompression = DecompressionMethods.None,
            MaxConnectionsPerServer = Limits.MaxConnections,
            ConnectTimeout = TimeSpan.FromSeconds(Math.Clamp(Options.ConnectTimeoutSeconds, 3, 300)),
        };
        // Encrypted DNS for direct connections (with a proxy, the proxy looks the name up).
        var doh = Options.DnsOverHttps.Trim();
        var useDoh = Options.EncryptedDns && (p.Mode is ProxyMode.None or ProxyMode.System) && (p.Mode == ProxyMode.None || !HasSystemProxy());
        var bind = Options.BindAdapter.Trim();
        var ipVersion = Options.IpVersion is "ipv4" or "ipv6" ? Options.IpVersion : "any";
        if (useDoh || bind.Length > 0 || ipVersion != "any")
        {
            var timeout = h.ConnectTimeout;
            // With a chosen adapter every connection (also the one to a proxy) starts from its address, checked each time.
            h.ConnectCallback = (ctx, ct) => Adapters.ConnectAsync(bind.Length > 0 ? Adapters.AddressesOf(bind) : null, ctx.DnsEndPoint,
                (host, t) => Resolve(host, useDoh ? doh : null, ipVersion, t), timeout, ct);
        }
        var host = p.Host.Trim();
        switch (p.Mode)
        {
            case ProxyMode.None:
                h.UseProxy = false;
                break;
            case ProxyMode.Http or ProxyMode.Socks when host.Length > 0:
                var scheme = p.Mode == ProxyMode.Socks ? "socks5" : "http";
                var proxy = new WebProxy(new Uri($"{scheme}://{host}:{p.Port}"));
                if (p.Username.Length > 0) proxy.Credentials = new NetworkCredential(p.Username, p.Password);
                h.Proxy = proxy;
                h.UseProxy = true;
                break;
            case ProxyMode.Pac when host.Length > 0:
                h.Proxy = new PacProxy(host, p.Username.Length > 0 ? new NetworkCredential(p.Username, p.Password) : null);
                h.UseProxy = true;
                break;
        }
        return h;
    }

    /// <summary>The server's addresses (from the system's DNS, or DNS over TLS / HTTPS when set) in the chosen IP version.
    /// With encrypted DNS there is never a fallback to the system's DNS: a failed lookup fails the connection.</summary>
    public static Task<IPAddress[]> Resolve(string host, string? doh, string ipVersion, CancellationToken ct) => Resolve(host, doh, ipVersion, Options, ct);

    /// <summary>The same with the given network settings instead of the app's.</summary>
    public static async Task<IPAddress[]> Resolve(string host, string? doh, string ipVersion, NetworkOptions options, CancellationToken ct)
    {
        IPAddress[] all;
        if (doh != null && Nexonic.Core.DnsOverTls.ParseServer(options.DnsOverTls) is { } dot) all = await Nexonic.Core.DnsOverTls.ResolveAsync(dot, host, ct);
        else if (doh != null && NetworkOptions.DnsOverHttpsUrlOk(doh)) all = await DnsOverHttps.ResolveAsync(doh, host, ct);
        else if (doh != null) throw new HttpRequestException("Encrypted DNS is set up but no server can be used (Options → Connection).");
        else all = await Dns.GetHostAddressesAsync(host, ct);
        var usable = NetworkOptions.OfVersion(all, ipVersion);
        if (usable.Length == 0 && all.Length > 0)
            throw new HttpRequestException($"{host} has no {(ipVersion == "ipv6" ? "IPv6" : "IPv4")} address (Options → Connection → Internet addresses).");
        return usable;
    }

    /// <summary>An HTTP client for the app's own downloads (engines, updates): system proxy, encrypted DNS when set,
    /// redirects followed (https never drops to http).</summary>
    public static HttpClient Client(TimeSpan timeout)
    {
        var h = Handler(new ProxySettings { Mode = ProxyMode.System });
        h.AllowAutoRedirect = true;
        h.MaxAutomaticRedirections = 10;
        return new HttpClient(h) { Timeout = timeout };
    }

    /// <summary>Null when this kind of download may run with the DNS settings; else why not. With strict encrypted DNS,
    /// programs that look names up themselves (video and gallery engines, torrents) need a proxy that does the lookup.</summary>
    public static string? StrictDnsBlocks(string what, ProxySettings proxy, NetworkOptions? options = null) =>
        (options ?? Options) is var o && o.StrictDns && o.EncryptedDns && !(proxy.Mode is ProxyMode.Http or ProxyMode.Socks && proxy.Host.Trim().Length > 0)
            ? $"Strict encrypted DNS is on: {what} would look names up with the system's DNS. Set a proxy in Options → Connection, or turn strict mode off."
            : null;

    static bool HasSystemProxy()
    {
        try { return HttpClient.DefaultProxy.GetProxy(new Uri("https://example.com")) is { } u && u.Host != "example.com"; }
        catch { return false; }
    }
}
