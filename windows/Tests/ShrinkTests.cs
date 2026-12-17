using System.IO.Compression;
using System.Text;
using Nexonic.Core;
using UglyToad.PdfPig;
using Xunit;

namespace Nexonic.Tests;

/// <summary>"Make smaller" for PDFs and Office files (Shrink), and the size levels for videos, sounds and pictures.</summary>
public sealed class ShrinkTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "nexonic-shrink-" + Guid.NewGuid().ToString("N"));

    public ShrinkTests() => Directory.CreateDirectory(dir);

    public void Dispose()
    {
        try { Directory.Delete(dir, true); } catch { }
    }

    const int W = 200, H = 150;

    /// <summary>Noise pixels (they don't compress, so the picture is big).</summary>
    static byte[] Pixels()
    {
        var r = new Random(1);
        var p = new byte[W * H * 3];
        r.NextBytes(p);
        return p;
    }

    /// <summary>The start of a JPEG: enough for its size and colour count to be read.</summary>
    static byte[] FakeJpeg(int w, int h, int components = 3, int padding = 0)
    {
        var b = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x04, 0, 0, 0xFF, 0xC0, 0x00, (byte)(8 + 3 * components), 8,
            (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, (byte)components };
        for (var i = 0; i < components; i++) b.AddRange(new byte[] { (byte)(i + 1), 0x11, 0 });
        b.AddRange(new byte[padding]);
        b.AddRange(new byte[] { 0xFF, 0xD9 });
        return b.ToArray();
    }

    /// <summary>
    /// A one-page PDF with text, a link and a picture (Flate with PNG predictors). Classic cross-reference table, or a
    /// cross-reference stream with most objects packed in an object stream.
    /// </summary>
    static byte[] MakePdf(bool packed, bool encrypted = false)
    {
        var pixels = Pixels();
        var predicted = new MemoryStream();
        for (var y = 0; y < H; y++)
        {
            var row = pixels.AsSpan(y * W * 3, W * 3);
            predicted.WriteByte((byte)(y % 2));  // None and Sub rows
            for (var x = 0; x < row.Length; x++) predicted.WriteByte(y % 2 == 1 && x >= 3 ? (byte)(row[x] - row[x - 3]) : row[x]);
        }
        var image = Shrink.Deflate(predicted.ToArray());
        var content = Encoding.ASCII.GetBytes("BT /F1 12 Tf 50 700 Td (Hello small) Tj ET\nq 200 0 0 150 50 400 cm /Im0 Do Q\n" + string.Concat(Enumerable.Repeat("% padding\n", 200)));
        var plain = new Dictionary<int, string>
        {
            [1] = "<< /Type /Catalog /Pages 2 0 R >>",
            [2] = "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            [3] = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /XObject << /Im0 5 0 R >> /Font << /F1 6 0 R >> >> /Contents 4 0 R /Annots [7 0 R] >>",
            [6] = "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            [7] = "<< /Type /Annot /Subtype /Link /Rect [50 690 200 715] /A << /S /URI /URI (https://example.com) >> >>",
        };
        var o = new MemoryStream();
        void Put(string s) => o.Write(Encoding.ASCII.GetBytes(s));
        var offsets = new Dictionary<int, long>();
        Put("%PDF-1.5\n");
        void Stream(int n, string dict, byte[] data)
        {
            offsets[n] = o.Position;
            Put($"{n} 0 obj\n{dict.Replace("LEN", data.Length.ToString())}\nstream\n");
            o.Write(data);
            Put("\nendstream\nendobj\n");
        }
        Stream(4, "<< /Length LEN >>", content);
        Stream(5, $"<< /Type /XObject /Subtype /Image /Width {W} /Height {H} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /DecodeParms << /Predictor 15 /Colors 3 /Columns {W} >> /Length LEN >>", image);
        var encrypt = encrypted ? " /Encrypt << /Filter /Standard /V 1 /R 2 /O <00> /U <00> /P -4 >>" : "";
        if (!packed)
        {
            foreach (var (n, body) in plain) { offsets[n] = o.Position; Put($"{n} 0 obj\n{body}\nendobj\n"); }
            var xref = o.Position;
            Put("xref\n0 8\n0000000000 65535 f\r\n");
            for (var n = 1; n < 8; n++) Put($"{offsets[n]:D10} 00000 n\r\n");
            Put($"trailer\n<< /Size 8 /Root 1 0 R{encrypt} >>\nstartxref\n{xref}\n%%EOF\n");
            return o.ToArray();
        }
        var head = new StringBuilder();
        var bodies = new StringBuilder();
        var keys = plain.Keys.ToList();
        foreach (var n in keys) { head.Append($"{n} {bodies.Length} "); bodies.Append(plain[n]).Append('\n'); }
        var objstm = Encoding.ASCII.GetBytes(head.ToString() + bodies);
        Stream(8, $"<< /Type /ObjStm /N {keys.Count} /First {head.Length} /Filter /FlateDecode /Length LEN >>", Shrink.Deflate(objstm));
        var rows = new MemoryStream();
        void Row(int type, long a, int b) { rows.WriteByte((byte)type); rows.Write(new[] { (byte)(a >> 24), (byte)(a >> 16), (byte)(a >> 8), (byte)a }); rows.Write(new[] { (byte)(b >> 8), (byte)b }); }
        var at = o.Position;
        Row(0, 0, 65535);
        for (var n = 1; n < 10; n++)
        {
            if (keys.Contains(n)) Row(2, 8, keys.IndexOf(n));
            else if (n == 9) Row(1, at, 0);
            else Row(1, offsets[n], 0);
        }
        Stream(9, $"<< /Type /XRef /Size 10 /W [1 4 2] /Root 1 0 R{encrypt} /Filter /FlateDecode /Length LEN >>", Shrink.Deflate(rows.ToArray()));
        Put($"startxref\n{at}\n%%EOF\n");
        return o.ToArray();
    }

    sealed class Recorder
    {
        public readonly List<(ShrinkPicture Picture, ShrinkLevel Level)> Seen = new();
        public byte[]? Shrink(ShrinkPicture p, ShrinkLevel l)
        {
            Seen.Add((p, l));
            return FakeJpeg(p.Width / 2, p.Height / 2);
        }
    }

    static void AssertReadable(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        Assert.Equal(1, doc.NumberOfPages);
        var page = doc.GetPage(1);
        Assert.Contains("Hello small", page.Text);
        Assert.Single(page.GetAnnotations());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PdfPicturesBecomeSmallerJpegsAndTheRestStays(bool packed)
    {
        var source = MakePdf(packed);
        AssertReadable(source);
        var r = new Recorder();
        var result = Shrink.Pdf(source, ShrinkLevel.Strong, r.Shrink);

        var (picture, level) = Assert.Single(r.Seen);
        Assert.Equal(ShrinkLevel.Strong, level);
        Assert.Equal(PictureKind.Rgb, picture.Kind);
        Assert.Equal((W, H), (picture.Width, picture.Height));
        Assert.Equal(Pixels(), picture.Data);  // the PNG predictors were undone
        Assert.True(result.Length < source.Length / 4, $"{result.Length} of {source.Length}");
        var text = Encoding.Latin1.GetString(result);
        Assert.Contains("/DCTDecode", text);
        Assert.Contains($"/Width {W / 2}", text);
        Assert.DoesNotContain("/Predictor", text);
        Assert.Contains("/Type /XRef", text);
        AssertReadable(result);
    }

    [Fact]
    public void PdfWithoutPictureToolsIsStillCompressedWithoutLoss()
    {
        var source = MakePdf(false);
        var result = Shrink.Pdf(source, ShrinkLevel.Medium, null);
        AssertReadable(result);
        // The content stream was stored without compression; now it is Flate.
        Assert.Contains("(Hello small)", Encoding.Latin1.GetString(source));
        Assert.DoesNotContain("(Hello small)", Encoding.Latin1.GetString(result));
    }

    [Fact]
    public void BrokenCrossReferencesAreRebuilt()
    {
        var source = MakePdf(false);
        var text = Encoding.Latin1.GetString(source);
        var at = text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10;
        var broken = source.ToArray();
        foreach (var i in Enumerable.Range(at, 3)) broken[i] = (byte)'9';
        var result = Shrink.Pdf(broken, ShrinkLevel.Light, new Recorder().Shrink);
        AssertReadable(result);
    }

    [Fact]
    public void ProtectedPdfsAreRefused()
    {
        Assert.Throws<PdfFormatException>(() => Shrink.Pdf(MakePdf(false, encrypted: true), ShrinkLevel.Medium, null));
        Assert.Throws<PdfFormatException>(() => Shrink.Pdf(MakePdf(true, encrypted: true), ShrinkLevel.Medium, null));
    }

    [Fact]
    public void OfficePicturesBecomeSmallerAndTheFileStaysValid()
    {
        var source = new MemoryStream();
        using (var zip = new ZipArchive(source, ZipArchiveMode.Create, true))
        {
            void Add(string name, byte[] data, CompressionLevel level = CompressionLevel.Optimal)
            {
                using var s = zip.CreateEntry(name, level).Open();
                s.Write(data);
            }
            Add("content.xml", Encoding.UTF8.GetBytes("<office:document-content/>"));
            Add("mimetype", Encoding.ASCII.GetBytes("application/vnd.oasis.opendocument.text"), CompressionLevel.NoCompression);
            Add("Pictures/photo.jpg", FakeJpeg(4000, 3000, padding: 50_000));
            Add("Pictures/small.jpg", FakeJpeg(40, 30, padding: 100));
            Add("Pictures/cmyk.jpg", FakeJpeg(4000, 3000, components: 4, padding: 50_000));
        }
        var r = new Recorder();
        var result = Shrink.Office(source.ToArray(), ShrinkLevel.Medium, r.Shrink);

        var seen = Assert.Single(r.Seen);  // not the small one, not the CMYK one
        Assert.Equal((PictureKind.Jpeg, 4000, 3000), (seen.Picture.Kind, seen.Picture.Width, seen.Picture.Height));
        using var back = new ZipArchive(new MemoryStream(result));
        Assert.Equal("mimetype", back.Entries[0].FullName);
        Assert.Equal(back.Entries[0].Length, back.Entries[0].CompressedLength);  // stored, as OpenDocument asks
        Assert.Equal(5, back.Entries.Count);
        Assert.True(back.GetEntry("Pictures/photo.jpg")!.Length < 100);
        Assert.True(back.GetEntry("Pictures/cmyk.jpg")!.Length > 50_000);
        Assert.True(result.Length < source.Length);
    }

    [Fact]
    public void LevelsAndNames()
    {
        Assert.Equal(ShrinkLevel.Light, Shrink.LevelOf(ConvertQuality.Best));
        Assert.Equal(ShrinkLevel.Medium, Shrink.LevelOf(ConvertQuality.Balanced));
        Assert.Equal(ShrinkLevel.Strong, Shrink.LevelOf(ConvertQuality.Small));
        Assert.True(Shrink.MaxSide(ShrinkLevel.Light) > Shrink.MaxSide(ShrinkLevel.Medium));
        Assert.True(Shrink.MaxSide(ShrinkLevel.Medium) > Shrink.MaxSide(ShrinkLevel.Strong));
        var o = new ConvertOptions();
        Assert.Equal(("pdf", "(small)"), Converter.ResultFormat(ConvertAction.Compress, "a.pdf", o));
        Assert.Equal(("docx", "(small)"), Converter.ResultFormat(ConvertAction.Compress, "a.docx", o));
        Assert.Equal(("pptx", "(small)"), Converter.ResultFormat(ConvertAction.Compress, "a.PPTX", o));
        Assert.Equal(("odt", "(small)"), Converter.ResultFormat(ConvertAction.Compress, "a.odt", o));
        Assert.Throws<ConvertException>(() => Converter.ResultFormat(ConvertAction.Compress, "a.doc", o));
        Assert.Throws<ConvertException>(() => Converter.ResultFormat(ConvertAction.Compress, "a.txt", o));
    }

    [Theory]
    [InlineData(ConvertQuality.Best, "1920", "5")]
    [InlineData(ConvertQuality.Balanced, "1280", "10")]
    [InlineData(ConvertQuality.Small, "854", "16")]
    public void MediaLevels(ConvertQuality quality, string videoWidth, string jpegQ)
    {
        var o = new ConvertOptions { Quality = quality };
        var video = Converter.FfmpegArguments(ConvertAction.Compress, new[] { "/v/a.mp4" }, "/v/a (small).mp4", o, ConverterTests.Plain, new[] { ConverterTests.Video() });
        Assert.Contains(video, x => x.Contains($"min({videoWidth},iw)"));
        if (quality == ConvertQuality.Small) Assert.Equal("64k", video[video.IndexOf("-b:a") + 1]);
        var picture = Converter.FfmpegArguments(ConvertAction.Compress, new[] { "/v/a.png" }, "/v/a (small).jpg", o, ConverterTests.Plain, new[] { new MediaInfo(null, null, null, 4000, 3000) });
        Assert.Equal(jpegQ, picture[picture.IndexOf("-q:v") + 1]);
    }

    [Fact]
    public async Task RealPdfWithFfmpeg()
    {
        var ffmpeg = Environment.GetEnvironmentVariable("NEXONIC_TEST_FFMPEG") is { Length: > 0 } f && File.Exists(f) ? f : FFmpeg.Path;
        if (ffmpeg == null || !File.Exists(ffmpeg)) return;
        var input = Path.Combine(dir, "report.pdf");
        File.WriteAllBytes(input, MakePdf(true));
        var result = await Converter.ConvertAsync(ConvertAction.Compress, new[] { input }, new ConvertOptions { Quality = ConvertQuality.Small }, ffmpeg);
        Assert.Equal("report (small).pdf", Path.GetFileName(result));
        var bytes = File.ReadAllBytes(result);
        Assert.True(bytes.Length < new FileInfo(input).Length / 2);
        AssertReadable(bytes);
    }

    [Fact]
    public async Task AlreadySmallFilesSaySo()
    {
        var input = Path.Combine(dir, "tiny.pdf");
        var p = MakePdf(false);
        File.WriteAllBytes(input, Shrink.Pdf(p, ShrinkLevel.Strong, new Recorder().Shrink));
        var e = await Assert.ThrowsAsync<ConvertException>(() => Converter.ConvertAsync(ConvertAction.Compress, new[] { input }, new ConvertOptions(), null));
        Assert.Contains("already as small", e.Message);
    }

    [Fact]
    public void AZipBombIsRefusedInsteadOfFillingTheMemory()
    {
        // A small Word file whose one part unpacks to 300 MB of zeros.
        var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true))
        {
            using var w = zip.CreateEntry("word/document.xml", CompressionLevel.SmallestSize).Open();
            var zeros = new byte[1024 * 1024];
            for (var i = 0; i < 300; i++) w.Write(zeros);
        }
        Assert.True(file.Length < 2 * 1024 * 1024);
        var e = Assert.Throws<ConvertException>(() => Shrink.Office(file.ToArray(), ShrinkLevel.Medium, null));
        Assert.Contains("256 MB", e.Message);
    }
}
