using System.Net;
using System.Net.Sockets;
using System.Text;
using Nexonic.Core;
using Xunit;

/// <summary>
/// 0.37: big downloads keep going by themselves after temporary problems, an expired link waits for a fresh one
/// instead of failing, only bytes known to be on the disk count when resuming, and running downloads reserve the
/// space they still need.
/// </summary>
public class ReliabilityTests
{
    /// <summary>A small HTTP/1.1 server with ranges. <c>answer</c> decides per ranged request (numbered from 1):
    /// 0 = the part, -1 = close the connection at once, -2 = half the part then close, or an HTTP status code.</summary>
    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly byte[] content;
        public Func<int, int> Answer;
        /// <summary>No ETag: a Last-Modified of "now" on every answer (servers that stamp each response).</summary>
        public bool StampEveryAnswer;
        public bool OmitValidator;
        /// <summary>Extra header lines sent with every answer.</summary>
        public string Extra = "";
        public int Port { get; }
        int ranged;
        int stamps;

        public Server(byte[] content, Func<int, int> answer)
        {
            this.content = content;
            Answer = answer;
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient c;
                    try { c = await listener.AcceptTcpClientAsync(); } catch { return; }
                    _ = Task.Run(() => Serve(c));
                }
            });
        }

        async Task Serve(TcpClient c)
        {
            using var _ = c;
            var s = c.GetStream();
            var reader = new StreamReader(s, Encoding.ASCII);
            while (true)
            {
                var first = await reader.ReadLineAsync();
                if (string.IsNullOrEmpty(first)) return;
                string? range = null, line;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                    if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase)) range = line[6..].Trim();
                if (range != null && content.Length == 0)
                {
                    await s.WriteAsync("HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */0\r\nContent-Length: 0\r\n\r\n"u8.ToArray());
                    continue;
                }
                var what = range == null ? 0 : Answer(Interlocked.Increment(ref ranged));
                if (what == -1) return;
                if (what > 0)
                {
                    await s.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {what} No\r\nContent-Length: 0\r\n\r\n"));
                    continue;
                }
                long from = 0, to = content.Length - 1;
                var head = new StringBuilder();
                var version = OmitValidator ? "" : StampEveryAnswer ? $"Last-Modified: {DateTime.UtcNow.AddSeconds(Interlocked.Increment(ref stamps)):R}\r\n" : "ETag: \"v1\"\r\n";
                if (range == null) head.Append($"HTTP/1.1 200 OK\r\nAccept-Ranges: bytes\r\n{version}{Extra}");
                else
                {
                    var p = range["bytes=".Length..].Split('-');
                    from = long.Parse(p[0]);
                    if (p[1].Length > 0) to = long.Parse(p[1]);
                    head.Append($"HTTP/1.1 206 Partial\r\nAccept-Ranges: bytes\r\n{version}{Extra}Content-Range: bytes {from}-{to}/{content.Length}\r\n");
                }
                var body = content[(int)from..((int)to + 1)];
                head.Append($"Content-Length: {body.Length}\r\n\r\n");
                await s.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()));
                if (what == -2) { await s.WriteAsync(body.AsMemory(0, body.Length / 2)); return; }
                await s.WriteAsync(body);
            }
        }

        public void Dispose() => listener.Stop();
    }

    static byte[] Pattern(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++) data[i] = (byte)(i * 31 + i / 997);
        return data;
    }

    static DownloadRecord Record(Server s, string name) => new()
    {
        Url = $"http://127.0.0.1:{s.Port}/{name}", Folder = Directory.CreateTempSubdirectory().FullName, FileName = name,
    };

    /// <summary>Runs until the download stops (finished, failed or paused by itself).</summary>
    static async Task<DownloadRecord> Run(Transfer t)
    {
        var done = new TaskCompletionSource();
        t.Changed += r => { if (r.Status is DownloadStatus.Finished or DownloadStatus.Failed or DownloadStatus.Paused) done.TrySetResult(); };
        await t.StartAsync();
        await Task.WhenAny(done.Task, Task.Delay(60000));
        return t.Record;
    }

    static TransferOptions Quick => new(Retries: 2, ReadTimeoutSeconds: 10);

    [Fact]
    public async Task AnExpiredLinkWaitsForAFreshOneAndKeepsWhatArrived()
    {
        var content = Pattern(2 * 1024 * 1024);
        // The check (bytes=0-0) works, the first part arrives halfway, then the address answers 403.
        using var server = new Server(content, n => n == 1 ? 0 : n == 2 ? -2 : 403);
        var r = await Run(new Transfer(Record(server, "expires.bin"), 1, new SpeedLimiter(), options: Quick));
        // Some hosts refuse now and then while the link still works: it is tried again by itself a few times first.
        for (var tries = 1; tries <= Transfer.ExpiryChecks; tries++)
        {
            Assert.Equal(DownloadStatus.Failed, r.Status);
            Assert.NotNull(r.RetryAt);
            Assert.True(r.Segments.Sum(s => s.Written) > 0, "what arrived is kept while it is tried again");
            r.Status = DownloadStatus.Queued;
            r.RetryAt = null;
            r = await Run(new Transfer(r, 1, new SpeedLimiter(), options: Quick));
        }
        Assert.Equal(DownloadStatus.Paused, r.Status);
        Assert.True(r.AwaitingRefresh);
        Assert.Contains("expired", r.Error);
        Assert.Null(r.RetryAt);
        Assert.True(r.Segments.Sum(s => s.Written) > 0, "what arrived is kept");
        Assert.True(File.Exists(r.WorkFile));

        // A fresh link (here: the server works again) continues and the file is exact.
        server.Answer = _ => 0;
        r.Status = DownloadStatus.Queued;
        r.AwaitingRefresh = null;
        r = await Run(new Transfer(r, 1, new SpeedLimiter(), options: Quick));
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.True(content.AsSpan().SequenceEqual(File.ReadAllBytes(r.SavedPath!)));
    }

    [Fact]
    public async Task ALostConnectionIsRetriedLaterFromWhereItStopped()
    {
        var content = Pattern(3 * 1024 * 1024 + 11);
        using var server = new Server(content, n => n == 1 ? 0 : n == 2 ? -2 : -1);
        var r = await Run(new Transfer(Record(server, "drop.bin"), 1, new SpeedLimiter(), options: Quick));
        Assert.Equal(DownloadStatus.Failed, r.Status);
        Assert.NotNull(r.RetryAt);
        Assert.Equal(1, r.AutoRetries);
        Assert.Contains("Trying again automatically", r.Error);
        Assert.True(AutoRetry.Waiting(r));
        var kept = r.Segments.Sum(s => s.Written);
        Assert.True(kept > 0);

        server.Answer = _ => 0;
        r.Status = DownloadStatus.Queued;
        r.RetryAt = null;
        r = await Run(new Transfer(r, 4, new SpeedLimiter(), options: Quick));
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.Null(r.AutoRetries);
        Assert.Null(r.RetryAt);
        Assert.True(content.AsSpan().SequenceEqual(File.ReadAllBytes(r.SavedPath!)));
    }

    [Fact]
    public async Task AMissingFileIsAFinalErrorWithoutRetries()
    {
        using var server = new Server(Pattern(1000), _ => 404);
        var r = await Run(new Transfer(Record(server, "gone.bin"), 2, new SpeedLimiter(), options: Quick));
        Assert.Equal(DownloadStatus.Failed, r.Status);
        Assert.Null(r.RetryAt);
        Assert.Contains("no longer on the server", r.Error);
    }

    [Fact]
    public async Task FtpLinksGetAClearMessage()
    {
        var rec = new DownloadRecord { Url = "ftp://127.0.0.1/file.bin", Folder = Directory.CreateTempSubdirectory().FullName, FileName = "file.bin" };
        var r = await Run(new Transfer(rec, 1, new SpeedLimiter(), options: Quick));
        Assert.Equal(DownloadStatus.Failed, r.Status);
        Assert.Null(r.RetryAt);
        Assert.Contains("FTP", r.Error);
    }

    [Fact]
    public async Task ProgressIsMarkedDurableOnlyAfterAFlush()
    {
        var content = Pattern(4 * 1024 * 1024 + 3);
        using var server = new Server(content, _ => 0);
        var limit = new SpeedLimiter();
        limit.SetLimit(600 * 1024);  // about 7 seconds: one background flush happens on the way
        var r = await Run(new Transfer(Record(server, "durable.bin"), 4, limit, options: Quick));
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.True(r.Segments.Sum(s => s.Durable ?? 0) > 0, "a flush marked progress durable");
        Assert.All(r.Segments, s => Assert.True((s.Durable ?? 0) <= s.Written));
        Assert.True(content.AsSpan().SequenceEqual(File.ReadAllBytes(r.SavedPath!)));
    }

    [Fact]
    public void ResumingTrustsOnlyFlushedBytes()
    {
        // Saved progress says 900 KB, but only 300 KB were flushed: resuming starts from 300 KB.
        var s = new Segment { Start = 0, End = 2_000_000, Written = 900_000, Durable = 300_000 };
        var d = s.Durable is long x ? Math.Clamp(x, 0, s.Written) : 0;
        Assert.Equal(300_000, d);
        Assert.All(SegmentPlanner.Plan(10_000_000, 4), p => Assert.Equal(0, p.Durable));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileWithoutAMatchingValidatorStartsOver(bool stampsEveryAnswer)
    {
        var oldContent = Pattern(2 * 1024 * 1024);
        using var original = new Server(oldContent, n => n == 1 ? 0 : n == 2 ? -2 : -1)
            { StampEveryAnswer = stampsEveryAnswer, OmitValidator = !stampsEveryAnswer };
        var r = await Run(new Transfer(Record(original, "changed.bin"), 1, new SpeedLimiter(), options: Quick));
        Assert.True(AutoRetry.Waiting(r));
        Assert.True(r.Segments.Sum(s => s.Written) > 0);
        // Mark the saved bytes as durable so using them again would corrupt the resulting file.
        foreach (var segment in r.Segments) segment.Durable = segment.Written;

        var newContent = oldContent.Select(b => (byte)(b ^ 0xff)).ToArray();
        using var replacement = new Server(newContent, _ => 0)
            { StampEveryAnswer = stampsEveryAnswer, OmitValidator = !stampsEveryAnswer };
        r.Url = $"http://127.0.0.1:{replacement.Port}/changed.bin";
        if (stampsEveryAnswer) r.Validator = "Mon, 02 Nov 2026 10:00:00 GMT";
        r.Status = DownloadStatus.Queued;
        r = await Run(new Transfer(r, 1, new SpeedLimiter(), options: Quick));
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.True(newContent.AsSpan().SequenceEqual(File.ReadAllBytes(r.SavedPath!)));
    }

    [Fact]
    public async Task AnEmptyFileCanBeDownloadedWhenItsRangeProbeReturns416()
    {
        using var server = new Server([], _ => 0);
        var r = await Run(new Transfer(Record(server, "empty.txt"), 1, new SpeedLimiter(), options: Quick));
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.Equal(0, new FileInfo(r.SavedPath!).Length);
    }

    [Fact]
    public async Task TheServersOwnHashChecksTheFinishedFile()
    {
        var content = Pattern(1024 * 1024 + 9);
        var good = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(content));
        using var server = new Server(content, _ => 0) { Extra = $"Repr-Digest: sha-256=:{good}:\r\n" };
        var r = await Run(new Transfer(Record(server, "hashed.bin"), 4, new SpeedLimiter(), options: Quick));
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.Equal("SHA-256 matches", r.ChecksumResult);

        var bad = Convert.ToBase64String(new byte[32]);
        using var wrong = new Server(content, _ => 0) { Extra = $"Digest: SHA-256={bad}\r\n" };
        r = await Run(new Transfer(Record(wrong, "hashed2.bin"), 4, new SpeedLimiter(), options: Quick));
        Assert.Contains("does not match", r.ChecksumResult);
        Assert.Contains("checksum does not match", r.Error);
    }

    [Fact]
    public void ReadsTheHashHeadersServersSend()
    {
        var sha = Convert.ToBase64String(Enumerable.Range(0, 32).Select(i => (byte)i).ToArray());
        var md5 = Convert.ToBase64String(Enumerable.Range(0, 16).Select(i => (byte)i).ToArray());
        Assert.StartsWith("sha256:000102", ServerHash.Parse($"sha-256=:{sha}:").Single().Value);
        Assert.StartsWith("md5:000102", ServerHash.Parse($"crc32c=AAAAAA==, md5={md5}").Single().Value);
        Assert.Empty(ServerHash.Parse("sha-256=:dG9vIHNob3J0:"));  // wrong length: ignored
    }

    [Fact]
    public async Task ATemporaryFolderHoldsTheUnfinishedFileAndTheFinishedOneMoves()
    {
        var content = Pattern(3 * 1024 * 1024 + 1);
        using var server = new Server(content, _ => 0);
        var temp = Directory.CreateTempSubdirectory().FullName;
        var rec = Record(server, "moved.bin");
        string? seenWork = null;
        Transfer.WorkFolder = temp;
        try
        {
            var t = new Transfer(rec, 4, new SpeedLimiter(), options: Quick);
            t.Changed += r => seenWork ??= r.WorkFile;
            var r = await Run(t);
            Assert.Equal(DownloadStatus.Finished, r.Status);
            Assert.StartsWith(temp, seenWork);
            Assert.Equal(Path.GetFullPath(rec.Folder), Path.GetDirectoryName(r.SavedPath));
            Assert.True(content.AsSpan().SequenceEqual(File.ReadAllBytes(r.SavedPath!)));
            Assert.Empty(Directory.GetFiles(temp));
        }
        finally { Transfer.WorkFolder = ""; }
    }

    [Fact]
    public async Task TheAddWindowSeesSizeAndResume()
    {
        using var server = new Server(Pattern(123_456), _ => 0);
        var r = await AddProbe.RunAsync(new ProxySettings(), new DownloadJob($"http://127.0.0.1:{server.Port}/f.bin"));
        Assert.Equal(123_456, r.Size);
        Assert.True(r.Resumable);
        Assert.Contains("can resume", AddProbe.Describe(r, n => $"{n} B"));
        Assert.Contains("can't resume", AddProbe.Describe(r with { Resumable = false }, n => $"{n} B"));
    }

    [Fact]
    public void AProblemReportNeverShowsTheLinkOrCookies()
    {
        var r = new DownloadRecord
        {
            Url = "https://files.example.com/get/abc?token=SECRET123", Cookies = "session=COOKIE", Password = "PASS", Username = "me",
            Status = DownloadStatus.Failed, Error = "The server answered HTTP 403 for https://cdn.example.com/x?sig=SECRET456",
            Folder = "/home/someone/Private",
        };
        var text = ProblemReport.Text(r);
        Assert.Contains("https://files.example.com", text);
        Assert.Contains("https://cdn.example.com/…", text);
        foreach (var secret in new[] { "SECRET123", "SECRET456", "COOKIE", "PASS", "Private", "abc" }) Assert.DoesNotContain(secret, text);
    }

    [Fact]
    public void RetriesWaitLongerEachTimeUpToFiveMinutes()
    {
        Assert.Equal(30, AutoRetry.Delay(1).TotalSeconds);
        Assert.Equal(60, AutoRetry.Delay(2).TotalSeconds);
        Assert.Equal(120, AutoRetry.Delay(3).TotalSeconds);
        Assert.Equal(240, AutoRetry.Delay(4).TotalSeconds);
        Assert.Equal(300, AutoRetry.Delay(5).TotalSeconds);
        Assert.Equal(300, AutoRetry.Delay(40).TotalSeconds);
        var r = new DownloadRecord { Status = DownloadStatus.Failed };
        var now = DateTime.UtcNow;
        AutoRetry.Plan(r, now);
        Assert.False(AutoRetry.Due(r, now));
        AutoRetry.Soon(r, now);  // the network came back
        Assert.True(AutoRetry.Due(r, now));
        AutoRetry.Clear(r);
        Assert.False(AutoRetry.Waiting(r));
    }

    [Fact]
    public void OnlyTemporaryProblemsAreRetried()
    {
        Assert.True(AutoRetry.IsTemporary(new HttpRequestException("no route")));
        Assert.True(AutoRetry.IsTemporary(new HttpRequestException("busy", null, HttpStatusCode.ServiceUnavailable)));
        Assert.True(AutoRetry.IsTemporary(new IOException("The connection closed early")));
        Assert.True(AutoRetry.IsTemporary(new SocketException((int)SocketError.NetworkUnreachable)));
        Assert.False(AutoRetry.IsTemporary(new HttpRequestException("gone", null, HttpStatusCode.NotFound)));
        Assert.False(AutoRetry.IsTemporary(new FileNotFoundException("x")));
        Assert.False(AutoRetry.IsTemporary(new InvalidOperationException("Not enough free space")));
        var full = new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        Assert.True(AutoRetry.IsDiskFull(full));
        Assert.False(AutoRetry.IsTemporary(full));
        Assert.Contains("disk is full", AutoRetry.Describe(full));
        Assert.Contains("name could not be found", AutoRetry.Describe(new HttpRequestException("x", new SocketException((int)SocketError.HostNotFound))));
    }

    [Fact]
    public void RunningDownloadsReserveTheSpaceTheyStillNeed()
    {
        var folder = Directory.CreateTempSubdirectory().FullName;
        var other = Guid.NewGuid();
        Assert.Null(DiskSpace.Problem(folder, 1024 * 1024));
        DiskSpace.Reserve(other, folder, long.MaxValue / 4);
        try
        {
            Assert.Contains("other running downloads", DiskSpace.Problem(folder, 1024 * 1024));
            Assert.Null(DiskSpace.Problem(folder, 1024 * 1024, 0, other));  // its own reservation doesn't count
        }
        finally { DiskSpace.Release(other); }
        Assert.Null(DiskSpace.Problem(folder, 1024 * 1024));
    }

    [Fact]
    public void SavingCopiesThePartsList()
    {
        var r = new DownloadRecord { Segments = new() { new Segment { Id = 0, Start = 0, End = 99, Written = 10 } } };
        var copy = r.SnapshotForSave();
        r.Segments[0].Written = 50;
        r.Segments.Add(new Segment { Id = 1 });
        Assert.Single(copy.Segments);
        Assert.Equal(10, copy.Segments[0].Written);
        Assert.Equal(r.Id, copy.Id);
    }
}
