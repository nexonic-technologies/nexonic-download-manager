using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Nexonic.Core;

namespace Nexonic.Linux;

public sealed class AddOptions
{
    public string? Folder { get; set; }
    public string? FileName { get; set; }
    public string QueueId { get; set; } = DownloadQueue.MainId;
    public bool Start { get; set; } = true;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string Checksum { get; set; } = "";
    public int SpeedLimitKBps { get; set; }
    public DownloadEngine Engine { get; set; } = DownloadEngine.Auto;
    public bool AudioOnly { get; set; }
    public int? MaxHeight { get; set; }    // a single video link's highest picture quality (null = best)
    public string? InfoJson { get; set; }  // a single video link's details, already looked up in the Add window
    public string? Package { get; set; }   // Link Grabber package name
    public bool Unpack { get; set; }       // unpack the package's archives when all of it is done
    public bool Gallery { get; set; }
    public string Mirrors { get; set; } = "";  // more addresses of the same file, one per line
    public bool SkipDuplicates { get; set; }   // leave out links that repeat a download you have (see Duplicates)      // the whole gallery with the gallery engine
}

/// <summary>
/// Queues, scheduler, persistence and after-download actions, the same as the Windows app's (UI thread only).
/// The window calls <see cref="Tick"/> twice a second and hands copied text to <see cref="OfferClipboard"/>;
/// <c>post</c> runs work on the UI thread.
/// </summary>
public sealed partial class DownloadManager
{
    public event Action<DownloadRecord>? Finished;
    public event Action<string, string>? Notify;
    public event Action<string>? ClipboardLink;
    public event Action? QuitRequested;
    /// <summary>A link clicked in the browser that should open the download window.</summary>
    public event Action<DownloadJob>? DownloadDialogRequested;
    public event Action<Row>? ProgressRequested;
    public event Action? ShowRequested;

    readonly Dictionary<Guid, IDownloader> transfers = new();
    readonly HashSet<string> queuesWithWork = new();
    readonly SpeedLimiter limiter = new();
    readonly Action<Action> post;
    string? lastClipboard;
    string lastMinute = "";
    int ticks;
    readonly DataCap dataCap = DataCap.Load();
    readonly HashSet<Guid> heldByCap = new();
    readonly Dictionary<Guid, long> lastReceived = new();
    bool capHolding;

    public DownloadManager(Action<Action> post)
    {
        this.post = post;
        var first = !File.Exists(AppPaths.Settings);
        DataMoveProblem = DataLocation.ApplyPending(AppPaths.Default);
        Settings = Load<AppSettings>(AppPaths.Settings) ?? new AppSettings();
        Settings.Upgrade();
        if (first) LinuxDefaults(Settings);
        foreach (var q in Load<List<DownloadQueue>>(AppPaths.Queues) ?? new()) Queues.Add(q);
        if (!Queues.Any(q => q.IsMain)) Queues.Insert(0, DownloadQueue.Main());
        foreach (var r in Load<List<DownloadRecord>>(AppPaths.Downloads) ?? new())
        {
            if (r.IsActive) r.Status = DownloadStatus.Queued;
            r.Manual = null;
            if (Settings.RemoveMissingOnStart && MissingFiles.IsMissing(r)) continue; // its file was deleted or moved
            Rows.Add(new Row(r, QueueName));
        }
        // Lists and settings saved by 0.6.1 hold cookies and passwords in plain text: encrypt them now.
        if (File.Exists(AppPaths.Settings)) Write(AppPaths.Settings, Settings);
        if (File.Exists(AppPaths.Downloads)) Save();
        limiter.SetLimit(Settings.SpeedLimitKBps * 1024);
        Network.Options = Settings.Network.Clamped();
        Transfer.WorkFolder = Settings.TempFolder;
        if (Settings.StartWithComputer) new Integration().SetAutostart(true);  // follows an AppImage that was moved
        Debrid.Settings = Settings.Debrid;
        FileCategories.Custom = CustomCategory.Clean(Settings.CustomCategories);
        Units.Apply(Settings);
        AudioConversion.Format = Settings.AudioFormat;
        EnginePaths.YtDlp = Settings.YtDlpPath?.Trim() ?? "";
        EnginePaths.FFmpeg = Settings.FFmpegPath?.Trim() ?? "";
        SiteVideo.ExtraArguments = Settings.Finish.VideoArguments();
        // The app reads the inbox once its windows are ready (CollectInbox), so browser links get the download window.
        Schedule();
        UpdateWakeTimer();
        Task.Run(() =>
        {
            Leftovers.Clear(AppPaths.Parts, Path.GetTempPath());
            SiteVideoTools.Prepare(); // keeps the video engine current
        });
        // Downloads waiting after a temporary problem are tried at once when the network is back or the computer wakes.
        retryWatcher = new AutoRetry.Watcher(() => post(RetryWaitingNow));
    }

    /// <summary>First start on Linux: the desktop's Downloads folder and ClamAV for the optional virus scan.</summary>
    public static void LinuxDefaults(AppSettings s)
    {
        s.Folder = LinuxSystem.DownloadFolder();
        s.ScanCommand = "clamscan --no-summary";
    }

    /// <summary>Options were saved (the app shows or hides the drop target).</summary>
    public event Action? SettingsApplied;

    public void ApplySettings(AppSettings s)
    {
        Settings = s;
        Pac.Reset();
        if (TorrentRuntime.Unavailable(s) != null)
            foreach (var row in Rows.Where(r => r.Record.Torrent != null && r.Record.IsActive).ToList()) Pause(row);
        limiter.SetLimit(s.SpeedLimitKBps * 1024);
        Network.Options = s.Network.Clamped();
        Transfer.WorkFolder = s.TempFolder;
        new Integration().SetAutostart(s.StartWithComputer);
        Debrid.Settings = s.Debrid;
        FileCategories.Custom = CustomCategory.Clean(s.CustomCategories);
        Units.Apply(s);
        AudioConversion.Format = s.AudioFormat;
        foreach (var r in Rows) r.Refresh(); // sizes, speeds and dates in the chosen units
        EnginePaths.YtDlp = s.YtDlpPath?.Trim() ?? "";
        EnginePaths.FFmpeg = s.FFmpegPath?.Trim() ?? "";
        SiteVideo.ExtraArguments = s.Finish.VideoArguments();
        SettingsApplied?.Invoke();
        Write(AppPaths.Settings, s);
        Schedule();
    }

    // ---- adding ----

    /// <summary>Adds every file of a Metalink document with its mirrors and checksum (checked when it finishes).</summary>
    public int AddMetalink(string xml, AddOptions? o = null)
    {
        o ??= new AddOptions();
        var n = 0;
        foreach (var e in Metalink.Parse(xml))
        {
            var job = new DownloadJob(e.Urls[0], e.Name) { Mirrors = e.Urls.Skip(1).ToList(), Checksum = e.Checksum };
            if (job.IsValid) { Add(job, o); n++; }
        }
        return n;
    }

    /// <summary>Adds the downloads of a list saved by another download manager (see <see cref="DownloadLists"/>), waiting
    /// in the chosen queue, without the ones you already have. Returns how many were added and how many were skipped.</summary>
    public (int Added, int Skipped) AddImported(string text, AddOptions? o = null)
    {
        o ??= new AddOptions { Start = false };
        int added = 0, skipped = 0;
        foreach (var job in DownloadLists.Read(text).Jobs)
        {
            if (!job.IsValid || IsDuplicate(job.Url, job.FileName, o.Folder)) { skipped++; continue; }
            if (Add(job, o) != null) added++; else skipped++;
        }
        return (added, skipped);
    }

    public int AddLinks(string text, AddOptions? o = null)
    {
        o ??= new AddOptions();
        if (CurlCommand.Looks(text))
        {
            // A browser's "Copy as cURL": the same address with its referrer, cookies, browser name and login.
            if (CurlCommand.Parse(text).Request is not { } c) return 0;
            var fromCurl = new DownloadJob(c.Url, string.IsNullOrWhiteSpace(o.FileName) ? null : o.FileName, c.Referrer, c.Cookies, c.UserAgent);
            if (o.Username.Length == 0 && c.Username != null) fromCurl = fromCurl with { Username = c.Username, Password = c.Password };
            if (!fromCurl.IsValid) return 0;
            Add(fromCurl, o);
            return 1;
        }
        var lines = Links.Split(text);
        var n = 0;
        foreach (var line in lines)
        {
            var job = new DownloadJob(line, lines.Count == 1 && !string.IsNullOrWhiteSpace(o.FileName) ? o.FileName : null);
            if (lines.Count == 1) job = job with { InfoJson = o.InfoJson, MaxHeight = o.MaxHeight };
            if (o.SkipDuplicates && job.IsValid && IsDuplicate(job.Url, job.FileName, o.Folder)) continue;
            if (job.IsValid) { Add(job, o); n++; }
        }
        return n;
    }

    public Guid? Add(DownloadJob job, AddOptions? o = null)
    {
        if (!job.IsValid) return null;
        job = job with { Url = Links.Unwrap(job.Url) };  // e.g. a Google Images result: the picture itself, not Google's page
        o ??= new AddOptions();
        if (!o.Gallery && OpenList(job)) return null;
        var engine = o.Gallery ? DownloadEngine.Gallery : o.Engine == DownloadEngine.Auto
            ? job.Site == true ? DownloadEngine.Video : job.Stream == true ? DownloadEngine.Hls : SmartDownload.Detect(job.Url)
            : o.Engine;
        // Remote .torrent URLs remain ordinary files until explicitly opened in the torrent preview.
        var site = engine == DownloadEngine.Video;
        var stream = engine == DownloadEngine.Hls;
        var name = job.FileName is { Length: > 0 } n ? FileNames.Sanitize(n) : FileNames.FromUrl(job.Url);
        if (stream) name = Path.GetFileNameWithoutExtension(name) + ".mp4";
        if (site && string.IsNullOrEmpty(job.FileName)) name = $"Video from {new Uri(job.Url).Host}";
        if (o.Gallery && string.IsNullOrEmpty(job.FileName)) name = $"Gallery from {new Uri(job.Url).Host}";
        // A link the user asked to refresh: keep what is downloaded and continue from the new address.
        if (Rows.FirstOrDefault(r => r.Record.AwaitingRefresh == true && r.Record.FileName == name) is { } waiting)
        {
            var w = waiting.Record;
            w.Url = job.Url;
            w.Cookies = job.Cookies ?? w.Cookies;
            w.Referrer = job.Referrer ?? w.Referrer;
            w.AwaitingRefresh = null;
            w.Status = DownloadStatus.Queued;
            w.Error = null;
            waiting.Refresh();
            Save();
            Schedule();
            return w.Id;
        }
        // Settings for this website (Options → Sites): its folder unless another one was chosen, its login, user agent and limit.
        var profile = HostProfiles.Match(Settings.HostProfiles, job.Url);
        var chosenFolder = job.Folder ?? o.Folder;
        if (profile?.Folder is { Length: > 0 } siteFolder && (chosenFolder == null || chosenFolder == Settings.Folder || chosenFolder == Settings.StartFolder)) chosenFolder = siteFolder;
        var limit = job.SpeedLimitKBps ?? (o.SpeedLimitKBps > 0 ? o.SpeedLimitKBps : profile?.SpeedLimitKBps ?? 0);
        var start = job.Start ?? (profile?.StartAtOnce == false ? false : o.Start);
        var rec = new DownloadRecord
        {
            Torrent = !o.Gallery && SmartDownload.Detect(job.Url) == DownloadEngine.Torrent ? new TorrentMetadata { MetadataPending = true } : null,
            Url = job.Url, Referrer = job.Referrer, Cookies = job.Cookies, UserAgent = profile?.UserAgent is { Length: > 0 } ua ? ua : job.UserAgent,
            Folder = chosenFolder ?? Settings.Folder,
            FileName = name,
            QueueId = job.Queue is { Length: > 0 } qn ? QueueIdNamed(qn)
                : o.QueueId == DownloadQueue.MainId && profile?.QueueName is { Length: > 0 } pq ? QueueIdNamed(pq) : o.QueueId,
            Username = job.Username ?? NullIfEmpty(o.Username) ?? NullIfEmpty(profile?.Username ?? ""),
            Password = job.Password ?? NullIfEmpty(o.Password) ?? (job.Username == null && NullIfEmpty(o.Username) == null ? NullIfEmpty(profile?.Password ?? "") : null),
            Checksum = job.Checksum ?? NullIfEmpty(o.Checksum),
            Mirrors = MirrorPool.Clean(job.Mirrors ?? (o.Mirrors ?? "").Split('\n').ToList(), job.Url) is { Count: > 0 } mirrors ? mirrors : null,
            SpeedLimitKBps = limit > 0 ? limit : null,
            Status = start ? DownloadStatus.Queued : DownloadStatus.Paused,
            IsStream = stream ? true : null,
            SiteVideo = site ? true : null,
            AudioOnly = site && (job.AudioOnly ?? o.AudioOnly) ? true : null,
            InfoJson = site ? job.InfoJson : null,
            MaxHeight = site && !(job.AudioOnly ?? o.AudioOnly) ? job.MaxHeight : null,
            Package = o.Package is { Length: > 0 } pk ? pk : null,
            UnpackWhenDone = o.Unpack ? true : null,
            Gallery = o.Gallery ? true : null,
        };
        Rows.Insert(0, new Row(rec, QueueName));
        Schedule();
        Save();
        return rec.Id;
    }

    /// <summary>
    /// Downloads handed over by the browser extension and the ndm command. A link clicked in the browser opens the
    /// download window (unless turned off); the same link already downloading is never added twice.
    /// </summary>
    /// <summary>A .torrent file or magnet link opened from outside the app, to show in the Add Torrent window.</summary>
    public event Action<string>? TorrentRequested;

    public void Resume(Row row)
    {
        if (row.Record.Status is DownloadStatus.Paused or DownloadStatus.Failed)
        {
            row.Record.Status = DownloadStatus.Queued;
            row.Record.Error = null;
            AutoRetry.Clear(row.Record);
        }
        // With separate slots for downloads resumed by hand, this one starts in those without starting its whole queue.
        if (Settings.MaxManualActive > 0) row.Record.Manual = true;
        else if (Queues.FirstOrDefault(q => q.Id == row.Record.Queue) is { Running: false } queue) queue.Running = true;
        row.Refresh();
        Schedule();
    }

    /// <summary>Continues from a new address (or waits for one from the browser), keeping what is downloaded.</summary>
    public void Refresh(Row row, string? link)
    {
        if (transfers.Remove(row.Record.Id, out var t)) t.Pause();
        var r = row.Record;
        if (link != null && new DownloadJob(link).IsValid)
        {
            r.Url = link.Trim();
            r.AwaitingRefresh = null;
            r.Status = DownloadStatus.Queued;
            r.Error = null;
        }
        else
        {
            r.AwaitingRefresh = true;
            r.Status = DownloadStatus.Paused;
            r.Error = "Waiting for a fresh link from the browser";
        }
        row.Refresh();
        Save();
        Schedule();
    }

    public void SetDetails(Row row, string username, string password, string checksum, int limitKBps, string queueId)
    {
        var r = row.Record;
        r.Username = NullIfEmpty(username);
        r.Password = NullIfEmpty(password);
        r.Checksum = NullIfEmpty(checksum);
        r.SpeedLimitKBps = limitKBps > 0 ? limitKBps : null;
        r.QueueId = queueId;
        if (transfers.TryGetValue(r.Id, out var t))
        {
            if (r.Torrent != null)
            {
                transfers.Remove(r.Id);
                t.Pause();
                r.Status = DownloadStatus.Queued; // Native limit is applied when the worker restarts/rechecks pieces.
            }
            else t.OwnLimiter.SetLimit(Math.Max(0, limitKBps) * 1024);
        }
        row.Refresh();
        Save();
        Schedule();
    }

    /// <summary>Checks the finished file against an expected checksum (the file is read in the background).</summary>
    public async Task<string> VerifyAsync(Row row, string expected)
    {
        if (row.Record.SavedPath is not { } path || !File.Exists(path)) return "The file is not downloaded yet";
        if (Nexonic.Core.Checksum.Parse(expected) == null) return "Paste an MD5, SHA-1, SHA-256 or SHA-512 value";
        var result = await Task.Run(() => Nexonic.Core.Checksum.Verify(expected, path));
        row.Record.Checksum = expected;
        row.Record.ChecksumResult = result;
        row.Refresh();
        Save();
        return result;
    }

    /// <summary>Sets the computer's wake-up clock for the next queue start that should wake it (a minute early).</summary>
    public void UpdateWakeTimer()
    {
        if (!Queues.Any(q => q.WakeToStart) || LinuxSystem.WakeUnavailable() != null) return;
        var now = DateTime.Now;
        var next = Queues.Where(q => q.WakeToStart).Select(q => QueueClock.NextStart(q, now.AddMinutes(1))).Where(t => t != null).Min();
        LinuxSystem.SetWake(next?.AddMinutes(-1));
    }

    /// <summary>The sound for this event (Options → After Download), unless it is quiet time.</summary>
    void PlaySound(Sounds.Event e)
    {
        if (Sounds.Pick(Settings, e, DateTime.Now) is not { } file) return;
        Task.Run(() => { if (file.Length == 0 || !LinuxSystem.PlayFile(file)) LinuxSystem.PlayDoneSound(); });
    }

    void AfterQueue(DownloadQueue q)
    {
        PlaySound(Sounds.Event.QueueDone);
        switch (q.AfterDone)
        {
            case Nexonic.Core.AfterQueue.Quit:
                Save();
                QuitRequested?.Invoke();
                break;
            case Nexonic.Core.AfterQueue.Sleep:
                Save();
                Notify?.Invoke("Queue finished", $"{q.Name} is done. The computer will sleep now.");
                Task.Run(() => { if (!LinuxSystem.Suspend()) post(() => Notify?.Invoke("Could not sleep", "The system did not allow the app to suspend the computer.")); });
                break;
            case Nexonic.Core.AfterQueue.ShutDown:
                Save();
                Task.Run(() =>
                {
                    var ok = LinuxSystem.ShutDownSoon();
                    post(() => Notify?.Invoke(ok ? "Queue finished" : "Could not shut down",
                        ok ? $"{q.Name} is done. The computer shuts down in one minute (shutdown -c cancels)."
                           : $"{q.Name} is done, but the system did not allow the app to shut down the computer."));
                });
                break;
        }
    }

    void StartTransfer(Row row)
    {
        var profile = HostProfiles.Match(Settings.HostProfiles, row.Record.Url);
        var proxy = profile?.Proxy ?? Settings.Proxy;
        // Auto (the default) grows up to its maximum while it helps; a number set in Options or for the site is used as is.
        var auto = Settings.AutoConnections && profile?.MaxConnections == null;
        var connections = Math.Clamp(auto ? Settings.AutoMaxConnections : profile?.MaxConnections ?? Settings.Connections, 1, Limits.MaxConnections);
        var context = new DownloadContext(connections, limiter, Settings.SortIntoCategoryFolders, proxy,
            TransferOptions.From(Network.Options, profile), Settings.TorrentsEnabled, Settings.SpeedLimitKBps,
            Settings.TorrentPortForwarding, Settings.TorrentEncryption, auto);
        var t = new DownloadProviders().Create(row.Record, context);
        transfers[row.Record.Id] = t;
        row.Record.Status = DownloadStatus.Probing;
        t.Changed += rec => post(() => Changed(row, rec, t));
        _ = t.StartAsync();
    }

    // ---- after a download ----

    // ---- keeping files in sync ----

    bool syncing;

    void AfterDownload(DownloadRecord rec)
    {
        // An updated synced file takes the old copy's place and keeps its name.
        if (!DownloadSync.Finished(rec, DateTime.Now)) RenameMask.RenameFinished(rec, Settings.Finish.RenameMask);
        FinishNotice.Send(Settings.Finish.NotifyUrl, rec.FileName, true);
        if (rec.SavedPath is not { } path) return;
        // Where the file came from, as browsers record it on Linux (shown by file managers).
        if (Settings.MarkDownloads) LinuxSystem.MarkOrigin(path, rec.Url);
        PlaySound(Sounds.Event.Finished);
        if (Settings.ScanEnabled) Scan(path);
        Finished?.Invoke(rec);
    }

    void Scan(string path)
    {
        var words = CommandLineTool.Words(Settings.ScanCommand);
        if (words.Count == 0) return;
        var name = Path.GetFileName(path);
        Task.Run(() =>
        {
            bool ok;
            try
            {
                var psi = new ProcessStartInfo(words[0]) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
                foreach (var w in words.Skip(1)) psi.ArgumentList.Add(w);
                psi.ArgumentList.Add(path);
                using var p = Process.Start(psi)!;
                _ = p.StandardOutput.ReadToEndAsync();
                _ = p.StandardError.ReadToEndAsync();
                p.WaitForExit();
                ok = p.ExitCode == 0;
            }
            catch { ok = false; }
            post(() =>
                Notify?.Invoke(ok ? "Virus scan passed" : "Virus scan warning", ok ? name : $"{name}: the scanner reported a problem or could not run"));
        });
    }

    // ---- clipboard and timer ----

    /// <summary>
    /// The window reads the clipboard every tick and passes the text here: a newly copied download link opens the Add window.
    /// The first text seen is only remembered (a link copied before the app started is not offered again).
    /// </summary>
    public void OfferClipboard(string? text)
    {
        text ??= "";
        if (lastClipboard == null) { lastClipboard = text; return; }
        if (text == lastClipboard) return;
        lastClipboard = text;
        if (!Settings.MonitorClipboard) return;
        if (FileTypes.DownloadLink(text, FileTypes.Parse(Settings.ClipboardTypes)) is { } u && Rows.All(r => r.Record.Url != u.AbsoluteUri && r.Record.Url != text.Trim()))
            ClipboardLink?.Invoke(u.AbsoluteUri);
    }

    /// <summary>Twice a second: speeds, the inbox, the timetable and saving.</summary>
    public void Tick()
    {
        foreach (var r in Rows) if (r.Record.IsActive) r.Tick(); else if (AutoRetry.Waiting(r.Record)) r.Refresh();  // the retry countdown
        CountData();
        if (++ticks % 2 == 0)
        {
            CollectInbox();
            RunTimetable();
            CheckQueuesDone();
        }
        retryWatcher.Tick(DateTime.UtcNow);
        if (ticks % 2 == 0) RetryDue();
        if (ticks % 4 == 0)
        {
            SaveInBackground();
            if (Settings.DataCapMB > 0) dataCap.Save();
        }
        if (ticks % 120 == 30) CheckProfiles();  // saved profiles, once a minute
        if (ticks % 120 == 90) CheckSyncs();     // files kept in sync, once a minute
    }

    // The regular save (every 2 seconds) writes in the background, so a long history never makes the window stutter.
    // Every save is numbered: an older one finishing late can never overwrite a newer one.
    readonly object saveLock = new();
    long saveSeq, savedSeq;
    Task saving = Task.CompletedTask;

    // ---- automatic retries (see AutoRetry) ----

    readonly AutoRetry.Watcher retryWatcher;
    readonly HashSet<Guid> warnedNoResume = new();
    const long NoResumeWarning = 200L * 1024 * 1024;

    /// <summary>Saves atomically, with cookies and passwords encrypted with the keyring's key (see Secrets).</summary>
    static void Write<T>(string path, T value)
    {
        try { SafeFile.Write(path, Secrets.SerializeSealed(value)); }
        catch { }
    }
}

/// <summary>One row in the table; raises change notifications for the bound columns.</summary>
public sealed class Row : System.ComponentModel.INotifyPropertyChanged
{
    public DownloadRecord Record { get; }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    readonly Func<string, string> queueName;
    readonly Queue<long> recent = new();   // received bytes at each of the last ticks
    public double SpeedBytes { get; private set; }

    public Row(DownloadRecord r, Func<string, string> queueName)
    {
        Record = r;
        this.queueName = queueName;
    }

    public string Name => Record.FileName;
    public string Size => Record.Size is long s ? Bytes(s) : "–";
    public double Percent => Record.Progress * 100;
    public string Speed => Record.IsActive && SpeedBytes > 0 ? Units.Speed(SpeedBytes) : "";
    public string TimeLeft => Record.IsActive ? TimeLeftText.Of(Record.Size, Record.Received, SpeedBytes) : "";
    /// <summary>Video sites and streams take a few seconds to look up the best quality before the first byte arrives.</summary>
    public bool PreparingVideo => Record.IsActive && (Record.SiteVideo == true || Record.IsStream == true) && Record.Received == 0;
    public string Status => PreparingVideo ? L.T("Preparing video…") : Record.Status switch
    {
        DownloadStatus.Queued => L.T("Queued"),
        DownloadStatus.Probing => L.T("Connecting…"),
        DownloadStatus.Downloading => Record.Gallery == true ? $"{Record.StreamDone ?? 0} {L.T("files")}" : $"{Percent:0}%",
        DownloadStatus.Seeding => "Seeding",
        DownloadStatus.Paused => L.T(Record.AwaitingRefresh == true ? "Waiting for link" : "Stopped"),
        DownloadStatus.Finished => L.T(Record.ChecksumResult?.Contains("not") == true ? "Checksum failed" : MissingFiles.IsMissing(Record) ? "File missing" : "Complete"),
        _ when AutoRetry.Waiting(Record) => RetryText(Record.RetryAt!.Value),
        _ => L.T(Record.IsCanceled ? "Canceled" : "Error"),
    };
    /// <summary>"Retrying in 25 s" while a download waits after a temporary problem.</summary>
    static string RetryText(DateTime at)
    {
        var left = Math.Max(0, (int)Math.Ceiling((at - DateTime.UtcNow).TotalSeconds));
        return left == 0 ? L.T("Retrying…") : left < 60 ? $"{L.T("Retrying in")} {left} s" : $"{L.T("Retrying in")} {(left + 59) / 60} min";
    }
    public string Queue => queueName(Record.Queue);
    /// <summary>Status colour (#RRGGBB), the same as the Windows app's.</summary>
    public string StatusColor => Record.Status switch
    {
        DownloadStatus.Downloading or DownloadStatus.Probing or DownloadStatus.Seeding => StatusColors.Accent,
        DownloadStatus.Queued => StatusColors.Waiting,
        DownloadStatus.Paused => StatusColors.Idle,
        DownloadStatus.Finished => Record.ChecksumResult?.Contains("not") == true ? StatusColors.Bad : StatusColors.Good,
        _ when AutoRetry.Waiting(Record) => StatusColors.Waiting,
        _ => Record.IsCanceled ? StatusColors.Idle : StatusColors.Bad,
    };
    public string Added => ListColumns.When(Record.Added);
    public string Finished => ListColumns.When(Record.Finished);
    public string SaveFolder => ListColumns.Folder(Record);
    public string CanResume => L.T(ListColumns.Resume(Record));
    public string Peers => ListColumns.Peers(Record);
    public string Ratio => ListColumns.Ratio(Record);
    public string Uploaded => ListColumns.Uploaded(Record);
    public string Category => Record.Category.ToString();

    public void Tick()
    {
        // Averaged over the last 6 seconds: video sites deliver in bursts, so a single tick is often 0.
        recent.Enqueue(Record.Received);
        while (recent.Count > 13) recent.Dequeue();
        SpeedBytes = recent.Count > 1 ? Math.Max(0, (recent.Last() - recent.Peek()) / ((recent.Count - 1) * 0.5)) : 0;
        Refresh();
    }

    public void Refresh() => PropertyChanged?.Invoke(this, new(""));

    public static string Bytes(long n) => Units.Size(n);
}

/// <summary>The app's colours (Nexonic blue and the status colours).</summary>
public static class StatusColors
{
    public const string Accent = "#1F6FEB";
    public const string Waiting = "#D9821E";
    public const string Idle = "#8B949E";
    public const string Good = "#2DA44E";
    public const string Bad = "#CF222E";
}
