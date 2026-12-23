using System.Net;
using System.Net.Http.Headers;

namespace Nexonic.Core;

/// <summary>What the app needs from any running download.</summary>
public interface IDownloader
{
    DownloadRecord Record { get; }
    SpeedLimiter OwnLimiter { get; }
    event Action<DownloadRecord>? Changed;
    Task StartAsync();
    void Pause();
    void Discard();
}

/// <summary>
/// Downloads streamed video (HLS): picks the best quality, fetches the pieces in parallel, resumes after a pause or
/// restart, joins them and, when ffmpeg is installed, turns the result into one .mp4 with picture and sound.
/// </summary>
public sealed class StreamTransfer : IDownloader
{
    public DownloadRecord Record { get; }
    public SpeedLimiter OwnLimiter { get; } = new();
    public event Action<DownloadRecord>? Changed;

    readonly SpeedLimiter limiter;
    readonly int connections;
    readonly bool sortIntoCategories;
    readonly HttpClient http;
    readonly object gate = new();
    CancellationTokenSource? cts;
    DateTime lastNotify = DateTime.MinValue;

    string PartsFolder => Path.Combine(AppPaths.Parts, Record.Id.ToString("N"));
    string Piece(string track, int i) => Path.Combine(PartsFolder, $"{track}-{i}.seg");

    public StreamTransfer(DownloadRecord record, int connections, SpeedLimiter limiter, bool sortIntoCategories = false, ProxySettings? proxy = null)
    {
        Record = record;
        this.limiter = limiter;
        this.connections = Math.Clamp(connections, 1, 8);
        this.sortIntoCategories = sortIntoCategories;
        OwnLimiter.SetLimit((record.SpeedLimitKBps ?? 0) * 1024);
        var handler = Network.Handler(proxy ?? new ProxySettings());
        // Redirects are followed by hand (Network.SendAsync) so cookies and the login never reach another host.
        // No limit on a piece's whole time (a slow line may need minutes): only a silent server is given up, see FetchAsync.
        http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    public Task StartAsync()
    {
        cts = new CancellationTokenSource();
        return Task.Run(() => RunAsync(cts.Token));
    }

    public void Pause()
    {
        // Paused at the moment it finished: the file is already saved, so it stays Finished.
        if (Record.Status == DownloadStatus.Finished) return;
        Record.Status = DownloadStatus.Paused;
        cts?.Cancel();
        Notify(true);
    }

    public void Discard()
    {
        cts?.Cancel();
        try { Directory.Delete(PartsFolder, true); } catch { }
    }

    void Notify(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - lastNotify).TotalMilliseconds < 250) return;
        lastNotify = now;
        Changed?.Invoke(Record);
    }

    sealed class HttpFailure(int code) : Exception(code is 403 or 404 or 410
        ? $"The video link has expired (HTTP {code}). Play the video again and use Refresh Link"
        : $"The server answered HTTP {code}")
    {
        public int Code { get; } = code;
    }

    async Task<byte[]> FetchAsync(HLS.Piece piece, CancellationToken ct, long max = int.MaxValue)
    {
        var silence = TimeSpan.FromSeconds(Math.Max(5, Network.Options.ReadTimeoutSeconds));
        var origin = new Uri(Record.Url);
        for (var attempt = 1; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            using var silent = CancellationTokenSource.CreateLinkedTokenSource(ct);
            silent.CancelAfter(silence);
            try
            {
                using var res = await Network.SendAsync(http, piece.Url, u =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, u);
                    if (!string.IsNullOrEmpty(Record.Referrer)) req.Headers.TryAddWithoutValidation("Referer", Record.Referrer);
                    if (!string.IsNullOrEmpty(Record.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", Record.UserAgent);
                    // Pieces often live on other hosts (CDNs): cookies and the login only go to the playlist's own server.
                    Network.AddPrivateHeaders(req, u, origin, Record.Cookies, Record.Username, Record.Password);
                    if (piece.Length is long part) req.Headers.Range = new RangeHeaderValue(piece.Offset, piece.Offset + part - 1);
                    return req;
                }, HttpCompletionOption.ResponseHeadersRead, silent.Token);
                if (!res.IsSuccessStatusCode) throw new HttpFailure((int)res.StatusCode);
                // A server that ignores ranges sends the whole file: only this piece's bytes are kept.
                var skip = piece.Length != null && res.StatusCode == HttpStatusCode.OK ? piece.Offset : 0;
                await using var body = await res.Content.ReadAsStreamAsync(silent.Token);
                using var data = new MemoryStream();
                var buffer = new byte[64 * 1024];
                while (piece.Length is not long want || data.Length < want)
                {
                    silent.CancelAfter(silence);
                    var n = await body.ReadAsync(buffer, silent.Token);
                    if (n == 0) break;
                    var from = (int)Math.Min(skip, n);
                    skip -= from;
                    var keep = piece.Length is long all ? (int)Math.Min(n - from, all - data.Length) : n - from;
                    data.Write(buffer, from, keep);
                    if (data.Length > max) throw new HLS.Failure("This link is not a video playlist");
                }
                if (data.Length == 0) throw new IOException("An empty piece was received");
                if (piece.Length is long expected && data.Length < expected) throw new IOException("A piece arrived only in part");
                return data.ToArray();
            }
            catch (Exception e) when (!ct.IsCancellationRequested && attempt < 6 && e is not HLS.Failure)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt - 1))), ct);
            }
        }
    }

    async Task<HLS.Playlist> PlaylistAsync(Uri url, CancellationToken ct) =>
        HLS.Parse(System.Text.Encoding.UTF8.GetString(await FetchAsync(new HLS.Piece(url), ct, 32 << 20)), url);

    async Task RunAsync(CancellationToken ct)
    {
        try
        {
            Record.Status = DownloadStatus.Probing;
            Record.Error = null;
            Record.IsStream = true;
            Notify(true);
            var tracks = new List<(string Name, HLS.Media Media)>();
            var top = await PlaylistAsync(new Uri(Record.Url), ct);
            if (!top.IsMaster) tracks.Add(("video", top.Media!));
            else
            {
                var best = HLS.Best(top.Variants)!;
                var video = await PlaylistAsync(best.Url, ct);
                tracks.Add(("video", video.Media ?? throw new HLS.Failure("This link is not a video playlist")));
                if (best.AudioGroup is { } g && top.Audio.TryGetValue(g, out var a) && (await PlaylistAsync(a, ct)).Media is { } sound)
                    tracks.Add(("audio", sound));
            }
            if (tracks.Any(t => t.Media.Encryption != "NONE")) throw new HLS.Failure("This video is copy-protected and can't be saved");
            Directory.CreateDirectory(PartsFolder);
            Record.StreamTotal = tracks.Sum(t => t.Media.Segments.Count + (t.Media.InitSegment == null ? 0 : 1));
            Record.StreamDone = 0;
            Record.StreamBytes = 0;
            Record.Status = DownloadStatus.Downloading;
            Notify(true);
            var joined = new List<(string Name, HLS.Media Media, string File)>();
            foreach (var (name, media) in tracks)
            {
                var pieces = media.Segments.ToList();
                if (media.InitSegment != null) pieces.Insert(0, media.InitSegment);
                await Parallel.ForEachAsync(Enumerable.Range(0, pieces.Count),
                    new ParallelOptions { MaxDegreeOfParallelism = connections, CancellationToken = ct },
                    async (i, token) => await GetAsync(pieces[i], Piece(name, i), token));
                joined.Add((name, media, Join(name, pieces.Count)));
            }
            Finish(joined);
        }
        catch (Exception) when (ct.IsCancellationRequested) { /* paused or removed */ }
        catch (Exception e)
        {
            Record.Status = DownloadStatus.Failed;
            Record.Error = e.Message;
            Notify(true);
        }
    }

    async Task GetAsync(HLS.Piece piece, string file, CancellationToken ct)
    {
        if (File.Exists(file)) { Count(new FileInfo(file).Length); return; } // already downloaded before a pause
        var data = await FetchAsync(piece, ct);
        await File.WriteAllBytesAsync(file + ".tmp", data, ct);
        File.Move(file + ".tmp", file, true);
        Count(data.Length);
        await SpeedLimiter.PaceAsync(data.Length, limiter, OwnLimiter, ct);
    }

    void Count(long bytes)
    {
        lock (gate)
        {
            Record.StreamDone = (Record.StreamDone ?? 0) + 1;
            Record.StreamBytes = (Record.StreamBytes ?? 0) + bytes;
        }
        Notify();
    }

    string Join(string track, int n)
    {
        var output = Path.Combine(PartsFolder, track + ".joined");
        using var o = new FileStream(output, FileMode.Create);
        for (var i = 0; i < n; i++)
        {
            using var input = File.OpenRead(Piece(track, i));
            input.CopyTo(o);
        }
        return output;
    }

    static string Ext(string name, HLS.Media m)
    {
        if (m.IsFragmentedMp4) return name == "audio" ? ".m4a" : ".mp4";
        var e = Path.GetExtension(m.Segments[0].Url.AbsolutePath).ToLowerInvariant();
        return name == "audio" && e == ".aac" ? ".aac" : ".ts";
    }

    void Finish(List<(string Name, HLS.Media Media, string File)> joined)
    {
        var folder = FileCategories.TargetFolder(Record.Folder, "video.mp4", sortIntoCategories);
        Directory.CreateDirectory(folder);
        var baseName = Path.GetFileNameWithoutExtension(Record.FileName);
        var mp4 = FileNames.Unique(baseName + ".mp4", folder);
        string saved;
        var first = joined[0];
        if ((joined.Count > 1 || Ext(first.Name, first.Media) != ".mp4") && FFmpeg.Mux(joined.Select(j => j.File).ToList(), mp4))
            saved = mp4;
        else
        {
            saved = FileNames.Unique(baseName + Ext(first.Name, first.Media), folder);
            File.Move(first.File, saved);
            if (joined.Count > 1)
            {
                File.Move(joined[1].File, FileNames.Unique(baseName + " (sound)" + Ext(joined[1].Name, joined[1].Media), folder));
                Record.Error = "Picture and sound were saved as two files.";
            }
        }
        try { Directory.Delete(PartsFolder, true); } catch { }
        Record.SavedPath = saved;
        Record.FileName = Path.GetFileName(saved);
        Record.Size = new FileInfo(saved).Length;
        Record.Status = DownloadStatus.Finished;
        Record.Finished = DateTime.Now;
        Notify(true);
        http.Dispose();
    }
}
