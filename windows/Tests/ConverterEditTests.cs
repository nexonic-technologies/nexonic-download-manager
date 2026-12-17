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

/// <summary>The Converter's page tools (delete, insert, split by ranges, combine mixed files) and media cutting.</summary>
public sealed class ConverterEditTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "nexonic-convert3-" + Guid.NewGuid().ToString("N"));

    public ConverterEditTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { }
    }

    static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    // ---- times and parts ----

    [Fact]
    public void TimesAreRead()
    {
        Assert.Equal(S(90), Converter.ParseTime("1:30"));
        Assert.Equal(S(3723.5), Converter.ParseTime("1:02:03.5"));
        Assert.Equal(S(2.5), Converter.ParseTime("2,5"));
        Assert.Null(Converter.ParseTime(""));
        Assert.Null(Converter.ParseTime("a:b"));
        // Read as numbers by .NET but not times: no exception, no endless time.
        Assert.Null(Converter.ParseTime("NaN"));
        Assert.Null(Converter.ParseTime("Infinity"));
        Assert.Null(Converter.ParseTime("00:99999999999900:10"));
        Assert.Throws<ConvertException>(() => Converter.ParseTimes("0:10, NaN"));
        // Page numbers too big for a page are an error with a message, not an overflow.
        Assert.Throws<ConvertException>(() => Converter.ParsePages("99999999999", 50));
        Assert.Throws<ConvertException>(() => Converter.ParsePages("1-99999999999", 50));
        Assert.Equal(new[] { 2, 3 }, Converter.ParsePages("2-3", 50).ToArray());
        // A subtitle time too big to be real is skipped, the others are kept.
        var cues = Converter.ParseSubtitles("1\n0999999999990:00:01,000 --> 00:00:02,500\nA\n\n2\n00:00:03,000 --> 00:00:04,000\nB\n");
        Assert.Single(cues);
        Assert.Equal("B", cues[0].Text);
        Assert.Equal(new[] { S(30), S(90), S(300) }, Converter.ParseTimes("5:00, 1:30 0:30 1:30").ToArray());
        Assert.Empty(Converter.ParseTimes(" "));
        Assert.Throws<ConvertException>(() => Converter.ParseTimes("1:30, soon"));
    }

    [Fact]
    public void PartsToKeepAreMergedAndClipped()
    {
        var whole = S(100);
        var keep = Converter.KeepSegments(new[] { new MediaPart(S(50), S(70)), new MediaPart(S(10), S(20)), new MediaPart(S(15), S(30)), new MediaPart(S(90), S(200)) }, false, whole);
        Assert.Equal(new[] { new MediaPart(S(10), S(30)), new MediaPart(S(50), S(70)), new MediaPart(S(90), S(100)) }, keep.ToArray());
        Assert.Empty(Converter.KeepSegments(new[] { new MediaPart(S(5), S(5.05)) }, false, whole));
    }

    [Fact]
    public void PartsTakenOutLeaveTheRest()
    {
        var whole = S(100);
        var keep = Converter.KeepSegments(new[] { new MediaPart(S(0), S(10)), new MediaPart(S(40), S(60)) }, true, whole);
        Assert.Equal(new[] { new MediaPart(S(10), S(40)), new MediaPart(S(60), S(100)) }, keep.ToArray());
        Assert.Empty(Converter.KeepSegments(new[] { new MediaPart(S(0), S(100)) }, true, whole));
        Assert.Equal(new[] { new MediaPart(S(0), whole) }, Converter.KeepSegments(Array.Empty<MediaPart>(), true, whole).ToArray());
    }

    [Fact]
    public void SplitPiecesFollowMinutesOrTimes()
    {
        var every = Converter.SplitSegments(S(250), 1, Array.Empty<TimeSpan>());
        Assert.Equal(new[] { S(0), S(60), S(120), S(180), S(240) }, every.Select(p => p.Start).ToArray());
        Assert.Equal(S(250), every[^1].End);
        var at = Converter.SplitSegments(S(100), 0, new[] { S(30), S(70), S(150) });
        Assert.Equal(new[] { new MediaPart(S(0), S(30)), new MediaPart(S(30), S(70)), new MediaPart(S(70), S(100)) }, at.ToArray());
        Assert.Empty(Converter.SplitSegments(S(100), 0, Array.Empty<TimeSpan>()));
        Assert.Empty(Converter.SplitSegments(S(50), 1, Array.Empty<TimeSpan>()));
        Assert.Throws<ConvertException>(() => Converter.SplitSegments(TimeSpan.FromHours(30), 0.01, Array.Empty<TimeSpan>()));
    }

    [Fact]
    public void PageRangesBecomeFiles()
    {
        Assert.Equal(3, Converter.ParseRanges("", 0, 3).Count);
        var every = Converter.ParseRanges(null, 2, 5);
        Assert.Equal(new[] { 1, 2 }, every[0].ToArray());
        Assert.Equal(new[] { 5 }, every[2].ToArray());
        Assert.Equal(3, Converter.ParseRanges(null, 2, 6).Count);
        var typed = Converter.ParseRanges("1-3, 4-, 2", 0, 6);
        Assert.Equal(new[] { 4, 5, 6 }, typed[1].ToArray());
        Assert.Equal(new[] { 2 }, typed[2].ToArray());
        Assert.Throws<ConvertException>(() => Converter.ParseRanges("1-9", 0, 6));
    }

    // ---- the extension's "Convert with Nexonic" ----

    [Fact]
    public void BrowserConvertAcceptsOnlyItsFormatsAndCleansOnlyItsFolders()
    {
        Assert.Equal("mp3", BrowserConvert.Format(" MP3 "));
        Assert.Null(BrowserConvert.Format("exe"));
        Assert.Null(BrowserConvert.Format(null));
        Assert.True(BrowserConvert.SoundOnly("mp3", "https://www.youtube.com/watch?v=abc", null));
        Assert.False(BrowserConvert.SoundOnly("mp4", "https://www.youtube.com/watch?v=abc", true));
        Assert.True(BrowserConvert.AlreadyIs("/x/a.JPEG", "jpg"));
        Assert.False(BrowserConvert.AlreadyIs("/x/a.png", "jpg"));

        var folder = BrowserConvert.NewFolder();
        var file = Path.Combine(folder, "song.webm");
        File.WriteAllText(file, "x");
        Assert.True(BrowserConvert.IsOurs(folder));
        Assert.False(BrowserConvert.IsOurs(dir));
        // A file anywhere else is never touched.
        var mine = Path.Combine(dir, "keep.txt");
        File.WriteAllText(mine, "x");
        BrowserConvert.Clean(mine);
        Assert.True(File.Exists(mine));
        var moved = BrowserConvert.MoveTo(file, dir);
        Assert.Equal(Path.Combine(dir, "song.webm"), moved);
        BrowserConvert.Clean(Path.Combine(folder, "song.webm"));
        Assert.False(Directory.Exists(folder));
        var again = Path.Combine(BrowserConvert.NewFolder(), "song.webm");
        File.WriteAllText(again, "y");
        Assert.Equal(Path.Combine(dir, "song (2).webm"), BrowserConvert.MoveTo(again, dir));
        BrowserConvert.Clean(again);
    }

    // ---- PDF pages ----

    static byte[] Pdf(params string[] pages)
    {
        var b = new PdfDocumentBuilder();
        var font = b.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in pages) b.AddPage(PageSize.A4).AddText(text, 12, new PdfPoint(50, 750), font);
        return b.Build();
    }

    static string[] Texts(string path)
    {
        using var pdf = PdfDocument.Open(path);
        return pdf.GetPages().Select(p => string.Join(" ", p.GetWords().Select(w => w.Text))).ToArray();
    }

    [Fact]
    public async Task PagesAreDeleted()
    {
        var input = Path.Combine(dir, "five.pdf");
        File.WriteAllBytes(input, Pdf("one", "two", "three", "four", "five"));
        var result = await Converter.ConvertAsync(ConvertAction.PdfDelete, new[] { input }, new ConvertOptions { Pages = "2, 4-" }, null);
        Assert.Equal("five (edited).pdf", Path.GetFileName(result));
        Assert.Equal(new[] { "one", "three" }, Texts(result));
        await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.PdfDelete, new[] { input }, new ConvertOptions { Pages = "1-5" }, null));
        await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.PdfDelete, new[] { input }, new ConvertOptions(), null));
    }

    [Fact]
    public async Task PagesAreInsertedAfterAPage()
    {
        var main = Path.Combine(dir, "main.pdf");
        var extra = Path.Combine(dir, "extra.pdf");
        var note = Path.Combine(dir, "note.txt");
        File.WriteAllBytes(main, Pdf("one", "two", "three"));
        File.WriteAllBytes(extra, Pdf("new A", "new B"));
        File.WriteAllText(note, "Hello note");
        var result = await Converter.ConvertAsync(ConvertAction.PdfInsert, new[] { main, extra, note }, new ConvertOptions { InsertAfter = 1 }, null);
        var texts = Texts(result);
        Assert.Equal(6, texts.Length);
        Assert.Equal("one", texts[0]);
        Assert.Equal("new A", texts[1]);
        Assert.Equal("new B", texts[2]);
        Assert.Contains("Hello", texts[3]);
        Assert.Equal("three", texts[5]);

        var first = await Converter.ConvertAsync(ConvertAction.PdfInsert, new[] { main, extra }, new ConvertOptions { InsertAfter = 0 }, null);
        Assert.Equal("new A", Texts(first)[0]);
        await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.PdfInsert, new[] { main, extra }, new ConvertOptions { InsertAfter = 4 }, null));
    }

    [Fact]
    public async Task PdfsAreSplitByRangesOrEveryFewPages()
    {
        var input = Path.Combine(dir, "book.pdf");
        File.WriteAllBytes(input, Pdf("a", "b", "c", "d", "e"));
        var ranges = await Converter.ConvertAsync(ConvertAction.PdfSplit, new[] { input }, new ConvertOptions { Pages = "1-2, 3-5" }, null);
        Assert.True(File.Exists(Path.Combine(ranges, "book - pages 1-2.pdf")));
        Assert.Equal(new[] { "c", "d", "e" }, Texts(Path.Combine(ranges, "book - pages 3-5.pdf")));
        var every = await Converter.ConvertAsync(ConvertAction.PdfSplit, new[] { input }, new ConvertOptions { SplitEvery = 2 }, null);
        Assert.Equal(3, Directory.GetFiles(every, "*.pdf").Length);
        Assert.True(File.Exists(Path.Combine(every, "book - page 5.pdf")));
    }

    [Fact]
    public async Task MixedFilesAreCombinedIntoOnePdf()
    {
        var pdf = Path.Combine(dir, "a.pdf");
        File.WriteAllBytes(pdf, Pdf("first page", "second page"));
        var text = Path.Combine(dir, "notes.txt");
        // Long enough to wrap and run onto a second page; includes letters beyond ASCII.
        File.WriteAllText(text, "Notes héllo\n" + string.Join("\n", Enumerable.Range(1, 70).Select(i => $"Line {i} " + new string('x', i % 7 == 0 ? 200 : 10))));
        var png = Path.Combine(dir, "dot.png");
        File.WriteAllBytes(png, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8DwHwAFBQIAX8jx0gAAAABJRU5ErkJggg=="));
        var result = await Converter.ConvertAsync(ConvertAction.Combine, new[] { text, pdf, png }, new ConvertOptions { Format = "pdf" }, null);
        Assert.Equal("notes (combined).pdf", Path.GetFileName(result));
        var texts = Texts(result);
        Assert.True(texts.Length >= 5, $"{texts.Length} pages");
        Assert.StartsWith("Notes", texts[0]);
        Assert.Contains("first page", texts);
        using var doc = PdfDocument.Open(result);
        Assert.True(doc.GetPage(doc.NumberOfPages).GetImages().Any());
        await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.Combine, new[] { pdf }, new ConvertOptions { Format = "pdf" }, null));
    }

    [Fact]
    public async Task CombinedIntoWordKeepsTheText()
    {
        var a = Path.Combine(dir, "a.pdf");
        var b = Path.Combine(dir, "b.txt");
        File.WriteAllBytes(a, Pdf("from the pdf"));
        File.WriteAllText(b, "from the text");
        var result = await Converter.ConvertAsync(ConvertAction.Combine, new[] { a, b }, new ConvertOptions { Format = "docx" }, null);
        Assert.EndsWith(".docx", result);
        using var zip = System.IO.Compression.ZipFile.OpenRead(result);
        var xml = new StreamReader(zip.GetEntry("word/document.xml")!.Open()).ReadToEnd();
        Assert.Contains("from the pdf", xml);
        Assert.Contains("from the text", xml);
    }

    // ---- cutting videos and sounds (with ffmpeg when it is there) ----

    static string? Ffmpeg
    {
        get
        {
            var chosen = Environment.GetEnvironmentVariable("NEXONIC_TEST_FFMPEG");
            return !string.IsNullOrEmpty(chosen) && File.Exists(chosen) ? chosen : FFmpeg.Path;
        }
    }

    static void WriteWav(string path, double seconds)
    {
        const int rate = 22050;
        var samples = (int)(rate * seconds);
        using var w = new BinaryWriter(File.Create(path));
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + samples * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(samples * 2);
        for (var i = 0; i < samples; i++) w.Write((short)(Math.Sin(2 * Math.PI * 440 * i / rate) * 8000));
    }

    [Fact]
    public async Task SoundsAreCutAndSplit()
    {
        if (Ffmpeg is not { } ffmpeg) return;
        var input = Path.Combine(dir, "tone.wav");
        WriteWav(input, 10);

        var removed = await Converter.ConvertAsync(ConvertAction.Cut, new[] { input },
            new ConvertOptions { Parts = { new MediaPart(S(2), S(5)) }, RemoveParts = true }, ffmpeg);
        Assert.Equal("tone (edited).wav", Path.GetFileName(removed));
        var length = (await Converter.ProbeAsync(ffmpeg, removed)).Duration!.Value.TotalSeconds;
        Assert.InRange(length, 6.8, 7.2);
        Assert.Empty(Directory.GetDirectories(dir));  // the working folder is gone

        var kept = await Converter.ConvertAsync(ConvertAction.Cut, new[] { input },
            new ConvertOptions { Format = "mp3", Parts = { new MediaPart(S(1), S(2)), new MediaPart(S(8), S(9.5)) } }, ffmpeg);
        Assert.EndsWith(".mp3", kept);
        Assert.InRange((await Converter.ProbeAsync(ffmpeg, kept)).Duration!.Value.TotalSeconds, 2.2, 2.9);

        var parts = await Converter.ConvertAsync(ConvertAction.SplitMedia, new[] { input }, new ConvertOptions { SplitAt = "0:03, 0:07" }, ffmpeg);
        Assert.Equal("tone parts", Path.GetFileName(parts));
        var files = Directory.GetFiles(parts).Select(Path.GetFileName).OrderBy(f => f).ToArray();
        Assert.Equal(new[] { "tone - part 1.wav", "tone - part 2.wav", "tone - part 3.wav" }, files);
        Assert.InRange((await Converter.ProbeAsync(ffmpeg, Path.Combine(parts, "tone - part 2.wav"))).Duration!.Value.TotalSeconds, 3.8, 4.2);
    }

    [Fact]
    public async Task VideoFramesArePreviewed()
    {
        if (Ffmpeg is not { } ffmpeg) return;
        var video = Path.Combine(dir, "clip.mp4");
        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true };
        foreach (var a in new[] { "-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "testsrc=size=320x240:rate=10:duration=3", "-c:v", "mpeg4", video })
            psi.ArgumentList.Add(a);
        using (var p = Process.Start(psi)!) { p.StandardError.ReadToEnd(); p.WaitForExit(); if (p.ExitCode != 0) return; }  // no lavfi in this ffmpeg
        var jpg = await Converter.FrameAsync(ffmpeg, video, S(1.5), 160);
        Assert.NotNull(jpg);
        Assert.Equal(0xFF, jpg![0]);
        Assert.Equal(0xD8, jpg[1]);
        Assert.Null(await Converter.FrameAsync(ffmpeg, Path.Combine(dir, "missing.mp4"), S(1)));
    }
}
