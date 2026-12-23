using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Nexonic.Core;
using Nexonic.Tests;
using Xunit;

/// <summary>Problems found in the 23 December audit: videos whose pieces all lie in one file, slow lines, low speed limits
/// with many connections, and resized videos that came out as stripes.</summary>
public class AuditDecember23Tests
{
    /// <summary>A small web server: parts of files (or not), and as slow as asked.</summary>
    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly Dictionary<string, byte[]> files;
        readonly bool ranges;
        readonly int stepBytes, stepMs;
        public int Port { get; }
        public long Sent;

        public Server(Dictionary<string, byte[]> files, bool ranges = true, int stepBytes = 1 << 20, int stepMs = 0)
        {
            (this.files, this.ranges, this.stepBytes, this.stepMs) = (files, ranges, stepBytes, stepMs);
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = Task.Run(async () => { while (true) { TcpClient c; try { c = await listener.AcceptTcpClientAsync(); } catch { return; } _ = Task.Run(() => Serve(c)); } });
        }

        async Task Serve(TcpClient client)
        {
            using var _ = client;
            try
            {
                var s = client.GetStream();
                var reader = new StreamReader(s, Encoding.ASCII);
                var path = (await reader.ReadLineAsync() ?? "").Split(' ')[1];
                string? line, range = null;
                while (!string.IsNullOrEmpty(line = await reader.ReadLineAsync()))
                    if (line.StartsWith("Range: bytes=", StringComparison.OrdinalIgnoreCase)) range = line["Range: bytes=".Length..];
                var body = files[path];
                var head = $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\n";
                if (ranges && range != null)
                {
                    var p = range.Split('-');
                    int from = int.Parse(p[0]), to = p[1].Length > 0 ? Math.Min(int.Parse(p[1]), body.Length - 1) : body.Length - 1;
                    head = $"HTTP/1.1 206 Partial\r\nContent-Length: {to - from + 1}\r\nContent-Range: bytes {from}-{to}/{body.Length}\r\nETag: \"v1\"\r\n";
                    body = body[from..(to + 1)];
                }
                await s.WriteAsync(Encoding.ASCII.GetBytes(head + "Connection: close\r\n\r\n"));
                for (var i = 0; i < body.Length; i += stepBytes)
                {
                    var n = Math.Min(stepBytes, body.Length - i);
                    await s.WriteAsync(body.AsMemory(i, n));
                    Interlocked.Add(ref Sent, n);
                    if (stepMs > 0) await Task.Delay(stepMs);
                }
            }
            catch (IOException) { }
        }

        public void Dispose() => listener.Stop();
    }

    static string TempFolder() => Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nexonic-" + Guid.NewGuid().ToString("N"))).FullName;

    static async Task<DownloadRecord> Run(IDownloader t)
    {
        await t.StartAsync();
        return t.Record;
    }

    [Fact]
    public void PiecesThatArePartsOfOneFile()
    {
        var text = "#EXTM3U\n#EXT-X-MAP:URI=\"all.mp4\",BYTERANGE=\"720@0\"\n#EXTINF:4,\n#EXT-X-BYTERANGE:1000@720\nall.mp4\n" +
                   "#EXTINF:4,\n#EXT-X-BYTERANGE:500\nall.mp4\n#EXTINF:4,\n#EXT-X-BYTERANGE:70\nother.mp4\n#EXTINF:4,\nwhole.mp4\n#EXT-X-ENDLIST\n";
        var m = HLS.Parse(text, new Uri("https://e.com/v/x.m3u8")).Media!;
        Uri all = new("https://e.com/v/all.mp4"), other = new("https://e.com/v/other.mp4"), whole = new("https://e.com/v/whole.mp4");
        Assert.Equal(new HLS.Piece(all, 0, 720), m.InitSegment);
        Assert.Equal(new[] { new HLS.Piece(all, 720, 1000), new HLS.Piece(all, 1720, 500), new HLS.Piece(other, 0, 70), new HLS.Piece(whole) }, m.Segments);
        // A range that makes no sense is left out, never a crash.
        Assert.Null(HLS.Parse("#EXTM3U\n#EXT-X-BYTERANGE:-5@x\na.ts\n", all).Media!.Segments[0].Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]  // a server that ignores ranges and sends the whole file each time
    public async Task AVideoInOneFileIsSavedOnce(bool ranges)
    {
        var video = new byte[300_000];
        new Random(5).NextBytes(video);
        var list = "#EXTM3U\n#EXT-X-MAP:URI=\"all.mp4\",BYTERANGE=\"1000@0\"\n#EXTINF:4,\n#EXT-X-BYTERANGE:99000@1000\nall.mp4\n" +
                   "#EXTINF:4,\n#EXT-X-BYTERANGE:100000\nall.mp4\n#EXTINF:4,\n#EXT-X-BYTERANGE:100000\nall.mp4\n#EXT-X-ENDLIST\n";
        using var server = new Server(new() { ["/v.m3u8"] = Encoding.ASCII.GetBytes(list), ["/all.mp4"] = video }, ranges);
        var r = await Run(new StreamTransfer(new DownloadRecord { Url = $"http://127.0.0.1:{server.Port}/v.m3u8", Folder = TempFolder(), FileName = "v.mp4" }, 3, new SpeedLimiter()));
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.True(video.AsSpan().SequenceEqual(File.ReadAllBytes(r.SavedPath!)));
    }

    [Fact]
    public async Task ALowLimitHoldsWithManyConnections()
    {
        var data = new byte[400 * 1024];
        new Random(6).NextBytes(data);
        using var server = new Server(new() { ["/slow.bin"] = data }, stepBytes: 8192);
        var limit = new SpeedLimiter();
        limit.SetLimit(100 * 1024);
        var time = Stopwatch.StartNew();
        var r = await Run(new Transfer(new DownloadRecord { Url = $"http://127.0.0.1:{server.Port}/slow.bin", Folder = TempFolder(), FileName = "slow.bin" }, 16, limit,
            options: new TransferOptions(MinSegment: 4096)));
        Assert.Equal(DownloadStatus.Finished, r.Status);
        Assert.True(data.AsSpan().SequenceEqual(File.ReadAllBytes(r.SavedPath!)));
        // 400 KB at 100 KB/s, the first second's worth at once: about 3 seconds.
        Assert.InRange(time.Elapsed.TotalSeconds, 2.4, 9);
    }

    [Fact]
    public async Task SwitchingTheLimitOffEndsTheWait()
    {
        SpeedLimiter shared = new(), own = new();
        shared.SetLimit(1000);
        var time = Stopwatch.StartNew();
        var wait = SpeedLimiter.PaceAsync(100_000, shared, own, CancellationToken.None);  // 99 seconds at this limit
        await Task.Delay(200);
        Assert.False(wait.IsCompleted);
        shared.SetLimit(0);
        await wait;
        Assert.InRange(time.Elapsed.TotalSeconds, 0.2, 3);
        Assert.Equal(256 * 1024, own.Step(256 * 1024));
        shared.SetLimit(80_000);
        Assert.Equal(10_000, shared.Step(256 * 1024));
    }

    [Fact]
    public async Task APauseAfterTheEndKeepsAStreamFinished()
    {
        using var server = new Server(new() { ["/v.m3u8"] = "#EXTM3U\n#EXTINF:4,\na.ts\n#EXT-X-ENDLIST\n"u8.ToArray(), ["/a.ts"] = new byte[500] });
        var t = new StreamTransfer(new DownloadRecord { Url = $"http://127.0.0.1:{server.Port}/v.m3u8", Folder = TempFolder(), FileName = "v.mp4" }, 1, new SpeedLimiter());
        await Run(t);
        t.Pause();
        Assert.Equal(DownloadStatus.Finished, t.Record.Status);
        Assert.Single(Directory.GetFiles(t.Record.Folder));  // a failed .mp4 is not left beside the saved file
    }

    [Fact]
    public void APostNumberIsNotATooManyRequestsAnswer()
    {
        Assert.False(GalleryList.Throttled("[instagram][warning] post 31429870: no video"));
        Assert.True(GalleryList.Throttled("HttpError: '429 Too Many Requests' for 'https://…'"));
        Assert.True(GalleryList.Throttled("got 429, retrying"));
    }

    [Theory]
    [InlineData("a.ts", "mp4")]
    [InlineData("a.MPG", "mp4")]
    [InlineData("a.m4v", "mp4")]
    [InlineData("a.asf", "wmv")]
    [InlineData("a.mkv", "mkv")]
    [InlineData("a.aac", "m4a")]
    [InlineData("a.aif", "aiff")]
    [InlineData("a.mp3", "mp3")]
    public void APartOfAnyFileCanBeSaved(string input, string format)
    {
        Assert.Equal((format, "(part)"), Converter.ResultFormat(ConvertAction.Trim, input, new ConvertOptions()));
        Assert.Equal((format, "(edited)"), Converter.ResultFormat(ConvertAction.Cut, input, new ConvertOptions()));
    }

    [Theory]
    [InlineData("av1", "aac", "mov", false)]
    [InlineData("h264", "opus", "mov", false)]
    [InlineData("h264", "aac", "mov", true)]
    [InlineData("av1", "opus", "mp4", true)]
    [InlineData("mpeg2video", "mp2", "mkv", true)]
    public void StreamsAreCopiedOnlyWhereTheyFit(string video, string sound, string format, bool copied)
    {
        var info = new MediaInfo(TimeSpan.FromSeconds(5), video, sound, 1280, 720);
        var args = Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/v/a.x" }, "/v/a." + format, new ConvertOptions { Format = format }, ConverterTests.Plain, new[] { info });
        Assert.Equal(copied, args.Contains("copy"));
        Assert.Equal("+genpts", args[args.IndexOf("-fflags") + 1]);
        Assert.True(args.IndexOf("-fflags") < args.IndexOf("-i"));
    }

    [Theory]
    [InlineData("yuv420p(tv), 1280x720, 25 fps, 25 tbr, 90k tbn", "25")]
    [InlineData("yuv420p, 720x480 [SAR 8:9 DAR 4:3], 6000 kb/s, 29.97 fps, 29.97 tbr", "30000/1001")]
    [InlineData("yuv420p, 1920x1080, 23.98 fps, 23.98 tbr", "24000/1001")]
    [InlineData("yuv420p, 1920x1080, 14.5 fps", "14.5")]
    [InlineData("yuv420p, 1920x1080, 1k fps", null)]
    public void TheFrameRateIsRead(string described, string? rate) =>
        Assert.Equal(rate, Converter.ParseInfo("  Stream #0:0[0x100]: Video: h264 (High), " + described + "\n").FrameRate);

    [Fact]
    public void APartOfARecordingKeepsItsFirstSeconds()
    {
        var info = new MediaInfo(TimeSpan.FromMinutes(5), "h264", "aac", 1280, 720) { FrameRate = "25" };
        List<string> Args(string input, double start, ConvertOptions? o = null) => Converter.FfmpegArguments(ConvertAction.Trim, new[] { input }, "/v/o.mkv",
            new ConvertOptions { Start = TimeSpan.FromSeconds(start), End = TimeSpan.FromSeconds(60), Subtitles = o?.Subtitles }, ConverterTests.Plain, new[] { info },
            o == null ? null : new[] { new SubtitleCue(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hi") });
        string After(List<string> a, string key) => a[a.IndexOf(key) + 1];

        var ts = Args("/v/a.ts", 30);
        Assert.Equal("18", After(ts, "-ss"));
        Assert.Equal("60", After(ts, "-to"));
        Assert.Equal("trim=start=12:end=42,setpts=PTS-12/TB,fps=25", After(ts, "-vf"));
        Assert.Equal("atrim=start=12:end=42,asetpts=PTS-12/TB", After(ts, "-af"));
        Assert.DoesNotContain("-ss", Args("/v/a.mpg", 5));  // decoded from the start
        Assert.Equal("30", After(Args("/v/a.mp4", 30), "-ss"));  // files with an index: straight there
        Assert.DoesNotContain("-vf", Args("/v/a.mp4", 30));
        // Subtitles kept beside the picture start with the part too.
        var subs = Args("/v/a.mp4", 30, new ConvertOptions { Subtitles = "/v/s.srt" });
        Assert.Equal(new[] { "-ss", "30", "-to", "60", "-i" }, subs.GetRange(subs.LastIndexOf("-i") - 4, 5));
    }
}
