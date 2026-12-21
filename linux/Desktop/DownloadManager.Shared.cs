using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Nexonic.Core;

#if NEXONIC_LINUX
namespace Nexonic.Linux;
#else
namespace Nexonic.App;
#endif

/// <summary>The download manager code that is the same on Windows and Linux. Each app keeps only its own parts
/// (start-up, timers, notifications, sleep and shut down) in its DownloadManager.cs.</summary>
public sealed partial class DownloadManager
{
    public ObservableCollection<Row> Rows { get; } = new();
    public ObservableCollection<DownloadQueue> Queues { get; } = new();
    public AppSettings Settings { get; private set; }
    /// <summary>The Converter's jobs (two at a time), with the bundled ffmpeg.</summary>
    public ConverterQueue Conversions { get; } = new(() => FFmpeg.Path);
    public void RequestQuit() => QuitRequested?.Invoke();

    /// <summary>True when this link repeats a download you have (see <see cref="Duplicates"/>).</summary>
    public bool IsDuplicate(string url, string? fileName, string? folder) =>
        Duplicates.Find(Rows.Select(r => r.Record), url, fileName ?? FileNames.FromUrl(url),
            FileCategories.TargetFolder(folder ?? Settings.Folder, fileName ?? FileNames.FromUrl(url), Settings.SortIntoCategoryFolders, url)).Kind != Duplicates.Kind.None;

    /// <summary>Called every few seconds: the "while in use" limit when someone uses the computer, else the usual one.</summary>
    /// The speed schedule, when a rule applies now, replaces the general limit.
    public void ApplyIdleLimit() =>
        limiter.SetLimit(Idle.Effective(SpeedSchedule.LimitAt(SpeedSchedule.Parse(Settings.SpeedScheduleText).Rules, DateTime.Now) ?? Settings.SpeedLimitKBps,
            Settings.ActiveSpeedLimitKBps, Settings.ActiveSpeedLimitKBps > 0 ? Idle.Time() : null) * 1024);

    /// <summary>Explicit, previewed torrent entry point. Browser/CLI/local API validators remain HTTP-only.</summary>
    public Guid AddTorrent(string source, TorrentMetadata metadata, AddOptions options)
    {
        if (TorrentRuntime.Unavailable(Settings) is { } reason) throw new InvalidOperationException(reason);
        var waiting = metadata.MetadataPending && source.Trim().StartsWith("magnet:?", StringComparison.OrdinalIgnoreCase);
        if (SmartDownload.Detect(source) != DownloadEngine.Torrent || !waiting && (metadata.Files.Count == 0 || string.IsNullOrEmpty(metadata.Metainfo)))
            throw new ArgumentException("Preview a local torrent or magnet before adding it.");
        var rec = new DownloadRecord { Url = source, FileName = metadata.Name, Size = metadata.SelectedSize,
            Folder = options.Folder ?? Settings.Folder, QueueId = options.QueueId, Torrent = metadata,
            Status = options.Start ? DownloadStatus.Queued : DownloadStatus.Paused,
            SpeedLimitKBps = options.SpeedLimitKBps > 0 ? options.SpeedLimitKBps : null };
        Rows.Insert(0, new Row(rec, QueueName));
        Save();
        Schedule();
        return rec.Id;
    }

    public void SetTorrentPriorities(Row row, IReadOnlyList<int> priorities)
    {
        var torrent = row.Record.Torrent ?? throw new ArgumentException("This is not a torrent.");
        // Validate a copy before altering a running task or its previous selection.
        var candidate = new TorrentMetadata { Files = torrent.Files, FilePriorities = priorities.ToList() };
        var selectedSize = candidate.SelectedSize;
        var changed = !torrent.Priorities().SequenceEqual(candidate.Priorities());
        Pause(row);
        torrent.FilePriorities = candidate.FilePriorities;
        if (changed)
        {
            torrent.PayloadComplete = false; torrent.CompletionNotified = false; torrent.Sha256.Clear();
            torrent.Received = 0; // The new selection must be verified again.
            row.Record.SavedPath = null; row.Record.Finished = null;
        }
        row.Record.Size = selectedSize;
        row.Record.Status = DownloadStatus.Paused;
        row.Refresh();
        Save();
    }

    /// <summary>Saves a torrent's limits, connections, seeding, file priorities and trackers. A running torrent takes them
    /// right away; a stopped one uses them when it starts.</summary>
    public void ApplyTorrentSettings(Row row, TorrentMetadata settings, int limitKBps, IReadOnlyList<int> priorities, List<string> trackers)
    {
        var torrent = row.Record.Torrent ?? throw new ArgumentException("This is not a torrent.");
        var candidate = new TorrentMetadata { Files = torrent.Files, FilePriorities = priorities.ToList() };
        var selectedSize = candidate.SelectedSize;
        var changed = !torrent.Priorities().SequenceEqual(candidate.Priorities());
        var trackersChanged = !trackers.SequenceEqual(torrent.Trackers);
        torrent.Seed = settings.Seed; torrent.Dht = settings.Dht; torrent.RatioLimit = settings.RatioLimit; torrent.SeedSeconds = settings.SeedSeconds;
        torrent.UploadLimitKBps = settings.UploadLimitKBps; torrent.MaxConnections = settings.MaxConnections; torrent.MaxUploads = settings.MaxUploads;
        torrent.Sequential = settings.Sequential; torrent.Trackers = trackers;
        row.Record.SpeedLimitKBps = limitKBps;
        if (transfers.TryGetValue(row.Record.Id, out var t) && t is TorrentTransfer running
            && running.Apply(torrent, limitKBps, changed ? candidate.Priorities() : null, trackersChanged ? trackers : null))
        {
            torrent.FilePriorities = candidate.FilePriorities;
            if (changed) { torrent.CompletionNotified = false; row.Record.Size = selectedSize; }
            row.Refresh(); Save();
            return;
        }
        if (changed) SetTorrentPriorities(row, priorities);
        else { row.Refresh(); Save(); }
    }

    /// <summary>Connected peers of a running torrent.</summary>
    public IReadOnlyList<TorrentPeer> TorrentPeers(Row row) =>
        transfers.TryGetValue(row.Record.Id, out var t) && t is TorrentTransfer running ? running.Peers() : Array.Empty<TorrentPeer>();
    /// <summary>Asks the trackers and DHT for more peers now.</summary>
    public void Reannounce(Row row) { if (transfers.TryGetValue(row.Record.Id, out var t) && t is TorrentTransfer running) running.Reannounce(); }
    public bool IsRunning(Row row) => transfers.ContainsKey(row.Record.Id);

    /// <summary>Checks a torrent's downloaded pieces again (damaged or missing ones are downloaded again).</summary>
    public void Recheck(Row row)
    {
        if (row.Record.Torrent == null) return;
        if (transfers.TryGetValue(row.Record.Id, out var t) && t is TorrentTransfer running && running.Recheck()) return;
        if (transfers.Remove(row.Record.Id, out var other)) other.Pause();
        TorrentTransfer.ForgetProgress(row.Record);
        row.Record.Status = DownloadStatus.Paused;
        Resume(row);
        Save();
    }

    static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;
    /// <summary>Shows the Add Torrent window for each torrent opened from the file manager or a browser.</summary>
    public void CollectTorrents()
    {
        if (TorrentRequested == null) return;
        foreach (var source in TorrentInbox.Collect()) TorrentRequested(source);
    }

    public void CollectInbox()
    {
        CollectTorrents();
        var browser = false;
        foreach (var j in new Inbox().Collect())
        {
            if (j.FromBrowser == true) browser = true;
            if (AddForConversion(j)) continue;  // the extension's "Convert with Nexonic"
            if (Rows.FirstOrDefault(r => r.Record.Url == j.Url && (r.Record.IsActive || r.Record.Status == DownloadStatus.Queued)) is { } dup)
            {
                if (Settings.ShowProgressWindow && j.FromBrowser == true) ProgressRequested?.Invoke(dup);
                continue;
            }
            if (TakeBrowserRequest(j)) continue;
            if (j.FromBrowser == true && Settings.ShowDownloadDialog && DownloadDialogRequested != null)
            {
                DownloadDialogRequested(j);
                continue;
            }
            var id = Add(j);
            if (id is Guid g && j.FromBrowser == true && j.Start != false && Settings.ShowProgressWindow
                && Rows.FirstOrDefault(r => r.Record.Id == g) is { } row)
                ProgressRequested?.Invoke(row);
        }
        if (browser && Settings.BringToFrontOnBrowserDownload) ShowRequested?.Invoke();
    }

    // ---- control ----

    public void Pause(Row row)
    {
        if (transfers.Remove(row.Record.Id, out var t)) t.Pause();
        else if (row.Record.Status == DownloadStatus.Queued) row.Record.Status = DownloadStatus.Paused;
        else if (AutoRetry.Waiting(row.Record)) row.Record.Status = DownloadStatus.Paused;  // stops the automatic retries
        AutoRetry.Clear(row.Record);
        row.Record.Manual = null;
        row.Refresh();
        Schedule();
    }

    /// <summary>Stops the download and deletes what was downloaded, but keeps it in the list as Canceled (Resume starts it
    /// again from the beginning). Torrents are removed from the list as before; their files stay on disk.</summary>
    public void Cancel(Row row)
    {
        var r = row.Record;
        if (r.Torrent != null) { Remove(row); return; }
        if (transfers.Remove(r.Id, out var t)) t.Discard();
        if (r.Status == DownloadStatus.Finished) return;
        Transfer.DeleteTemporaryFiles(r);
        r.Status = DownloadStatus.Failed;
        r.Error = DownloadRecord.CanceledMessage;
        r.Segments = new();
        r.VideoParts = null;
        r.VideoStep = null;
        r.StreamDone = null;
        r.StreamBytes = null;
        row.Refresh();
        Save();
        Schedule();
    }

    public void Remove(Row row)
    {
        if (transfers.Remove(row.Record.Id, out var t)) t.Discard();
        Transfer.DeleteTemporaryFiles(row.Record);
        try { if (row.Record.InfoJson is { } info) File.Delete(info); } catch { }
        Rows.Remove(row);
        Save();
        Schedule();
    }

    public void PauseAll() { foreach (var r in Rows.ToList()) if (r.Record.IsActive || r.Record.Status == DownloadStatus.Queued) Pause(r); }
    public void ResumeAll() { foreach (var r in Rows.ToList()) if (r.Record.Status is DownloadStatus.Paused or DownloadStatus.Failed) Resume(r); }
    /// <summary>Removes finished downloads whose file was deleted or moved outside the app; returns how many.</summary>
    public int RemoveMissing()
    {
        var gone = Rows.Where(r => MissingFiles.IsMissing(r.Record)).ToList();
        foreach (var r in gone) Rows.Remove(r);
        if (gone.Count > 0) Save();
        return gone.Count;
    }

    public string? DataMoveProblem { get; }

    public void ClearFinished() { foreach (var r in Rows.Where(r => r.Record.Status == DownloadStatus.Finished).ToList()) Remove(r); }

    /// <summary>Moves downloads to another queue (drag onto a queue in the sidebar, or Move to Queue).</summary>
    public void MoveToQueue(IEnumerable<Row> rows, string queueId)
    {
        if (Queues.All(q => q.Id != queueId)) return;
        foreach (var r in rows.ToList())
            if (r.Record.Queue != queueId)
                SetDetails(r, r.Record.Username ?? "", r.Record.Password ?? "", r.Record.Checksum ?? "", r.Record.SpeedLimitKBps ?? 0, queueId);
    }

    // ---- queues and scheduler ----

    public string QueueName(string id) => Queues.FirstOrDefault(q => q.Id == id) is { } q ? (q.IsMain ? L.T(q.Name) : q.Name) : L.T("Main queue");

    string QueueIdNamed(string name)
    {
        if (Queues.FirstOrDefault(q => string.Equals(q.Name, name, StringComparison.OrdinalIgnoreCase)) is { } found) return found.Id;
        var q = new DownloadQueue { Name = name, Running = true };
        Queues.Add(q);
        SaveQueues();
        return q.Id;
    }

    public DownloadQueue NewQueue()
    {
        var n = Queues.Count + 1;
        while (Queues.Any(q => q.Name == $"Queue {n}")) n++;
        var queue = new DownloadQueue { Name = $"Queue {n}" };
        Queues.Add(queue);
        SaveQueues();
        return queue;
    }

    public void DeleteQueue(DownloadQueue q)
    {
        if (q.IsMain) return;
        foreach (var r in Rows.Where(r => r.Record.QueueId == q.Id)) { r.Record.QueueId = null; r.Refresh(); }
        Queues.Remove(q);
        SaveQueues();
        Save();
        Schedule();
    }

    public void StartQueue(string id)
    {
        if (Queues.FirstOrDefault(q => q.Id == id) is not { } queue) return;
        queue.Running = true;
        foreach (var row in Rows.Where(r => r.Record.Queue == id && r.Record.AwaitingRefresh != true &&
                                            r.Record.Status is DownloadStatus.Paused or DownloadStatus.Failed))
        {
            row.Record.Status = DownloadStatus.Queued;
            row.Record.Error = null;
            row.Refresh();
        }
        SaveQueues();
        Save();
        Schedule();
    }

    public void StopQueue(string id)
    {
        if (Queues.FirstOrDefault(q => q.Id == id) is not { } queue) return;
        queue.Running = false;
        foreach (var row in Rows.Where(r => r.Record.Queue == id && r.Record.IsActive).ToList())
        {
            if (transfers.Remove(row.Record.Id, out var t)) t.Pause();
            row.Record.Status = DownloadStatus.Queued; // waits for the queue to start again
            row.Refresh();
        }
        SaveQueues();
        Save();
    }

    /// <summary>Remembers the folder chosen in an Add window (Options → General → "folder I used last time").</summary>
    public void RememberFolder(string? folder)
    {
        var before = Settings.LastFolder;
        Settings.UsedFolder(folder);
        if (before != Settings.LastFolder) Write(AppPaths.Settings, Settings);
    }

    public void SaveQueues()
    {
        Write(AppPaths.Queues, Queues.ToList());
        UpdateWakeTimer();
    }

    void RunTimetable()
    {
        var now = DateTime.Now;
        var minute = QueueClock.HhMm(now);
        if (minute == lastMinute) return;
        lastMinute = minute;
        foreach (var q in Queues.ToList())
        {
            if (QueueClock.ShouldStart(q, now))
            {
                StartQueue(q.Id);
                q.LastStartDay = QueueClock.DayKey(now);
                SaveQueues();
            }
            else if (QueueClock.ShouldStop(q, now)) StopQueue(q.Id);
        }
    }

    void CheckQueuesDone()
    {
        foreach (var q in Queues.Where(q => q.Running).ToList())
        {
            var busy = Rows.Any(r => r.Record.Queue == q.Id && (r.Record.IsActive || r.Record.Status == DownloadStatus.Queued));
            if (busy) { queuesWithWork.Add(q.Id); continue; }
            if (!queuesWithWork.Remove(q.Id)) continue;
            if (!q.IsMain) { q.Running = false; SaveQueues(); }
            AfterQueue(q);
        }
    }

    void Schedule()
    {
        if (capHolding) return; // the download limit is reached: nothing starts until the next period
        foreach (var q in Queues.Where(q => q.Running).ToList())
        {
            var limit = q.IsMain ? Settings.MaxActive : q.MaxActive;
            var slots = Math.Max(1, limit) - transfers.Values.Count(t => t.Record.Queue == q.Id && t.Record.Status != DownloadStatus.Seeding && t.Record.Manual != true);
            foreach (var row in Rows.Reverse().Where(r => r.Record.Queue == q.Id && r.Record.Status == DownloadStatus.Queued && r.Record.Manual != true).ToList())
            {
                if (slots-- <= 0) break;
                StartTransfer(row);
            }
        }
        // Downloads resumed by hand: their own slots, whether or not their queue runs.
        var manual = Settings.MaxManualActive - transfers.Values.Count(t => t.Record.Manual == true && t.Record.Status != DownloadStatus.Seeding);
        foreach (var row in Rows.Reverse().Where(r => r.Record.Manual == true && r.Record.Status == DownloadStatus.Queued).ToList())
        {
            if (manual-- <= 0) break;
            StartTransfer(row);
        }
    }

    void Changed(Row row, DownloadRecord rec, IDownloader t)
    {
        if (!transfers.TryGetValue(rec.Id, out var current) || current != t) return; // already stopped by the app
        row.Refresh();
        if (rec.Torrent is { PayloadComplete: true, CompletionNotified: false } torrent)
        {
            torrent.CompletionNotified = true;
            AfterDownload(rec);
            Save();
            if (rec.Status == DownloadStatus.Seeding) Schedule();
        }
        // A big file from a server that can't continue a stopped download: say so once, before anything goes wrong.
        if (rec.Status == DownloadStatus.Downloading && !rec.AcceptsRanges && rec.Size > NoResumeWarning && rec.Torrent == null
            && rec.SiteVideo != true && rec.IsStream != true && rec.Gallery != true && warnedNoResume.Add(rec.Id))
            Notify?.Invoke("This download can't be resumed", $"{rec.FileName}: the server can't continue a stopped download, so if the connection drops it starts over");
        if (rec.Status is not (DownloadStatus.Finished or DownloadStatus.Failed or DownloadStatus.Paused)) return;
        transfers.Remove(rec.Id);
        rec.Manual = null;
        if (rec.Status == DownloadStatus.Finished && rec.Torrent == null && !ConvertFinished(rec)) AfterDownload(rec);
        // A temporary problem is retried by itself: no "failed" alert for it (only when it gives up for good).
        if (rec.Status == DownloadStatus.Failed && !AutoRetry.Waiting(rec)) { Notify?.Invoke("Download failed", $"{rec.FileName}: {rec.Error}"); FinishNotice.Send(Settings.Finish.NotifyUrl, rec.FileName, false); PlaySound(Sounds.Event.Failed); }
        if (rec.Status == DownloadStatus.Paused && rec.AwaitingRefresh == true) Notify?.Invoke("The link has expired", $"{rec.FileName}: click the download again in your browser, or use Refresh Link, to continue");
        Save();
        Schedule();
    }

    /// <summary>Checks the synced files that are due, one at a time in the background (once a minute). A changed file
    /// is downloaded again; the old copy is replaced only when the new one is complete (see <see cref="DownloadSync"/>).</summary>
    async void CheckSyncs()
    {
        if (syncing) return;
        var due = Rows.Where(r => DownloadSync.Due(r.Record, DateTime.Now) && !transfers.ContainsKey(r.Record.Id)).ToList();
        if (due.Count == 0) return;
        syncing = true;
        try
        {
            using var http = new System.Net.Http.HttpClient(Network.Handler(Settings.Proxy)) { Timeout = TimeSpan.FromSeconds(60) };
            var changed = false;
            foreach (var row in due)
            {
                var r = row.Record;
                var check = await DownloadSync.CheckAsync(r, http, CancellationToken.None);
                if (!Rows.Contains(row) || r.Status != DownloadStatus.Finished) continue;
                r.SyncChecked = DateTime.Now;
                if (check.Result == DownloadSync.Result.Changed)
                {
                    DownloadSync.PrepareRedownload(r);
                    Notify?.Invoke("Updated on the server", $"{r.FileName}: downloading the new version");
                    changed = true;
                }
                row.Refresh();
            }
            Save();
            if (changed) Schedule();
        }
        finally { syncing = false; }
    }

    /// <summary>Keep In Sync: how often to check these finished files for a new version (null = off).</summary>
    public void SetSync(IEnumerable<Row> rows, int? hours)
    {
        foreach (var row in rows)
        {
            if (row.Record.Torrent != null || row.Record.SiteVideo == true || row.Record.IsStream == true) continue;
            row.Record.SyncHours = hours is > 0 ? hours : null;
            row.Record.SyncChecked = DateTime.Now;
            row.Refresh();
        }
        Save();
    }

    /// <summary>Checks these synced files now instead of at their next time.</summary>
    public void CheckSyncNow(IEnumerable<Row> rows)
    {
        foreach (var row in rows) if (row.Record.SyncHours is > 0) row.Record.SyncChecked = null;
        CheckSyncs();
    }

    /// <summary>Download limit: counts what arrived since the last tick; at the limit, downloads stop until the next period.</summary>
    void CountData()
    {
        long got = 0;
        foreach (var r in Rows)
        {
            var now = r.Record.Received;
            if (r.Record.IsActive && lastReceived.TryGetValue(r.Record.Id, out var before) && now > before) got += now - before;
            lastReceived[r.Record.Id] = now;
        }
        if (Settings.DataCapMB <= 0) { if (capHolding) ReleaseCap(); return; }
        if (dataCap.Roll(DateTime.Now, Settings.DataCapHours) && capHolding) ReleaseCap();
        if (capHolding && !dataCap.Reached(Settings.DataCapMB)) ReleaseCap();
        if (!dataCap.Add(got, Settings.DataCapMB) || capHolding) return;
        capHolding = true;
        foreach (var r in Rows.Where(r => r.Record.IsActive && r.Record.Status != DownloadStatus.Seeding).ToList())
        {
            heldByCap.Add(r.Record.Id);
            Pause(r);
        }
        dataCap.Save();
        Notify?.Invoke("Download limit reached", $"Downloads continue {dataCap.NextPeriod(Settings.DataCapHours):ddd HH:mm} (Options → Connection → Download limit).");
    }

    void ReleaseCap()
    {
        capHolding = false;
        foreach (var r in Rows.Where(r => heldByCap.Contains(r.Record.Id) && r.Record.Status == DownloadStatus.Paused).ToList()) Resume(r);
        heldByCap.Clear();
        Schedule();
    }

    /// <summary>"512 MB of 2 GB used, resets Tue 14:00" while a download limit is set.</summary>
    public string? DataCapStatus => Settings.DataCapMB > 0 ? dataCap.Describe(Settings.DataCapMB, Settings.DataCapHours) : null;

    // ---- backup ----

    /// <summary>Settings, queues and the list as a backup file (passwords and cookies are left out).</summary>
    public string ExportBackup(string appVersion) => Backup.Export(Settings, Queues, Rows.Select(r => r.Record), appVersion);

    /// <summary>Adds the backup's queues and downloads that are not here yet; optionally takes its settings. Returns how many downloads were added.</summary>
    public int ImportBackup(string json, bool settingsToo)
    {
        var file = Backup.Parse(json);
        foreach (var q in file.Queues ?? new())
            if (!Queues.Any(x => x.Id == q.Id) && !q.IsMain) { q.Running = false; Queues.Add(q); }
        var added = Backup.NewDownloads(file, Rows.Select(r => r.Record));
        foreach (var r in added.AsEnumerable().Reverse())
        {
            if (r.QueueId != null && Queues.All(q => q.Id != r.QueueId)) r.QueueId = null;
            Rows.Insert(0, new Row(r, QueueName));
        }
        if (settingsToo && file.Settings is { } s)
        {
            // Passwords are not in backups; programs to run and the API stay as set on this computer.
            Backup.KeepLocal(s, Settings);
            ApplySettings(s);
        }
        SaveQueues();
        Save();
        Schedule();
        return added.Count;
    }

    /// <summary>Saves the list. Each record is copied with its parts list locked, so a running download changing its
    /// parts can't make the save fail.</summary>
    public void Save() { var (seq, list) = Snapshot(); WriteIfNewer(seq, list); }

    void SaveInBackground()
    {
        if (!saving.IsCompleted) return;  // the previous one is still writing: the next tick saves again
        var (seq, list) = Snapshot();
        saving = Task.Run(() => WriteIfNewer(seq, list));
    }

    (long Seq, List<DownloadRecord> List) Snapshot() => (Interlocked.Increment(ref saveSeq), Rows.Select(r => r.Record.SnapshotForSave()).ToList());

    void WriteIfNewer(long seq, List<DownloadRecord> list)
    {
        lock (saveLock)
        {
            if (seq <= savedSeq) return;
            Write(AppPaths.Downloads, list);
            savedSeq = seq;
        }
    }

    /// <summary>Downloads whose wait after a temporary problem is over start again, from where they stopped.</summary>
    void RetryDue()
    {
        var now = DateTime.UtcNow;
        var any = false;
        foreach (var row in Rows)
        {
            var r = row.Record;
            if (!AutoRetry.Due(r, now) || transfers.ContainsKey(r.Id)) continue;
            r.Status = DownloadStatus.Queued;
            r.RetryAt = null;  // the count stays, so the next wait is longer if it fails again
            r.Error = null;
            row.Refresh();
            any = true;
        }
        if (any) { Save(); Schedule(); }
    }

    /// <summary>The network is back or the computer woke up: no need to sit out the rest of the waits.</summary>
    void RetryWaitingNow()
    {
        var now = DateTime.UtcNow;
        foreach (var row in Rows) AutoRetry.Soon(row.Record, now);
        RetryDue();
    }

    static T? Load<T>(string path) => SafeFile.Load(path, Secrets.DeserializeOpened<T>);
}
