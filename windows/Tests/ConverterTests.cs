using System.Diagnostics;
using System.Text;
using Nexonic.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Nexonic.Tests;

public sealed class ConverterTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "nexonic-convert-" + Guid.NewGuid().ToString("N"));

    public ConverterTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { }
    }

    internal static readonly Converter.Encoders Plain = Converter.Encoders.Parse(" V....D mpeg4   MPEG-4 part 2\n A....D aac   AAC\n");

    internal static MediaInfo Video(string v = "h264", string? a = "aac", int w = 1920, int h = 1080) => new(TimeSpan.FromSeconds(60), v, a, w, h);

    // ---- what a file is and what it can become ----

    [Theory]
    [InlineData("clip.MP4", ConvertKind.Video)]
    [InlineData("song.flac", ConvertKind.Audio)]
    [InlineData("photo.JPEG", ConvertKind.Image)]
    [InlineData("book.pdf", ConvertKind.Pdf)]
    [InlineData("setup.exe", ConvertKind.Other)]
    [InlineData("noextension", ConvertKind.Other)]
    public void FilesAreSortedByWhatTheyAre(string name, ConvertKind kind) => Assert.Equal(kind, Converter.KindOf(name));

    [Fact]
    public void TargetsLeaveOutTheFilesOwnFormat()
    {
        var mp3 = Converter.TargetsFor("a.mp3").Select(t => t.Format).ToList();
        Assert.DoesNotContain("mp3", mp3);
        Assert.Contains("flac", mp3);
        Assert.DoesNotContain("mp4", mp3);

        var jpeg = Converter.TargetsFor("a.jpeg").Select(t => t.Format).ToList();
        Assert.DoesNotContain("jpg", jpeg);
        Assert.Contains("png", jpeg);
        Assert.Contains("pdf", jpeg);

        var video = Converter.TargetsFor("a.mkv").Select(t => t.Format).ToList();
        Assert.DoesNotContain("mkv", video);
        Assert.Contains("mp4", video);
        Assert.Contains("mp3", video);
        Assert.Contains("gif", video);

        Assert.Equal(new[] { "txt", "docx", "xlsx" }, Converter.TargetsFor("a.pdf").Select(t => t.Format).ToArray());
        Assert.Equal(new[] { "pdf" }, Converter.TargetsFor("report.docx").Select(t => t.Format).ToArray());
        Assert.Contains("mp4-hevc", video);
        Assert.Contains("avi", video);
        Assert.Contains("m4r", mp3);
        Assert.Empty(Converter.TargetsFor("a.zip"));
    }

    // ---- names ----

    [Fact]
    public void ResultsNeverReplaceAFile()
    {
        var input = Path.Combine(dir, "song.mp3");
        File.WriteAllText(input, "x");
        Assert.Equal(Path.Combine(dir, "song.wav"), Converter.OutputPath(input, "wav"));
        File.WriteAllText(Path.Combine(dir, "song.wav"), "x");
        File.WriteAllText(Path.Combine(dir, "song (2).wav"), "x");
        Assert.Equal(Path.Combine(dir, "song (3).wav"), Converter.OutputPath(input, ".wav"));
        // The same format as the original never gets the original's name.
        Assert.Equal(Path.Combine(dir, "song (2).mp3"), Converter.OutputPath(input, "mp3"));
        Assert.Equal(Path.Combine(dir, "song (small).mp3"), Converter.OutputPath(input, "mp3", null, "(small)"));
        var other = Path.Combine(dir, "out");
        Assert.Equal(Path.Combine(other, "song.mp3"), Converter.OutputPath(input, "mp3", other));
    }

    [Fact]
    public void EachActionNamesItsResult()
    {
        var o = new ConvertOptions { Format = "JPEG" };
        Assert.Equal(("jpg", (string?)null), Converter.ResultFormat(ConvertAction.Convert, "a.png", o));
        Assert.Equal(("mkv", "(small)"), Converter.ResultFormat(ConvertAction.Compress, "a.mkv", o));
        Assert.Equal(("mp4", "(small)"), Converter.ResultFormat(ConvertAction.Compress, "a.mpg", o));
        Assert.Equal(("mp3", "(small)"), Converter.ResultFormat(ConvertAction.Compress, "a.wav", o));
        Assert.Equal(("jpg", "(small)"), Converter.ResultFormat(ConvertAction.Compress, "a.png", o));
        Assert.Equal(("mp4", "(part)"), Converter.ResultFormat(ConvertAction.Trim, "a.mp4", new ConvertOptions()));
        Assert.Equal(("mp3", "(joined)"), Converter.ResultFormat(ConvertAction.Join, "a.wav", new ConvertOptions()));
        Assert.Equal(("pdf", "(merged)"), Converter.ResultFormat(ConvertAction.PdfMerge, "a.pdf", o));
        Assert.Throws<ConvertException>(() => Converter.ResultFormat(ConvertAction.Compress, "a.zip", o));
    }

    // ---- ffmpeg's output ----

    [Fact]
    public void ProgressLinesAreRead()
    {
        Assert.Equal(TimeSpan.FromSeconds(12.5), Converter.ParseProgress("out_time_us=12500000"));
        Assert.Equal(TimeSpan.FromSeconds(3), Converter.ParseProgress("out_time_ms=3000000"));
        Assert.Null(Converter.ParseProgress("out_time=00:00:03.000000"));
        Assert.Null(Converter.ParseProgress("out_time_us=N/A"));
        Assert.Null(Converter.ParseProgress("frame=10"));
    }

    [Fact]
    public void FileDetailsAreRead()
    {
        const string text = """
            Input #0, mov,mp4,m4a,3gp,3g2,mj2, from 'file:/x/clip.mp4':
              Duration: 00:01:02.50, start: 0.000000, bitrate: 1200 kb/s
              Stream #0:0[0x1](und): Video: h264 (High) (avc1 / 0x31637661), yuv420p(tv, bt709), 1280x720 [SAR 1:1 DAR 16:9], 1000 kb/s, 30 fps
              Stream #0:1[0x2](und): Audio: aac (LC) (mp4a / 0x6134706D), 44100 Hz, stereo, fltp, 128 kb/s
            """;
        var info = Converter.ParseInfo(text);
        Assert.Equal(TimeSpan.FromSeconds(62.5), info.Duration);
        Assert.Equal("h264", info.VideoCodec);
        Assert.Equal("aac", info.AudioCodec);
        Assert.Equal(1280, info.Width);
        Assert.Equal(720, info.Height);

        var sound = Converter.ParseInfo("  Duration: 00:00:05.00, bitrate: 1411 kb/s\n  Stream #0:0: Audio: pcm_s16le ([1][0][0][0] / 0x0001), 44100 Hz, 2 channels, s16, 1411 kb/s\n");
        Assert.False(sound.HasVideo);
        Assert.Equal("pcm_s16le", sound.AudioCodec);
        Assert.Null(Converter.ParseInfo("not a media file").Duration);
    }

    [Fact]
    public void TheBestVideoEncoderIsChosen()
    {
        Assert.Equal("mpeg4", Plain.MainVideo);
        var windows = Converter.Encoders.Parse(" V....D mpeg4   MPEG-4\n V....D h264_mf   H264 via MediaFoundation\n");
        Assert.Equal("h264_mf", windows.MainVideo);
        Assert.True(windows.Has("H264_MF"));
        Assert.False(windows.Has("libx264"));
        Assert.Equal("mpeg4", windows.Without("h264_mf").MainVideo);
        var mac = Converter.Encoders.Parse("Encoders:\n ------\n V....D h264_videotoolbox   VideoToolbox H.264 Encoder\n");
        Assert.Equal("h264_videotoolbox", mac.MainVideo);
    }

    // ---- ffmpeg commands ----

    [Theory]
    [InlineData("-rf.mp4")]
    [InlineData("my \"best\" clip.mp4")]
    [InlineData("frame %d.mp4")]
    [InlineData("a|b; rm -rf.mp4")]
    [InlineData("http:evil.mp4")]
    public void OddNamesStayOneLocalFileArgument(string name)
    {
        var input = Path.Combine(dir, name);
        var output = Path.Combine(dir, "out.mkv");
        var a = Converter.FfmpegArguments(ConvertAction.Convert, new[] { input }, output, new ConvertOptions(), Plain, new[] { Video() });
        Assert.Contains("file:" + Path.GetFullPath(input), a);
        Assert.Equal("file:" + Path.GetFullPath(output), a[^1]);
        Assert.DoesNotContain(a, x => x == name || x == input);
        Assert.True(a.Count(x => x.StartsWith("file:")) == 2);
    }

    [Fact]
    public void PictureNamesWithPercentAreNotASeries()
    {
        var a = Converter.FfmpegArguments(ConvertAction.Convert, new[] { Path.Combine(dir, "100% done.png") }, Path.Combine(dir, "o.jpg"),
            new ConvertOptions(), Plain, Array.Empty<MediaInfo>());
        var i = a.IndexOf("-pattern_type");
        Assert.True(i > 0);
        Assert.Equal("none", a[i + 1]);
        Assert.True(i < a.IndexOf("-i"));
        Assert.Contains("mjpeg", a);
        Assert.Contains("-update", a);
    }

    [Fact]
    public void CommandsNeverOverwriteAndReportProgress()
    {
        var a = Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/v/a.mp4" }, "/v/a.mp3", new ConvertOptions(), Plain, new[] { Video() });
        Assert.Equal(new[] { "-hide_banner", "-nostdin", "-n" }, a.Take(3).ToArray());
        Assert.DoesNotContain("-y", a);
        Assert.Equal("pipe:1", a[a.IndexOf("-progress") + 1]);
        Assert.Contains("-vn", a);
        Assert.Contains("libmp3lame", a);
    }

    [Fact]
    public void StreamsThatFitAreCopied()
    {
        var copy = Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/v/a.mkv" }, "/v/a.mp4", new ConvertOptions(), Plain, new[] { Video() });
        Assert.Equal("copy", copy[copy.IndexOf("-c") + 1]);
        Assert.Contains("+faststart", copy);

        // VP9 does not go into MP4 here: re-encoded with the best encoder there is.
        var encode = Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/v/a.webm" }, "/v/a.mp4", new ConvertOptions(), Plain,
            new[] { Video("vp9", "opus") });
        Assert.DoesNotContain("copy", encode);
        Assert.Equal("mpeg4", encode[encode.IndexOf("-c:v") + 1]);
        Assert.Equal("aac", encode[encode.IndexOf("-c:a") + 1]);

        var webm = Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/v/a.mp4" }, "/v/a.webm", new ConvertOptions(), Plain, new[] { Video() });
        Assert.Equal("libvpx-vp9", webm[webm.IndexOf("-c:v") + 1]);
        Assert.Equal("opus", webm[webm.IndexOf("-c:a") + 1]);

        // A smaller size means re-encoding, never copying.
        var resized = Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/v/a.mkv" }, "/v/a.mp4", new ConvertOptions { MaxWidth = 640 }, Plain, new[] { Video() });
        Assert.DoesNotContain("copy", resized);
        Assert.Contains(resized, x => x.Contains("scale='min(640,iw)'"));
    }

    [Fact]
    public void CompressTrimAndGifCommands()
    {
        var small = Converter.FfmpegArguments(ConvertAction.Compress, new[] { "/v/a.mp4" }, "/v/a (small).mp4", new ConvertOptions(), Plain, new[] { Video() });
        Assert.Contains(small, x => x.Contains("min(1280,iw)"));
        Assert.Equal("7", small[small.IndexOf("-q:v") + 1]);
        Assert.Equal("96k", small[small.IndexOf("-b:a") + 1]);

        var part = Converter.FfmpegArguments(ConvertAction.Trim, new[] { "/v/a.mp4" }, "/v/a (part).mp4",
            new ConvertOptions { Start = TimeSpan.FromSeconds(1.5), End = TimeSpan.FromSeconds(10) }, Plain, new[] { Video() });
        Assert.Equal("1.5", part[part.IndexOf("-ss") + 1]);
        Assert.Equal("10", part[part.IndexOf("-to") + 1]);
        Assert.True(part.IndexOf("-ss") < part.IndexOf("-i"));
        Assert.DoesNotContain("copy", part);

        var gif = Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/v/a.mp4" }, "/v/a.gif", new ConvertOptions { Rotate = 90 }, Plain, new[] { Video() });
        var vf = gif[gif.IndexOf("-vf") + 1];
        Assert.StartsWith("fps=12,scale='min(480,iw)'", vf);
        Assert.Contains("transpose=1", vf, StringComparison.Ordinal);
        Assert.Contains("paletteuse", vf, StringComparison.Ordinal);
        Assert.Contains("-an", gif);
    }

    [Fact]
    public void JoiningSizesEveryPartLikeTheFirst()
    {
        var a = Converter.FfmpegArguments(ConvertAction.Join, new[] { "/v/a.mp4", "/v/b.mov" }, "/v/a (joined).mp4", new ConvertOptions(), Plain,
            new[] { Video(w: 1281, h: 721), Video("hevc", "aac", 640, 480) });
        Assert.Equal(2, a.Count(x => x == "-i"));
        var graph = a[a.IndexOf("-filter_complex") + 1];
        Assert.Contains("[1:v:0]scale=1280:720", graph, StringComparison.Ordinal);
        Assert.Contains("concat=n=2:v=1:a=1[v][a]", graph, StringComparison.Ordinal);

        var sounds = Converter.FfmpegArguments(ConvertAction.Join, new[] { "/s/a.wav", "/s/b.mp3" }, "/s/a (joined).mp3", new ConvertOptions(), Plain,
            new[] { new MediaInfo(TimeSpan.FromSeconds(3), null, "pcm_s16le", 0, 0), new MediaInfo(TimeSpan.FromSeconds(4), null, "mp3", 0, 0) });
        Assert.Contains("concat=n=2:v=0:a=1[a]", sounds[sounds.IndexOf("-filter_complex") + 1], StringComparison.Ordinal);
        Assert.Throws<ConvertException>(() => Converter.FfmpegArguments(ConvertAction.Join, new[] { "/v/a.mp4" }, "/v/o.mp4", new ConvertOptions(), Plain, new[] { Video() }));
        Assert.Equal(TimeSpan.FromSeconds(7), Converter.ResultLength(ConvertAction.Join, new ConvertOptions(),
            new[] { new MediaInfo(TimeSpan.FromSeconds(3), null, "a", 0, 0), new MediaInfo(TimeSpan.FromSeconds(4), null, "a", 0, 0) }));
    }

    [Fact]
    public void SoundFromAFileWithoutSoundIsRefused()
    {
        Assert.Throws<ConvertException>(() => Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/v/a.mp4" }, "/v/a.mp3",
            new ConvertOptions(), Plain, new[] { Video(a: null) }));
        Assert.Equal(TimeSpan.FromSeconds(8), Converter.ResultLength(ConvertAction.Trim,
            new ConvertOptions { Start = TimeSpan.FromSeconds(2), End = TimeSpan.FromSeconds(10) }, new[] { Video() }));
    }

    // ---- real conversions (with ffmpeg when it is there; NEXONIC_TEST_FFMPEG picks one) ----

    static string? Ffmpeg
    {
        get
        {
            var chosen = Environment.GetEnvironmentVariable("NEXONIC_TEST_FFMPEG");
            return !string.IsNullOrEmpty(chosen) && File.Exists(chosen) ? chosen : FFmpeg.Path;
        }
    }

    /// <summary>A 16-bit stereo WAV of a tone.</summary>
    static void WriteWav(string path, double seconds)
    {
        const int rate = 44100;
        var samples = (int)(rate * seconds);
        using var w = new BinaryWriter(File.Create(path));
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + samples * 4); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(samples * 4);
        for (var i = 0; i < samples; i++)
        {
            var s = (short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8000);
            w.Write(s); w.Write(s);
        }
    }

    /// <summary>A 24-bit BMP picture with a colour gradient.</summary>
    static void WriteBmp(string path, int width, int height)
    {
        var row = (width * 3 + 3) / 4 * 4;
        using var w = new BinaryWriter(File.Create(path));
        w.Write((byte)'B'); w.Write((byte)'M'); w.Write(54 + row * height); w.Write(0); w.Write(54);
        w.Write(40); w.Write(width); w.Write(height); w.Write((short)1); w.Write((short)24); w.Write(0); w.Write(row * height);
        w.Write(2835); w.Write(2835); w.Write(0); w.Write(0);
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++) { w.Write((byte)(x * 255 / width)); w.Write((byte)(y * 255 / height)); w.Write((byte)128); }
            for (var p = width * 3; p < row; p++) w.Write((byte)0);
        }
    }

    static void Run(string ffmpeg, params string[] args)
    {
        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0) throw new InvalidOperationException(err.Result);
    }

    [Fact]
    public async Task SoundsAreConvertedWithProgress()
    {
        if (Ffmpeg is not { } ffmpeg) return;
        var wav = Path.Combine(dir, "tone 100% -x.wav");
        WriteWav(wav, 3);
        foreach (var format in new[] { "mp3", "m4a", "flac", "ogg", "opus" })
        {
            var seen = new List<double>();
            var result = await Converter.ConvertAsync(ConvertAction.Convert, new[] { wav }, new ConvertOptions { Format = format }, ffmpeg, seen.Add);
            Assert.Equal(Path.Combine(dir, $"tone 100% -x.{format}"), result);
            Assert.True(new FileInfo(result).Length > 1000, format);
            Assert.Equal(1.0, seen[^1], 3);
            var info = await Converter.ProbeAsync(ffmpeg, result);
            Assert.InRange(info.Duration!.Value.TotalSeconds, 2.8, 3.2);
        }
        Assert.Empty(Directory.GetFiles(dir, ".*converting*"));
    }

    [Fact]
    public async Task PicturesAndVideosAreConverted()
    {
        if (Ffmpeg is not { } ffmpeg) return;
        var bmp = Path.Combine(dir, "photo.bmp");
        WriteBmp(bmp, 320, 200);
        foreach (var format in new[] { "jpg", "png", "webp", "ico", "gif" })
        {
            var result = await Converter.ConvertAsync(ConvertAction.Convert, new[] { bmp }, new ConvertOptions { Format = format, Rotate = 90 }, ffmpeg);
            Assert.True(File.Exists(result), format);
            var info = await Converter.ProbeAsync(ffmpeg, result);
            Assert.True(info.HasVideo, format);
            if (format != "ico") Assert.Equal((200, 320), (info.Width, info.Height));
        }

        // A short video with sound, made from the picture and a tone.
        var wav = Path.Combine(dir, "tone.wav");
        WriteWav(wav, 2);
        var source = Path.Combine(dir, "clip.mkv");
        Run(ffmpeg, "-hide_banner", "-loop", "1", "-framerate", "10", "-t", "2", "-i", bmp, "-i", wav, "-c:v", "mpeg4", "-c:a", "aac", "-shortest", source);

        var mp4 = await Converter.ConvertAsync(ConvertAction.Convert, new[] { source }, new ConvertOptions { Format = "mp4" }, ffmpeg);
        var m = await Converter.ProbeAsync(ffmpeg, mp4);
        Assert.Equal("mpeg4", m.VideoCodec);
        Assert.Equal("aac", m.AudioCodec);

        var mp3 = await Converter.ConvertAsync(ConvertAction.Convert, new[] { mp4 }, new ConvertOptions { Format = "mp3" }, ffmpeg);
        Assert.Equal("mp3", (await Converter.ProbeAsync(ffmpeg, mp3)).AudioCodec);

        var webm = await Converter.ConvertAsync(ConvertAction.Compress, new[] { source }, new ConvertOptions(), ffmpeg);
        Assert.EndsWith("clip (small).mkv", webm);

        var part = await Converter.ConvertAsync(ConvertAction.Trim, new[] { mp4 },
            new ConvertOptions { Start = TimeSpan.FromSeconds(0.5), End = TimeSpan.FromSeconds(1.5) }, ffmpeg);
        Assert.InRange((await Converter.ProbeAsync(ffmpeg, part)).Duration!.Value.TotalSeconds, 0.8, 1.3);

        var joined = await Converter.ConvertAsync(ConvertAction.Join, new[] { mp4, source }, new ConvertOptions(), ffmpeg);
        Assert.InRange((await Converter.ProbeAsync(ffmpeg, joined)).Duration!.Value.TotalSeconds, 3.6, 4.4);

        var gif = await Converter.ConvertAsync(ConvertAction.Convert, new[] { mp4 }, new ConvertOptions { Format = "gif" }, ffmpeg);
        Assert.Equal("gif", (await Converter.ProbeAsync(ffmpeg, gif)).VideoCodec);
        Assert.Empty(Directory.GetFiles(dir, ".*converting*"));
    }

    [Fact]
    public async Task ACancelledConversionLeavesNothing()
    {
        if (Ffmpeg is not { } ffmpeg) return;
        var wav = Path.Combine(dir, "long.wav");
        WriteWav(wav, 120);
        using var cts = new CancellationTokenSource();
        var task = Converter.ConvertAsync(ConvertAction.Convert, new[] { wav }, new ConvertOptions { Format = "flac" }, ffmpeg,
            p => { if (p > 0) cts.Cancel(); }, cts.Token);
        cts.CancelAfter(TimeSpan.FromSeconds(10));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(new[] { wav }, Directory.GetFiles(dir));
    }

    [Fact]
    public async Task TheQueueRunsJobsAndCancelsWaitingOnes()
    {
        var wav = Path.Combine(dir, "a.wav");
        WriteWav(wav, 1);
        var queue = new ConverterQueue(() => Ffmpeg, parallel: 1);
        var done = new TaskCompletionSource();
        queue.Changed += j => { if (j.State is ConvertState.Done or ConvertState.Failed && j.Options.Format == "flac") done.TrySetResult(); };
        var first = queue.Add(new[] { wav }, ConvertAction.Convert, new ConvertOptions { Format = "flac" });
        var second = queue.Add(new[] { wav }, ConvertAction.Convert, new ConvertOptions { Format = "mp3" });
        if (second.State == ConvertState.Queued) queue.Cancel(second.Id);
        await done.Task.WaitAsync(TimeSpan.FromSeconds(30));
        if (Ffmpeg != null)
        {
            Assert.Equal(ConvertState.Done, first.State);
            Assert.True(File.Exists(first.Output));
        }
        else
        {
            Assert.Equal(ConvertState.Failed, first.State);
            Assert.NotNull(first.Error);
        }
        queue.ClearFinished();
        Assert.DoesNotContain(queue.Jobs, j => j.Id == first.Id);
    }

    // ---- PDFs ----

    static byte[] TextPdf(string text)
    {
        var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        var page = b.AddPage(PageSize.A4);
        page.AddText(text, 12, new PdfPoint(50, 700), font);
        return b.Build();
    }

    [Fact]
    public async Task PdfsAreMergedAndTheirTextSaved()
    {
        var a = Path.Combine(dir, "first.pdf");
        var b = Path.Combine(dir, "second.pdf");
        File.WriteAllBytes(a, TextPdf("Hello from the first"));
        File.WriteAllBytes(b, TextPdf("And the second"));

        var merged = await Converter.ConvertAsync(ConvertAction.PdfMerge, new[] { a, b }, new ConvertOptions(), null);
        Assert.Equal(Path.Combine(dir, "first (merged).pdf"), merged);
        using (var pdf = PdfDocument.Open(merged)) Assert.Equal(2, pdf.NumberOfPages);

        var text = await Converter.ConvertAsync(ConvertAction.Convert, new[] { merged }, new ConvertOptions { Format = "txt" }, null);
        var saved = File.ReadAllText(text);
        Assert.Contains("Hello from the first", saved, StringComparison.Ordinal);
        Assert.Contains("And the second", saved, StringComparison.Ordinal);

        await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.PdfMerge, new[] { a }, new ConvertOptions(), null));
        var broken = Path.Combine(dir, "broken.pdf");
        File.WriteAllText(broken, "not a pdf");
        await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.PdfToText, new[] { broken }, new ConvertOptions(), null));
        Assert.Empty(Directory.GetFiles(dir, ".*converting*"));
    }

    // A 2x1 PNG (one red and one blue pixel).
    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAIAAAB7QOjdAAAAD0lEQVR4nGP4z8DAwPAfAAcAAf9+CLHQAAAAAElFTkSuQmCC");

    [Fact]
    public async Task PicturesBecomeAPdfAndComeBackOut()
    {
        var one = Path.Combine(dir, "one.png");
        var two = Path.Combine(dir, "two.png");
        File.WriteAllBytes(one, Png);
        File.WriteAllBytes(two, Png);
        var pdf = await Converter.ConvertAsync(ConvertAction.ImagesToPdf, new[] { one, two }, new ConvertOptions(), null);
        Assert.Equal(Path.Combine(dir, "one.pdf"), pdf);
        using (var doc = PdfDocument.Open(pdf))
        {
            Assert.Equal(2, doc.NumberOfPages);
            Assert.Single(doc.GetPage(1).GetImages());
        }

        var folder = await Converter.ConvertAsync(ConvertAction.PdfImages, new[] { pdf }, new ConvertOptions(), null);
        Assert.True(Directory.Exists(folder));
        Assert.Equal(2, Directory.GetFiles(folder).Length);

        // Other pictures need ffmpeg to become PNG first.
        if (Ffmpeg is { } ffmpeg)
        {
            var bmp = Path.Combine(dir, "three.bmp");
            WriteBmp(bmp, 40, 30);
            var fromBmp = await Converter.ConvertAsync(ConvertAction.Convert, new[] { bmp }, new ConvertOptions { Format = "pdf" }, ffmpeg);
            using var doc = PdfDocument.Open(fromBmp);
            Assert.Equal(1, doc.NumberOfPages);
        }
    }
}
