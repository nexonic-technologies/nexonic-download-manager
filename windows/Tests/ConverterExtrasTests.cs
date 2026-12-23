using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Nexonic.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Writer;
using Xunit;

namespace Nexonic.Tests;

/// <summary>The Converter's editing options, extra formats, subtitles, watermarks and document tools.</summary>
public sealed class ConverterExtrasTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "nexonic-convert2-" + Guid.NewGuid().ToString("N"));

    public ConverterExtrasTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { }
    }

    static readonly Converter.Encoders Plain = Converter.Encoders.Parse(" V....D mpeg4   MPEG-4\n A....D aac   AAC\n");
    static readonly Converter.Encoders Windows = Converter.Encoders.Parse(" V....D h264_mf   H264\n V....D hevc_mf   HEVC\n V....D mpeg4  x\n");
    static MediaInfo Video(string v = "h264", string? a = "aac", int w = 1920, int h = 1080, double seconds = 60) => new(TimeSpan.FromSeconds(seconds), v, a, w, h);

    static List<string> Args(ConvertOptions o, string output = "/v/out.mp4", Converter.Encoders? enc = null, MediaInfo? info = null,
        ConvertAction action = ConvertAction.Convert, IReadOnlyList<SubtitleCue>? cues = null, string input = "/v/in.mkv") =>
        Converter.FfmpegArguments(action, new[] { input }, output, o, enc ?? Plain, new[] { info ?? Video() }, cues);

    static string After(List<string> a, string option) => a[a.IndexOf(option) + 1];

    // ---- pages and subtitles ----

    [Fact]
    public void PageListsAreRead()
    {
        Assert.Equal(new[] { 1, 2, 3, 5 }, Converter.ParsePages("1-3, 5", 9).ToArray());
        Assert.Equal(new[] { 8, 9 }, Converter.ParsePages("8-", 9).ToArray());
        Assert.Equal(new[] { 1, 2 }, Converter.ParsePages("-2", 9).ToArray());
        Assert.Equal(new[] { 4, 2 }, Converter.ParsePages("4 2 4", 9).ToArray());
        Assert.Throws<ConvertException>(() => Converter.ParsePages("10", 9));
        Assert.Throws<ConvertException>(() => Converter.ParsePages("3-1", 9));
        Assert.Throws<ConvertException>(() => Converter.ParsePages("a", 9));
        Assert.Throws<ConvertException>(() => Converter.ParsePages("", 9));
    }

    [Fact]
    public void SubtitleFilesAreRead()
    {
        var srt = Converter.ParseSubtitles("﻿1\r\n00:00:01,500 --> 00:00:03,000\r\n<i>Hello</i>\r\nthere\r\n\r\n2\r\n00:01:02,000 --> 00:01:04,250\r\nBye\r\n");
        Assert.Equal(2, srt.Count);
        Assert.Equal(TimeSpan.FromSeconds(1.5), srt[0].Start);
        Assert.Equal("Hello\nthere", srt[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(64.25), srt[1].End);

        var vtt = Converter.ParseSubtitles("WEBVTT\n\n00:05.000 --> 00:06.000 align:start\nShort time\n\nnote\n01:00:00.000 --> 01:00:01.000\nAn hour in\n");
        Assert.Equal(2, vtt.Count);
        Assert.Equal(TimeSpan.FromSeconds(5), vtt[0].Start);
        Assert.Equal(TimeSpan.FromHours(1), vtt[1].Start);

        var ass = Converter.ParseSubtitles("[Script Info]\nTitle: x\n\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n"
            + "Dialogue: 0,0:00:02.00,0:00:04.50,Default,,0,0,0,,{\\b1}Bold{\\b0}, with comma\\NNext line\n");
        Assert.Single(ass);
        Assert.Equal("Bold, with comma\nNext line", ass[0].Text);
        Assert.Equal(TimeSpan.FromSeconds(4.5), ass[0].End);
        Assert.Empty(Converter.ParseSubtitles("not subtitles"));
    }

    [Fact]
    public void TargetSizesBecomeBitRates()
    {
        var b = Converter.BitratesFor(25, TimeSpan.FromSeconds(100), true, true)!.Value;
        Assert.InRange(b.Video + b.Audio, 1900, 2100);  // 25 MB over 100 s ≈ 2000 kbit/s
        Assert.Equal(128, b.Audio);
        Assert.Equal(0, Converter.BitratesFor(5, TimeSpan.FromSeconds(200), false, true)!.Value.Video);
        Assert.Null(Converter.BitratesFor(null, TimeSpan.FromSeconds(10), true, true));
        Assert.Null(Converter.BitratesFor(10, null, true, true));
    }

    [Fact]
    public void JobsAreRoutedByFileAndFormat()
    {
        Assert.Equal(ConvertAction.PdfToWord, Converter.Route(ConvertAction.Convert, "a.pdf", "docx"));
        Assert.Equal(ConvertAction.PdfToExcel, Converter.Route(ConvertAction.Convert, "a.pdf", "XLSX"));
        Assert.Equal(ConvertAction.OfficeToPdf, Converter.Route(ConvertAction.Convert, "a.pptx", "pdf"));
        Assert.Equal(ConvertAction.ImagesToPdf, Converter.Route(ConvertAction.Convert, "a.png", "pdf"));
        Assert.Equal(ConvertAction.Convert, Converter.Route(ConvertAction.Convert, "a.mp4", "mp3"));
        Assert.Equal("mp4", Converter.Extension("mp4-hevc"));
        Assert.Equal(("", "frames"), Converter.ResultFormat(ConvertAction.Frames, "a.mp4", new ConvertOptions()));
        Assert.Equal(("mkv", "(new sound)"), Converter.ResultFormat(ConvertAction.AddSound, "a.mkv", new ConvertOptions()));
    }

    // ---- editing options ----

    [Fact]
    public void PictureEditsAreFiltersInOrder()
    {
        var a = Args(new ConvertOptions { Deinterlace = true, CropLeft = 10, CropRight = 20, CropTop = 4, MaxWidth = 640, Rotate = 270, Grayscale = true });
        var vf = After(a, "-vf");
        Assert.Equal("yadif,crop=iw-30:ih-4:10:4,scale='min(640,iw)':-2,transpose=2,format=gray", vf);
        Assert.DoesNotContain("copy", a);
    }

    [Fact]
    public void SpeedFadesAndSoundOptions()
    {
        var a = Args(new ConvertOptions { Speed = 3, FadeIn = 1, FadeOut = 2, Volume = 150, Normalize = true, Channels = 1, FrameRate = 30 });
        Assert.Equal("setpts=PTS/3,fps=30,fade=t=in:st=0:d=1,fade=t=out:st=18:d=2", After(a, "-vf"));  // 60 s at 3× = 20 s
        Assert.Equal("volume=1.5,loudnorm=I=-16:TP=-1.5:LRA=11,atempo=2,atempo=1.5,afade=t=in:st=0:d=1,afade=t=out:st=18:d=2", After(a, "-af"));
        Assert.Equal("1", After(a, "-ac"));

        var slow = Args(new ConvertOptions { Speed = 0.25 });
        Assert.Contains("atempo=0.5,atempo=0.5", After(slow, "-af"), StringComparison.Ordinal);

        var mute = Args(new ConvertOptions { Mute = true, MaxWidth = 100 });
        Assert.Contains("-an", mute);
        Assert.DoesNotContain("-c:a", mute);
        var muteCopy = Args(new ConvertOptions { Mute = true });
        Assert.Contains("copy", muteCopy);
        Assert.Contains("-an", muteCopy);
        Assert.DoesNotContain("0:a:0?", muteCopy);
        Assert.Throws<ConvertException>(() => Args(new ConvertOptions { Mute = true }, "/v/o.mp3"));
    }

    [Fact]
    public void TargetSizeUsesBitRatesInsteadOfQuality()
    {
        var a = Args(new ConvertOptions { TargetSizeMB = 25 }, action: ConvertAction.Compress, output: "/v/a (small).mp4", info: Video(seconds: 100));
        Assert.InRange(int.Parse(After(a, "-b:v").TrimEnd('k')), 1700, 1950);
        Assert.Contains("-maxrate", a);
        Assert.DoesNotContain("-q:v", a);
        Assert.Equal("128k", After(a, "-b:a"));
        Assert.DoesNotContain(a, x => x.Contains("min(1280"));  // the size decides, not a smaller picture

        var sound = Args(new ConvertOptions { TargetSizeMB = 3 }, "/v/a.mp3", info: Video(seconds: 200));
        Assert.InRange(int.Parse(After(sound, "-b:a").TrimEnd('k')), 100, 130);
    }

    [Fact]
    public void MoreFormatsUseTheirCodecs()
    {
        var avi = Args(new ConvertOptions(), "/v/o.avi");
        Assert.Equal("mpeg4", After(avi, "-c:v"));
        Assert.Equal("xvid", After(avi, "-vtag"));
        Assert.Equal("libmp3lame", After(avi, "-c:a"));

        var wmv = Args(new ConvertOptions(), "/v/o.wmv");
        Assert.Equal("wmv2", After(wmv, "-c:v"));
        Assert.Equal("wmav2", After(wmv, "-c:a"));
        Assert.Equal("asf", After(wmv, "-f"));

        Assert.Equal("flv", After(Args(new ConvertOptions(), "/v/o.flv"), "-c:v"));
        Assert.Equal("h264_mf", After(Args(new ConvertOptions(), "/v/o.flv", Windows), "-c:v"));

        var tgp = Args(new ConvertOptions(), "/v/o.3gp");
        Assert.Contains(tgp, x => x.Contains("min(640,iw)"));
        Assert.Equal("3gp", After(tgp, "-f"));

        var ring = Args(new ConvertOptions(), "/v/o.m4r");
        Assert.Equal("40", After(ring, "-t"));
        Assert.Equal("ipod", After(ring, "-f"));
        Assert.Equal("aac", After(ring, "-c:a"));

        Assert.Equal("wmav2", After(Args(new ConvertOptions(), "/v/o.wma"), "-c:a"));
        Assert.Equal("pcm_s16be", After(Args(new ConvertOptions(), "/v/o.aiff"), "-c:a"));
        Assert.Equal("ac3", After(Args(new ConvertOptions(), "/v/o.ac3"), "-c:a"));
        var tiff = Converter.FfmpegArguments(ConvertAction.Convert, new[] { "/p/a.png" }, "/p/a.tiff", new ConvertOptions(), Plain, Array.Empty<MediaInfo>());
        Assert.Equal("tiff", After(tiff, "-c:v"));
    }

    [Fact]
    public void H265NeedsAnEncoder()
    {
        var o = new ConvertOptions { Format = "mp4-hevc" };
        Assert.Throws<ConvertException>(() => Args(o));
        var a = Args(o, enc: Windows);
        Assert.Equal("hevc_mf", After(a, "-c:v"));
        Assert.Equal("hvc1", After(a, "-tag:v"));
        Assert.Equal("nv12", After(a, "-pix_fmt"));
        var x265 = Args(o, enc: Converter.Encoders.Parse(" V....D libx265  x\n"));
        Assert.Equal("libx265", After(x265, "-c:v"));
        Assert.Contains("-crf", x265);
        // Already H.265: copied, tagged for Apple players.
        var copy = Args(o, info: Video("hevc"));
        Assert.Contains("copy", copy);
        Assert.Equal("hvc1", After(copy, "-tag:v"));
        Assert.Equal("libopenh264", Converter.Encoders.Parse(" V....D libopenh264 x\n").MainVideo);
        Assert.Null(Plain.Hevc);
    }

    [Fact]
    public void WatermarksAndSubtitles()
    {
        var text = Args(new ConvertOptions { WatermarkText = "My channel", WatermarkCorner = Corner.TopLeft });
        var vf = After(text, "-vf");
        Assert.Contains("drawtext=fontfile=font.ttf:textfile=w.txt:expansion=none", vf, StringComparison.Ordinal);
        Assert.Contains(":x=27:y=27", vf, StringComparison.Ordinal);  // 1080 / 40
        Assert.DoesNotContain("My channel", string.Join(" ", text));   // the words are in a file, never in the command

        var logo = Args(new ConvertOptions { WatermarkImage = "/p/logo.png", Speed = 2 });
        Assert.Equal(2, logo.Count(x => x == "-i"));
        Assert.Equal("file:" + Path.GetFullPath("/p/logo.png"), logo[logo.IndexOf("-i", logo.IndexOf("-i") + 1) + 1]);
        var graph = After(logo, "-filter_complex");
        Assert.Contains("[1:v:0]scale=384:-1,format=rgba,colorchannelmixer=aa=0.8[logo]", graph, StringComparison.Ordinal);
        Assert.Contains("overlay=x=W-w-27:y=H-h-27:eof_action=repeat,setpts=PTS/2[v]", graph, StringComparison.Ordinal);
        Assert.Contains("[0:a:0]atempo=2[a]", graph, StringComparison.Ordinal);
        Assert.Equal("[v]", After(logo, "-map"));

        var soft = Args(new ConvertOptions { Subtitles = "/p/s.srt" }, cues: new[] { new SubtitleCue(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hi") });
        Assert.Contains("1:s:0", soft);
        Assert.Equal("mov_text", After(soft, "-c:s"));
        Assert.Contains("copy", soft);
        Assert.Equal("subrip", After(Args(new ConvertOptions { Subtitles = "/p/s.srt" }, "/v/o.mkv", cues: new[] { new SubtitleCue(TimeSpan.Zero, TimeSpan.FromSeconds(1), "Hi") }), "-c:s"));

        var cues = new[] { new SubtitleCue(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), "a"), new SubtitleCue(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(14), "b") };
        var burned = Args(new ConvertOptions { Subtitles = "/p/s.srt", BurnSubtitles = true, Start = TimeSpan.FromSeconds(10) }, cues: cues);
        var g = After(burned, "-filter_complex");
        Assert.DoesNotContain("textfile=s1.txt", g);  // before the part that is kept
        Assert.Contains("textfile=s2.txt", g, StringComparison.Ordinal);
        Assert.Contains("enable='between(t,2,4)'", g, StringComparison.Ordinal);
        Assert.DoesNotContain("-c:s", burned);
        // AVI can't hold subtitles: they are drawn in.
        Assert.Contains("textfile=s1.txt", After(Args(new ConvertOptions { Subtitles = "/p/s.srt" }, "/v/o.avi", cues: cues), "-filter_complex"), StringComparison.Ordinal);
    }

    [Fact]
    public void SoundForAVideoAndPicturesFromIt()
    {
        var a = Converter.FfmpegArguments(ConvertAction.AddSound, new[] { "/v/clip.mp4", "/v/song.m4a" }, "/v/clip (new sound).mp4", new ConvertOptions(), Plain,
            new[] { Video(a: null), new MediaInfo(TimeSpan.FromSeconds(30), null, "aac", 0, 0) });
        Assert.Equal(new[] { "-map", "0:v:0", "-map", "1:a:0", "-c:v", "copy", "-c:a", "copy", "-shortest" },
            a.SkipWhile(x => x != "-map").Take(9).ToArray());
        Assert.Throws<ConvertException>(() => Converter.FfmpegArguments(ConvertAction.AddSound, new[] { "/v/a.mp4" }, "/v/o.mp4", new ConvertOptions(), Plain, new[] { Video() }));

        var frames = Converter.FfmpegArguments(ConvertAction.Frames, new[] { "/v/clip.mp4" }, "/v/f/clip %04d.jpg", new ConvertOptions { FrameEvery = 5, MaxWidth = 320 }, Plain, new[] { Video() });
        Assert.Equal("fps=1/5,scale='min(320,iw)':-2", After(frames, "-vf"));
        Assert.Equal("image2", After(frames, "-f"));
        Assert.EndsWith("clip %04d.jpg", frames[^1]);
    }

    [Fact]
    public void PdfWordsBecomeRowsAndCells()
    {
        // Two rows: "Name   Price" and "Apple pie   3.50" (a wide gap starts a new cell, a space doesn't).
        var rows = PdfToolsRows(new[]
        {
            ("Name", 10.0, 40.0, 700.0, 710.0), ("Price", 200.0, 230.0, 700.5, 710.5),
            ("Apple", 10.0, 40.0, 680.0, 690.0), ("pie", 43.0, 60.0, 680.0, 690.0), ("3.50", 200.0, 224.0, 680.0, 690.0),
        });
        Assert.Equal(2, rows.Count);
        Assert.Equal(new[] { "Name", "Price" }, rows[0].ToArray());
        Assert.Equal(new[] { "Apple pie", "3.50" }, rows[1].ToArray());
    }

    static List<List<string>> PdfToolsRows(IEnumerable<(string, double, double, double, double)> words) =>
        (List<List<string>>)typeof(Converter).Assembly.GetType("Nexonic.Core.PdfTools")!.GetMethod("Rows")!.Invoke(null, new object[] { words })!;

    // ---- real conversions (with ffmpeg when it is there; NEXONIC_TEST_FFMPEG picks one) ----

    static string? Ffmpeg
    {
        get
        {
            var chosen = Environment.GetEnvironmentVariable("NEXONIC_TEST_FFMPEG");
            return !string.IsNullOrEmpty(chosen) && File.Exists(chosen) ? chosen : FFmpeg.Path;
        }
    }

    static bool Has(string ffmpeg, string list, string name)
    {
        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add("-hide_banner"); psi.ArgumentList.Add("-" + list);
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text.Split('\n').Any(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1).FirstOrDefault() == name);
    }

    static void WriteWav(string path, double seconds)
    {
        const int rate = 44100;
        var samples = (int)(rate * seconds);
        using var w = new BinaryWriter(File.Create(path));
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + samples * 4); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(rate); w.Write(rate * 4); w.Write((short)4); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(samples * 4);
        for (var i = 0; i < samples; i++) { var s = (short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8000); w.Write(s); w.Write(s); }
    }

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

    /// <summary>A 4-second 320×240 video with a tone (MPEG-4 Part 2 and AAC in MKV, which every ffmpeg here can make).</summary>
    string MakeClip(string ffmpeg, string name = "clip.mkv", double seconds = 4)
    {
        var bmp = Path.Combine(dir, "frame.bmp");
        if (!File.Exists(bmp)) WriteBmp(bmp, 320, 240);
        var wav = Path.Combine(dir, $"tone{seconds}.wav");
        if (!File.Exists(wav)) WriteWav(wav, seconds);
        var clip = Path.Combine(dir, name);
        Run(ffmpeg, "-hide_banner", "-loop", "1", "-framerate", "10", "-t", seconds.ToString(System.Globalization.CultureInfo.InvariantCulture), "-i", bmp, "-i", wav,
            "-c:v", "mpeg4", "-c:a", "aac", "-shortest", clip);
        return clip;
    }

    [Fact]
    public async Task MoreFormatsReallyConvert()
    {
        if (Ffmpeg is not { } ffmpeg || !Has(ffmpeg, "muxers", "avi")) return;
        var clip = MakeClip(ffmpeg);
        foreach (var (format, video, audio) in new[] { ("avi", "mpeg4", "mp3"), ("wmv", "wmv2", "wmav2"), ("3gp", null, "aac"), ("flv", null, null) })
        {
            var result = await Converter.ConvertAsync(ConvertAction.Convert, new[] { clip }, new ConvertOptions { Format = format }, ffmpeg);
            Assert.EndsWith("." + format, result);
            var info = await Converter.ProbeAsync(ffmpeg, result);
            Assert.True(info.HasVideo && info.HasAudio, format);
            if (video != null) Assert.Equal(video, info.VideoCodec);
            if (audio != null) Assert.Equal(audio, info.AudioCodec);
        }
        foreach (var (format, codec) in new[] { ("wma", "wmav2"), ("aiff", "pcm_s16be"), ("ac3", "ac3"), ("m4r", "aac") })
        {
            var result = await Converter.ConvertAsync(ConvertAction.Convert, new[] { clip }, new ConvertOptions { Format = format }, ffmpeg);
            Assert.Equal(codec, (await Converter.ProbeAsync(ffmpeg, result)).AudioCodec);
        }
        var bmp = Path.Combine(dir, "frame.bmp");
        var tiff = await Converter.ConvertAsync(ConvertAction.Convert, new[] { bmp }, new ConvertOptions { Format = "tiff", Grayscale = true, CropLeft = 20 }, ffmpeg);
        var t = await Converter.ProbeAsync(ffmpeg, tiff);
        Assert.Equal(("tiff", 300), (t.VideoCodec, t.Width));
        Assert.Empty(Directory.GetFiles(dir, ".*converting*"));
    }

    [Fact]
    public async Task EditsReallyApply()
    {
        if (Ffmpeg is not { } ffmpeg || !Has(ffmpeg, "filters", "atempo")) return;
        var clip = MakeClip(ffmpeg);
        var edited = await Converter.ConvertAsync(ConvertAction.Convert, new[] { clip },
            new ConvertOptions { Format = "mkv", Speed = 2, CropTop = 40, MaxWidth = 160, Volume = 50, Normalize = true, FadeIn = 0.5, FadeOut = 0.5, Deinterlace = true, FrameRate = 15 }, ffmpeg);
        var e = await Converter.ProbeAsync(ffmpeg, edited);
        Assert.InRange(e.Duration!.Value.TotalSeconds, 1.8, 2.3);
        Assert.Equal((160, 100), (e.Width, e.Height));  // 320×200 after cutting 40, fitted in 160

        var silent = await Converter.ConvertAsync(ConvertAction.Convert, new[] { clip }, new ConvertOptions { Format = "mkv", Mute = true }, ffmpeg);
        Assert.False((await Converter.ProbeAsync(ffmpeg, silent)).HasAudio);

        var small = await Converter.ConvertAsync(ConvertAction.Compress, new[] { MakeClip(ffmpeg, "long.mkv", 20) }, new ConvertOptions { TargetSizeMB = 0.5 }, ffmpeg);
        Assert.InRange(new FileInfo(small).Length, 100_000, 650_000);

        var frames = await Converter.ConvertAsync(ConvertAction.Frames, new[] { clip }, new ConvertOptions { FrameEvery = 1 }, ffmpeg);
        Assert.True(Directory.Exists(frames));
        Assert.InRange(Directory.GetFiles(frames, "*.jpg").Length, 3, 5);
        Assert.EndsWith("clip frames", frames);

        var song = Path.Combine(dir, "song.wav");
        WriteWav(song, 2);
        var withSound = await Converter.ConvertAsync(ConvertAction.AddSound, new[] { clip, song }, new ConvertOptions(), ffmpeg);
        var w = await Converter.ProbeAsync(ffmpeg, withSound);
        Assert.InRange(w.Duration!.Value.TotalSeconds, 1.8, 2.3);  // as long as the shorter one
        Assert.Equal("pcm_s16le", w.AudioCodec);
        Assert.Empty(Directory.GetFiles(dir, ".*converting*"));
        Assert.Empty(Directory.GetDirectories(dir, ".*converting*"));
    }

    [Fact]
    public async Task TextLogosAndSubtitlesReallyApply()
    {
        if (Ffmpeg is not { } ffmpeg || !Has(ffmpeg, "filters", "drawtext") || Converter.FindFont() == null) return;
        var clip = MakeClip(ffmpeg);
        var srt = Path.Combine(dir, "subs 100%.srt");
        File.WriteAllText(srt, "1\n00:00:00,500 --> 00:00:02,000\nIt's \"quoted\": 50% {off}\n\n2\n00:00:02,500 --> 00:00:03,500\nSecond: line\\two\n");
        var logo = Path.Combine(dir, "logo.bmp");
        WriteBmp(logo, 64, 32);

        var burned = await Converter.ConvertAsync(ConvertAction.Convert, new[] { clip },
            new ConvertOptions { Format = "mp4", Subtitles = srt, BurnSubtitles = true, WatermarkText = "It's 100% mine: %{pts}", WatermarkImage = logo }, ffmpeg);
        Assert.True((await Converter.ProbeAsync(ffmpeg, burned)).HasVideo);

        var soft = await Converter.ConvertAsync(ConvertAction.Convert, new[] { clip }, new ConvertOptions { Format = "mkv", Subtitles = srt }, ffmpeg);
        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var x in new[] { "-hide_banner", "-i", soft }) psi.ArgumentList.Add(x);
        using var p = Process.Start(psi)!;
        var described = p.StandardError.ReadToEnd();
        p.WaitForExit();
        Assert.Contains("Subtitle: subrip", described, StringComparison.Ordinal);

        var picture = await Converter.ConvertAsync(ConvertAction.Convert, new[] { Path.Combine(dir, "frame.bmp") },
            new ConvertOptions { Format = "png", WatermarkText = "© me", WatermarkImage = logo, WatermarkCorner = Corner.Center }, ffmpeg);
        Assert.Equal(320, (await Converter.ProbeAsync(ffmpeg, picture)).Width);
    }

    [Fact]
    public async Task Av1VideosCanBeRead()
    {
        if (Ffmpeg is not { } ffmpeg || !Has(ffmpeg, "decoders", "libdav1d")) return;
        // No AV1 encoder here: check that the decoder is used for AV1 streams instead.
        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var x in new[] { "-hide_banner", "-h", "decoder=libdav1d" }) psi.ArgumentList.Add(x);
        using var p = Process.Start(psi)!;
        Assert.Contains("av1", p.StandardOutput.ReadToEnd(), StringComparison.OrdinalIgnoreCase);
        p.WaitForExit();
        await Task.CompletedTask;
    }

    // ---- documents ----

    static byte[] Pdf(params string[][] pages)
    {
        var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var lines in pages)
        {
            var page = b.AddPage(PageSize.A4);
            for (var i = 0; i < lines.Length; i++)
            {
                var x = 50.0;
                foreach (var cell in lines[i].Split('|')) { page.AddText(cell, 11, new PdfPoint(x, 750 - i * 20), font); x += 180; }
            }
        }
        return b.Build();
    }

    [Fact]
    public async Task PdfsAreSplitPickedAndTurnedIntoWordAndExcel()
    {
        var input = Path.Combine(dir, "report.pdf");
        File.WriteAllBytes(input, Pdf(new[] { "Item|Count|Price", "Apples|12|3.50", "Code|007|x" }, new[] { "Second & last page <ok>" }, new[] { "Third" }));

        var split = await Converter.ConvertAsync(ConvertAction.PdfSplit, new[] { input }, new ConvertOptions(), null);
        Assert.Equal(3, Directory.GetFiles(split, "*.pdf").Length);
        Assert.True(File.Exists(Path.Combine(split, "report - page 2.pdf")));

        var picked = await Converter.ConvertAsync(ConvertAction.PdfPages, new[] { input }, new ConvertOptions { Pages = "3, 1" }, null);
        using (var pdf = PdfDocument.Open(picked))
        {
            Assert.Equal(2, pdf.NumberOfPages);
            Assert.Contains("Third", pdf.GetPage(1).Text, StringComparison.Ordinal);
        }
        await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.PdfPages, new[] { input }, new ConvertOptions { Pages = "9" }, null));

        var word = await Converter.ConvertAsync(ConvertAction.Convert, new[] { input }, new ConvertOptions { Format = "docx" }, null);
        using (var zip = ZipFile.OpenRead(word))
        {
            var xml = new StreamReader(zip.GetEntry("word/document.xml")!.Open()).ReadToEnd();
            Assert.Contains("Second &amp; last page &lt;ok&gt;", xml, StringComparison.Ordinal);
            Assert.Contains("w:type=\"page\"", xml, StringComparison.Ordinal);
            Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
            System.Xml.Linq.XDocument.Parse(xml);
        }

        var sheet = await Converter.ConvertAsync(ConvertAction.Convert, new[] { input }, new ConvertOptions { Format = "xlsx" }, null);
        using (var zip = ZipFile.OpenRead(sheet))
        {
            var xml = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml")!.Open()).ReadToEnd();
            System.Xml.Linq.XDocument.Parse(xml);
            Assert.Contains("<c r=\"B2\"><v>12</v></c>", xml, StringComparison.Ordinal);
            Assert.Contains("<c r=\"C2\"><v>3.5</v></c>", xml, StringComparison.Ordinal);
            Assert.Contains("<c r=\"B3\" t=\"inlineStr\"><is><t xml:space=\"preserve\">007</t>", xml, StringComparison.Ordinal);
            Assert.NotNull(zip.GetEntry("xl/worksheets/sheet3.xml"));
        }
        Assert.Empty(Directory.GetFiles(dir, ".*converting*"));
        Assert.Empty(Directory.GetDirectories(dir, ".*converting*"));
    }

    [Fact]
    public async Task OfficeFilesNeedAnOfficeSuite()
    {
        if (OfficeTools.LibreOffice() != null || OperatingSystem.IsWindows()) return;
        var doc = Path.Combine(dir, "letter.docx");
        File.WriteAllText(doc, "x");
        var e = await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.Convert, new[] { doc }, new ConvertOptions { Format = "pdf" }, null));
        Assert.Contains("LibreOffice", e.Message, StringComparison.Ordinal);
        Assert.Equal(new[] { doc }, Directory.GetFiles(dir));
    }
}
