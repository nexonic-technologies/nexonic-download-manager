using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Nexonic.Core;

/// <summary>How much smaller "Make smaller" makes a file: Light keeps the most quality, Strong makes the smallest file.</summary>
public enum ShrinkLevel { Light, Medium, Strong }

/// <summary>A picture inside a PDF or an Office file: JPEG or PNG bytes, or 8-bit grey or RGB pixels.</summary>
public enum PictureKind { Jpeg, Png, Gray, Rgb }

public sealed record ShrinkPicture(byte[] Data, PictureKind Kind, int Width, int Height);

/// <summary>
/// Makes a picture smaller for a level: a JPEG (a PNG stays a PNG, only made smaller in size), at most Shrink.MaxSide
/// pixels on its longest side. Returns null when it can't.
/// </summary>
public delegate byte[]? PictureShrinker(ShrinkPicture picture, ShrinkLevel level);

/// <summary>
/// "Make smaller" for PDFs and Office files (Word, Excel, PowerPoint and OpenDocument). The pictures inside are saved
/// again as smaller JPEGs; everything else (text, fonts, links, bookmarks, forms, tables) is copied byte for byte, so it
/// stays exactly as it was. The Mac (Shrink.swift) and Android (Shrink.kt) apps follow the same steps.
/// </summary>
public static class Shrink
{
    public static ShrinkLevel LevelOf(ConvertQuality q) => q switch
    {
        ConvertQuality.Best => ShrinkLevel.Light,
        ConvertQuality.Small => ShrinkLevel.Strong,
        _ => ShrinkLevel.Medium,
    };

    /// <summary>Longest side of a picture inside a document, in pixels.</summary>
    public static int MaxSide(ShrinkLevel l) => l switch { ShrinkLevel.Light => 2400, ShrinkLevel.Strong => 1200, _ => 1700 };

    /// <summary>JPEG quality, 0-100.</summary>
    public static int JpegQuality(ShrinkLevel l) => l switch { ShrinkLevel.Light => 80, ShrinkLevel.Strong => 45, _ => 65 };

    /// <summary>The same quality on ffmpeg's JPEG scale (2 best … 31 worst).</summary>
    public static int FfmpegQ(ShrinkLevel l) => l switch { ShrinkLevel.Light => 4, ShrinkLevel.Strong => 12, _ => 7 };

    /// <summary>The Converter job: the result is written next to the input (or in the chosen folder) as "name (small).pdf".</summary>
    /// <summary>The biggest PDF or Office file that is made smaller (it is worked on in memory).</summary>
    public const long MaxInput = 1024L * 1024 * 1024;

    internal static string Run(string input, string output, ConvertOptions o, string? ffmpeg, Action<double>? progress, CancellationToken ct)
    {
        var level = LevelOf(o.Quality);
        PictureShrinker? pictures = string.IsNullOrEmpty(ffmpeg) ? null : (p, l) => WithFfmpeg(ffmpeg, p, l, ct);
        if (new FileInfo(input).Length > MaxInput)
            throw new ConvertException($"{Path.GetFileName(input)} is too big to make smaller here (the limit is 1 GB)");
        var data = File.ReadAllBytes(input);
        byte[] result;
        try
        {
            result = Converter.KindOf(input) == ConvertKind.Pdf
                ? Pdf(data, level, pictures, progress, ct)
                : Office(data, level, pictures, progress, ct);
        }
        catch (PdfFormatException e) { throw new ConvertException($"{Path.GetFileName(input)} can't be read as a PDF: {e.Message}"); }
        catch (InvalidDataException) { throw new ConvertException($"{Path.GetFileName(input)} can't be read: it isn't a complete Office file"); }
        if (result.Length > data.Length * 0.98)
            throw new ConvertException($"{Path.GetFileName(input)} is already as small as it can get at this level. Try “Strong”.");
        return PdfTools.Save(output, s => s.Write(result));
    }

    /// <summary>Copies at most <paramref name="max"/> bytes; false (and the copy stopped) when there is more.</summary>
    internal static bool CopyAtMost(Stream from, Stream to, long max)
    {
        var buffer = new byte[81920];
        long total = 0;
        int n;
        while ((n = from.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += n;
            if (total > max) return false;
            to.Write(buffer, 0, n);
        }
        return true;
    }

    // ------------------------------------------------------------------ pictures with ffmpeg

    /// <summary>A smaller JPEG (or a smaller PNG for a PNG), made by ffmpeg.</summary>
    public static byte[]? WithFfmpeg(string ffmpeg, ShrinkPicture p, ShrinkLevel level, CancellationToken ct = default)
    {
        var work = Path.Combine(Path.GetTempPath(), "nexonic-shrink-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var src = Path.Combine(work, p.Kind switch { PictureKind.Jpeg => "in.jpg", PictureKind.Png => "in.png", _ => "in.raw" });
            var png = p.Kind == PictureKind.Png;
            var dst = Path.Combine(work, png ? "out.png" : "out.jpg");
            File.WriteAllBytes(src, p.Data);
            var max = MaxSide(level);
            var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-y" };
            if (p.Kind is PictureKind.Gray or PictureKind.Rgb)
                args.AddRange(new[] { "-f", "rawvideo", "-pix_fmt", p.Kind == PictureKind.Gray ? "gray" : "rgb24", "-s", $"{p.Width}x{p.Height}" });
            else
                args.AddRange(new[] { "-f", "image2", "-pattern_type", "none" });
            args.AddRange(new[] { "-i", src, "-vf", $"scale='min({max},iw)':'min({max},ih)':force_original_aspect_ratio=decrease", "-frames:v", "1" });
            // ffmpeg's JPEG writer has no grey mode: grey pictures become colour JPEGs with flat colour (almost free).
            args.AddRange(png ? new[] { "-c:v", "png" }
                : new[] { "-c:v", "mjpeg", "-q:v", FfmpegQ(level).ToString(CultureInfo.InvariantCulture), "-pix_fmt", p.Kind == PictureKind.Gray ? "yuvj444p" : "yuvj420p" });
            args.AddRange(new[] { "-f", "image2", "-update", "1", dst });
            var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi);
            if (proc == null) return null;
            proc.StandardOutput.ReadToEndAsync(ct);
            proc.StandardError.ReadToEndAsync(ct);
            using (ct.Register(() => { try { proc.Kill(true); } catch { } }))
                if (!proc.WaitForExit(120_000)) { try { proc.Kill(true); } catch { } return null; }
            ct.ThrowIfCancellationRequested();
            return proc.ExitCode == 0 && File.Exists(dst) ? File.ReadAllBytes(dst) : null;
        }
        catch (Exception e) when (e is IOException or System.ComponentModel.Win32Exception or InvalidOperationException) { return null; }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    // ------------------------------------------------------------------ Office files

    static readonly string[] MediaFolders = { "word/media/", "ppt/media/", "xl/media/", "Pictures/" };

    /// <summary>A Word, Excel, PowerPoint or OpenDocument file with its pictures made smaller (PNGs stay PNGs).</summary>
    public static byte[] Office(byte[] data, ShrinkLevel level, PictureShrinker? pictures, Action<double>? progress = null, CancellationToken ct = default)
    {
        using var source = new ZipArchive(new MemoryStream(data), ZipArchiveMode.Read);
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            var entries = source.Entries.ToList();
            // OpenDocument: "mimetype" first and stored, as the format asks.
            entries.Sort((a, b) => (b.FullName == "mimetype").CompareTo(a.FullName == "mimetype"));
            for (var i = 0; i < entries.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Invoke((double)i / entries.Count);
                var e = entries[i];
                byte[] bytes;
                using (var s = e.Open())
                {
                    var m = new MemoryStream();
                    if (!CopyAtMost(s, m, PdfFile.MaxInflated)) throw new ConvertException("This file can't be made smaller: a part of it unpacks to more than 256 MB");
                    bytes = m.ToArray();
                }
                var mimetype = e.FullName == "mimetype";
                if (!mimetype && pictures != null && MediaFolders.Any(f => e.FullName.StartsWith(f, StringComparison.Ordinal)))
                    bytes = SmallerPicture(e.FullName, bytes, level, pictures) ?? bytes;
                var entry = zip.CreateEntry(e.FullName, mimetype ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                entry.LastWriteTime = e.LastWriteTime;
                using var w = entry.Open();
                w.Write(bytes);
            }
        }
        progress?.Invoke(1);
        return output.ToArray();
    }

    static byte[]? SmallerPicture(string name, byte[] bytes, ShrinkLevel level, PictureShrinker pictures)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        byte[]? smaller = null;
        if (ext is ".jpg" or ".jpeg" && bytes.Length > 20_000 && JpegComponents(bytes) is 1 or 3 && JpegSize(bytes) is { } j)
            smaller = pictures(new ShrinkPicture(bytes, PictureKind.Jpeg, j.W, j.H), level);
        else if (ext == ".png" && bytes.Length > 20_000 && PngSize(bytes) is { } p && Math.Max(p.W, p.H) > MaxSide(level))
            smaller = pictures(new ShrinkPicture(bytes, PictureKind.Png, p.W, p.H), level);
        return smaller != null && smaller.Length < bytes.Length * 0.9 ? smaller : null;
    }

    internal static (int W, int H)? PngSize(byte[] d) =>
        d.Length > 24 && d[0] == 0x89 && d[1] == (byte)'P' && d[12] == (byte)'I' && d[13] == (byte)'H'
            ? ((int)BigEndian(d, 16, 4), (int)BigEndian(d, 20, 4)) : null;

    /// <summary>The number of colour components of a JPEG (from its frame header), or 0.</summary>
    internal static int JpegComponents(byte[] d) => JpegFrame(d) is { } f && f + 9 < d.Length ? d[f + 9] : 0;

    internal static (int W, int H)? JpegSize(byte[] d) =>
        JpegFrame(d) is { } f && f + 9 <= d.Length ? ((int)BigEndian(d, f + 7, 2), (int)BigEndian(d, f + 5, 2)) : null;

    static int? JpegFrame(byte[] d)
    {
        if (d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8) return null;
        var i = 2;
        while (i + 4 <= d.Length)
        {
            if (d[i] != 0xFF) return null;
            var m = d[i + 1];
            if (m == 0xFF) { i++; continue; }
            if (m is 0xD8 or 0x01 || m is >= 0xD0 and <= 0xD7) { i += 2; continue; }
            if (m is >= 0xC0 and <= 0xCF && m is not (0xC4 or 0xC8 or 0xCC)) return i;
            i += 2 + (int)BigEndian(d, i + 2, 2);
        }
        return null;
    }

    static long BigEndian(byte[] d, int at, int n)
    {
        long v = 0;
        for (var i = 0; i < n; i++) v = v << 8 | d[at + i];
        return v;
    }

    // ------------------------------------------------------------------ PDFs

    /// <summary>
    /// The PDF written again: pictures as smaller JPEGs, uncompressed streams compressed, a new cross-reference stream.
    /// Objects are copied byte for byte otherwise. Throws PdfFormatException for files it can't read (or encrypted ones).
    /// </summary>
    public static byte[] Pdf(byte[] data, ShrinkLevel level, PictureShrinker? pictures, Action<double>? progress = null, CancellationToken ct = default)
    {
        var pdf = new PdfFile(data);
        var objects = new SortedDictionary<int, PdfObject>();
        var masks = new HashSet<int>();
        foreach (var (n, e) in pdf.Offsets)
        {
            if (e is not { } at) continue;
            PdfObject obj;
            try { obj = pdf.ObjectAt(at.Offset); }
            catch (PdfFormatException) { continue; }
            if (obj.Number != n) continue;
            objects[n] = obj;
            if (obj.Value.Kind == PdfKind.Dict)
                foreach (var key in new[] { "SMask", "Mask" })
                    if (obj.Value.Get(key) is { Kind: PdfKind.Ref } m) masks.Add(m.RefNumber);
        }

        var output = new MemoryStream();
        var version = Encoding.ASCII.GetString(data, 0, Math.Min(8, data.Length));
        var header = version.StartsWith("%PDF-2.", StringComparison.Ordinal) ? version[..8]
            : version.StartsWith("%PDF-1.", StringComparison.Ordinal) && version[7] is >= '5' and <= '7' ? version[..8] : "%PDF-1.5";
        Write(output, header + "\n%");
        output.Write(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3, (byte)'\n' });
        var written = new Dictionary<int, (long Offset, int Gen)>();
        var done = 0;
        foreach (var (n, obj) in objects)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke((double)done++ / objects.Count);
            var v = obj.Value;
            if (v.Kind == PdfKind.Dict && (v.Get("Type") is { Kind: PdfKind.Name, Text: "XRef" } || v.Get("Linearized") != null)) continue;
            written[n] = (output.Position, obj.Generation);
            Write(output, $"{n} {obj.Generation} obj\n");
            if (obj.Stream is { } span)
            {
                var payload = data.AsSpan(span.Start, span.End - span.Start).ToArray();
                var changed = ShrinkStream(pdf, n, v, payload, masks, level, pictures);
                if (changed is { } c) { output.Write(c.Dict); payload = c.Payload; }
                else if (pdf.IntValue(v.Get("Length")) == payload.Length) output.Write(data, v.Start, v.End - v.Start);
                else output.Write(SetKeys(v, new() { ["Length"] = Ascii(payload.Length.ToString(CultureInfo.InvariantCulture)) }));
                Write(output, "\nstream\n");
                output.Write(payload);
                Write(output, "\nendstream\nendobj\n");
            }
            else
            {
                output.Write(data, obj.BodyStart, obj.BodyEnd - obj.BodyStart);
                Write(output, "\nendobj\n");
            }
        }

        // The new cross-reference stream: offsets of the objects written, and where packed objects are.
        var xref = Math.Max(written.Keys.Concat(pdf.Packed.Keys).DefaultIfEmpty(0).Max(), 0) + 1;
        // The table has seven bytes per object number up to the highest: a hostile number would need gigabytes.
        if (xref > 8_000_000) throw new PdfFormatException("it numbers its parts past 8 million");
        var size = xref + 1;
        var xrefOffset = output.Position;
        var rows = new byte[size * 7];
        for (var n = 0; n < size; n++)
        {
            var r = n * 7;
            if (n == xref) Row(rows, r, 1, xrefOffset, 0);
            else if (written.TryGetValue(n, out var w)) Row(rows, r, 1, w.Offset, Math.Min(w.Gen, 65535));
            else if (pdf.Packed.TryGetValue(n, out var p) && written.ContainsKey(p.Stream)) Row(rows, r, 2, p.Stream, p.Index);
            else Row(rows, r, 0, 0, n == 0 ? 65535 : 0);
        }
        var z = Deflate(rows);
        var trailer = new StringBuilder($"{xref} 0 obj\n<< /Type /XRef /Size {size} /W [1 4 2] /Filter /FlateDecode /Length {z.Length}");
        Write(output, trailer.ToString());
        foreach (var key in new[] { "Root", "Info", "ID" })
            if (pdf.Trailer.Get(key) is { } t) { Write(output, $" /{key} "); output.Write(t.Raw); }
        Write(output, " >>\nstream\n");
        output.Write(z);
        Write(output, $"\nendstream\nendobj\nstartxref\n{xrefOffset}\n%%EOF\n");
        progress?.Invoke(1);
        return output.ToArray();
    }

    static void Row(byte[] rows, int at, int type, long a, int b)
    {
        rows[at] = (byte)type;
        for (var i = 0; i < 4; i++) rows[at + 1 + i] = (byte)(a >> (8 * (3 - i)));
        rows[at + 5] = (byte)(b >> 8);
        rows[at + 6] = (byte)b;
    }

    static void Write(Stream s, string text) => s.Write(Encoding.Latin1.GetBytes(text));
    static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    public static byte[] Deflate(byte[] data)
    {
        var m = new MemoryStream();
        using (var z = new ZLibStream(m, CompressionLevel.SmallestSize, true)) z.Write(data);
        return m.ToArray();
    }

    /// <summary>The new dictionary and data of a stream, or null to keep it as it is.</summary>
    static (byte[] Dict, byte[] Payload)? ShrinkStream(PdfFile pdf, int n, PdfValue d, byte[] payload, HashSet<int> masks, ShrinkLevel level,
        PictureShrinker? pictures)
    {
        if (d.Kind != PdfKind.Dict) return null;
        var filters = pdf.Filters(d);
        if (d.Get("Subtype") is { Kind: PdfKind.Name, Text: "Image" })
        {
            if (pictures == null || masks.Contains(n)) return null;
            if (d.Get("ImageMask") != null || d.Get("Decode") != null || d.Get("SMaskInData") != null) return null;
            if (d.Get("Mask") is { Kind: PdfKind.Array }) return null;  // colour-key masks need the exact colours
            var w = pdf.IntValue(d.Get("Width")) ?? 0;
            var h = pdf.IntValue(d.Get("Height")) ?? 0;
            var bpc = pdf.IntValue(d.Get("BitsPerComponent"));
            if (w <= 0 || h <= 0 || (long)w * h < 64 * 64 || payload.Length < 20_000) return null;
            var colours = pdf.ColourCount(d.Get("ColorSpace"));
            if (filters == null) return null;
            var (rest, bytes) = PdfFile.Unwrap(filters, payload);
            if (rest == null || bytes == null) return null;
            byte[]? smaller;
            int expected;
            if (rest.Count == 1 && rest[0] is "DCTDecode" or "DCT")
            {
                var comps = JpegComponents(bytes);
                if (comps is not (1 or 3) || (colours != null && colours != comps)) return null;
                smaller = pictures(new ShrinkPicture(bytes, PictureKind.Jpeg, w, h), level);
                expected = comps;
            }
            else if ((rest.Count == 0 || (rest.Count == 1 && rest[0] is "FlateDecode" or "Fl")) && bpc == 8 && colours is 1 or 3)
            {
                var raw = pdf.Decode(d, payload);
                if (raw == null || raw.Length < (long)w * h * colours) return null;
                if (raw.Length > w * h * colours.Value) raw = raw[..(w * h * colours.Value)];
                smaller = pictures(new ShrinkPicture(raw, colours == 1 ? PictureKind.Gray : PictureKind.Rgb, w, h), level);
                expected = colours.Value;
            }
            else return null;
            if (smaller == null || smaller.Length > payload.Length * 0.9 || JpegSize(smaller) is not { } size) return null;
            var changes = new Dictionary<string, byte[]>();
            if (JpegComponents(smaller) != expected)
            {
                // A grey picture saved as a colour JPEG: fine for plain grey, which becomes plain RGB. Others stay as they are.
                if (expected != 1 || pdf.Resolve(d.Get("ColorSpace")) is not { Kind: PdfKind.Name, Text: "DeviceGray" or "G" or "CalGray" }) return null;
                changes["ColorSpace"] = Ascii("/DeviceRGB");
            }
            changes["Filter"] = Ascii("/DCTDecode");
            changes["Width"] = Ascii(size.W.ToString(CultureInfo.InvariantCulture));
            changes["Height"] = Ascii(size.H.ToString(CultureInfo.InvariantCulture));
            changes["BitsPerComponent"] = Ascii("8");
            changes["Length"] = Ascii(smaller.Length.ToString(CultureInfo.InvariantCulture));
            return (SetKeys(d, changes, "DecodeParms"), smaller);
        }
        // Without loss: streams stored without any compression.
        if (filters is not { Count: 0 } || payload.Length < 1024) return null;
        if (d.Get("Type") is { Kind: PdfKind.Name, Text: "Metadata" or "XRef" or "ObjStm" }) return null;
        var packed = Deflate(payload);
        if (packed.Length > payload.Length * 0.9) return null;
        return (SetKeys(d, new() { ["Filter"] = Ascii("/FlateDecode"), ["Length"] = Ascii(packed.Length.ToString(CultureInfo.InvariantCulture)) }), packed);
    }

    /// <summary>A dictionary written again with some values changed (or added) and some keys removed.</summary>
    static byte[] SetKeys(PdfValue d, Dictionary<string, byte[]> changes, params string[] remove)
    {
        var o = new MemoryStream();
        Write(o, "<<");
        var seen = new HashSet<string>();
        foreach (var (key, keyRaw, v) in d.Items!)
        {
            if (remove.Contains(key) || (changes.ContainsKey(key) && !seen.Add(key))) continue;
            o.WriteByte((byte)'\n');
            o.Write(keyRaw);
            o.WriteByte((byte)' ');
            o.Write(changes.TryGetValue(key, out var c) ? c : v.Raw);
        }
        foreach (var (key, raw) in changes)
            if (!seen.Contains(key)) { Write(o, $"\n/{key} "); o.Write(raw); }
        Write(o, "\n>>");
        return o.ToArray();
    }
}

public sealed class PdfFormatException(string message) : Exception(message);

enum PdfKind { Dict, Array, String, Name, Number, Ref, Keyword, Junk }

/// <summary>A PDF value, with where it is in its buffer (so values that don't change are written back exactly).</summary>
sealed class PdfValue
{
    public PdfKind Kind;
    public byte[] Buffer = Array.Empty<byte>();
    public int Start, End;
    public string Text = "";
    public double Number;
    public int RefNumber;
    public List<(string Key, byte[] KeyRaw, PdfValue V)>? Items;
    public List<PdfValue>? Elements;

    public byte[] Raw => Buffer.AsSpan(Start, End - Start).ToArray();
    public PdfValue? Get(string key) => Items?.FirstOrDefault(i => i.Key == key).V;
    public bool IsInt => Kind == PdfKind.Number && Number == Math.Floor(Number) && Math.Abs(Number) < int.MaxValue;
}

sealed record PdfObject(int Number, int Generation, PdfValue Value, int BodyStart, int BodyEnd, (int Start, int End)? Stream);

/// <summary>Just enough of a PDF reader for Shrink: values, objects, cross-reference data and Flate/ASCII filters.</summary>
sealed class PdfFile
{
    readonly byte[] b;
    public readonly Dictionary<int, (long Offset, int Gen)?> Offsets = new();
    public readonly Dictionary<int, (int Stream, int Index)> Packed = new();
    public PdfValue Trailer = null!;
    readonly Dictionary<int, (List<(int Number, int Offset)> Index, byte[] Data)> objectStreams = new();

    public PdfFile(byte[] data)
    {
        b = data;
        PdfValue? trailer = null;
        try { trailer = ReadXref(); }
        catch (Exception e) when (e is PdfFormatException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            Offsets.Clear(); Packed.Clear();
        }
        if (trailer?.Get("Root") == null || Offsets.Count == 0) trailer = Rebuild();
        Trailer = trailer;
        if (Trailer.Get("Encrypt") != null) throw new PdfFormatException("it is protected with a password");
    }

    // ---- values

    static bool White(byte c) => c is 0 or 9 or 10 or 12 or 13 or 32;
    static bool Delim(byte c) => c is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    static int Skip(byte[] b, int p)
    {
        while (p < b.Length)
        {
            if (White(b[p])) p++;
            else if (b[p] == '%') { while (p < b.Length && b[p] is not (10 or 13)) p++; }
            else break;
        }
        return p;
    }

    static int Regular(byte[] b, int p)
    {
        while (p < b.Length && !White(b[p]) && !Delim(b[p])) p++;
        return p;
    }

    static bool StartsWith(byte[] b, int p, string s)
    {
        if (p + s.Length > b.Length) return false;
        for (var i = 0; i < s.Length; i++) if (b[p + i] != s[i]) return false;
        return true;
    }

    /// <summary>Parses one value at p; "n g R" becomes a reference. p moves past it.</summary>
    public static PdfValue Parse(byte[] b, ref int pos, int depth = 0)
    {
        var v = ParseAt(b, pos, depth);
        pos = v.End;
        return v;
    }

    static PdfValue ParseAt(byte[] b, int p, int depth)
    {
        if (depth > 200) throw new PdfFormatException("values nested too deeply");
        p = Skip(b, p);
        if (p >= b.Length) throw new PdfFormatException("unexpected end of the file");
        var s = p;
        var c = b[p];
        PdfValue V(PdfKind k) => new() { Kind = k, Buffer = b, Start = s, End = p };
        if (StartsWith(b, p, "<<"))
        {
            p += 2;
            var items = new List<(string, byte[], PdfValue)>();
            while (true)
            {
                p = Skip(b, p);
                if (p >= b.Length) throw new PdfFormatException("a dictionary has no end");
                if (StartsWith(b, p, ">>")) { p += 2; break; }
                if (b[p] != '/') { Parse(b, ref p, depth + 1); continue; }  // junk: skipped
                var key = Parse(b, ref p, depth + 1);
                p = Skip(b, p);
                if (StartsWith(b, p, ">>")) { p += 2; break; }
                var value = Parse(b, ref p, depth + 1);
                items.Add((key.Text, key.Raw, value));
            }
            var d = V(PdfKind.Dict); d.Items = items; return d;
        }
        if (c == '[')
        {
            p++;
            var list = new List<PdfValue>();
            while (true)
            {
                p = Skip(b, p);
                if (p >= b.Length) throw new PdfFormatException("an array has no end");
                if (b[p] == ']') { p++; break; }
                list.Add(Parse(b, ref p, depth + 1));
            }
            var a = V(PdfKind.Array); a.Elements = list; return a;
        }
        if (c == '(')
        {
            var level = 0;
            for (; p < b.Length; p++)
            {
                if (b[p] == '\\') { p++; continue; }
                if (b[p] == '(') level++;
                else if (b[p] == ')' && --level == 0) break;
            }
            p = Math.Min(p + 1, b.Length);
            return V(PdfKind.String);
        }
        if (c == '<')
        {
            var e = Array.IndexOf(b, (byte)'>', p);
            if (e < 0) throw new PdfFormatException("a string has no end");
            p = e + 1;
            return V(PdfKind.String);
        }
        if (c == '/')
        {
            p = Regular(b, p + 1);
            var name = V(PdfKind.Name);
            var raw = Encoding.Latin1.GetString(b, s + 1, p - s - 1);
            name.Text = raw.Contains('#') ? System.Text.RegularExpressions.Regex.Replace(raw, "#([0-9A-Fa-f]{2})",
                m => ((char)Convert.ToInt32(m.Groups[1].Value, 16)).ToString()) : raw;
            return name;
        }
        var end = Regular(b, p);
        if (end == p) { p++; return V(PdfKind.Junk); }
        var token = Encoding.Latin1.GetString(b, p, end - p);
        p = end;
        if (double.TryParse(token, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            && token.Any(char.IsDigit))
        {
            // "n g R"?
            if (!token.Contains('.') && number >= 0 && number < int.MaxValue)
            {
                var q = Skip(b, p);
                var e2 = Regular(b, q);
                if (e2 > q && b.AsSpan(q, e2 - q).IndexOfAnyExceptInRange((byte)'0', (byte)'9') < 0)
                {
                    var r = Skip(b, e2);
                    if (r < b.Length && b[r] == 'R' && (r + 1 >= b.Length || White(b[r + 1]) || Delim(b[r + 1])))
                    {
                        p = r + 1;
                        var reference = V(PdfKind.Ref);
                        reference.RefNumber = (int)number;
                        return reference;
                    }
                }
            }
            var num = V(PdfKind.Number); num.Number = number; return num;
        }
        var kw = V(PdfKind.Keyword); kw.Text = token; return kw;
    }

    // ---- objects

    public PdfObject ObjectAt(long offset)
    {
        if (offset < 0 || offset >= b.Length) throw new PdfFormatException("an object is outside the file");
        var p = (int)offset;
        var n = Parse(b, ref p);
        var g = Parse(b, ref p);
        var kw = Parse(b, ref p);
        if (!n.IsInt || !g.IsInt || kw is not { Kind: PdfKind.Keyword, Text: "obj" }) throw new PdfFormatException($"no object at {offset}");
        p = Skip(b, p);
        var bodyStart = p;
        var value = Parse(b, ref p);
        var bodyEnd = p;
        p = Skip(b, p);
        (int, int)? stream = null;
        if (value.Kind == PdfKind.Dict && StartsWith(b, p, "stream"))
        {
            var start = p + 6;
            if (start < b.Length && b[start] == '\r') start++;
            if (start < b.Length && b[start] == '\n') start++;
            var length = IntValue(value.Get("Length"));
            int end;
            if (length is { } l && l >= 0 && start + l <= b.Length && EndstreamAt(start + l)) end = start + l;
            else
            {
                var e = IndexOf("endstream", start);
                if (e < 0) throw new PdfFormatException("a stream has no end");
                end = e;
                while (end > start && b[end - 1] is 10 or 13) end--;
            }
            stream = (start, end);
            bodyEnd = end;
        }
        return new PdfObject((int)n.Number, (int)g.Number, value, bodyStart, bodyEnd, stream);
    }

    bool EndstreamAt(int p)
    {
        while (p < b.Length && White(b[p])) p++;
        return StartsWith(b, p, "endstream");
    }

    int IndexOf(string s, int from) => from >= b.Length ? -1 : b.AsSpan(from).IndexOf(Encoding.ASCII.GetBytes(s)) is var i and >= 0 ? from + i : -1;

    // Objects being read right now: a stream whose /Length points back to itself (or a longer loop) would otherwise
    // read itself forever and overflow the stack, which no catch can stop.
    readonly HashSet<int> reading = new();

    public PdfValue? Get(int number)
    {
        if (reading.Count >= 32 || !reading.Add(number)) return null;
        try
        {
            if (Offsets.TryGetValue(number, out var e) && e is { } at) return ObjectAt(at.Offset).Value;
            if (Packed.TryGetValue(number, out var packed))
            {
                var (index, data) = ObjectStream(packed.Stream);
                if (packed.Index >= index.Count) return null;
                var p = index[packed.Index].Offset;
                return Parse(data, ref p);
            }
        }
        catch (Exception x) when (x is PdfFormatException or IndexOutOfRangeException or ArgumentException) { }
        finally { reading.Remove(number); }
        return null;
    }

    public PdfValue? Resolve(PdfValue? v) => v is { Kind: PdfKind.Ref } ? Get(v.RefNumber) : v;

    public int? IntValue(PdfValue? v) => Resolve(v) is { IsInt: true } x ? (int)x.Number : null;

    (List<(int Number, int Offset)> Index, byte[] Data) ObjectStream(int number)
    {
        if (objectStreams.TryGetValue(number, out var known)) return known;
        objectStreams[number] = (new(), Array.Empty<byte>());  // a stream that names itself ends here
        if (Offsets.GetValueOrDefault(number) is not { } at) return objectStreams[number];
        var obj = ObjectAt(at.Offset);
        if (obj.Stream is not { } span) return objectStreams[number];
        var data = Decode(obj.Value, b.AsSpan(span.Start, span.End - span.Start).ToArray()) ?? Array.Empty<byte>();
        var count = IntValue(obj.Value.Get("N")) ?? 0;
        var first = IntValue(obj.Value.Get("First")) ?? 0;
        var index = new List<(int, int)>();
        var p = 0;
        for (var i = 0; i < count; i++)
        {
            var a = Parse(data, ref p);
            var o = Parse(data, ref p);
            index.Add(((int)a.Number, first + (int)o.Number));
        }
        return objectStreams[number] = (index, data);
    }

    // ---- cross-reference data

    PdfValue? ReadXref()
    {
        var at = b.AsSpan().LastIndexOf("startxref"u8);
        if (at < 0) throw new PdfFormatException("no startxref");
        var p = at + 9;
        var offset = Parse(b, ref p);
        if (!offset.IsInt) throw new PdfFormatException("bad startxref");
        PdfValue? first = null;
        var seen = new HashSet<long>();
        long? next = (long)offset.Number;
        while (next is { } pos && pos >= 0 && pos < b.Length && seen.Add(pos))
        {
            var trailer = ReadSection((int)pos, true);
            first ??= trailer;
            next = IntValue(trailer.Get("Prev"));
        }
        return first;
    }

    void Add(int n, (long, int)? at) { if (!Offsets.ContainsKey(n) && !Packed.ContainsKey(n)) Offsets[n] = at; }

    PdfValue ReadSection(int pos, bool hybrid, bool fillFree = false)
    {
        var p = Skip(b, pos);
        if (StartsWith(b, p, "xref"))
        {
            p += 4;
            while (true)
            {
                p = Skip(b, p);
                if (StartsWith(b, p, "trailer")) { p += 7; break; }
                var first = Parse(b, ref p);
                var count = Parse(b, ref p);
                if (!first.IsInt || !count.IsInt) throw new PdfFormatException("bad cross-reference table");
                p = Skip(b, p);
                for (var i = 0; i < (int)count.Number; i++)
                {
                    var line = Encoding.ASCII.GetString(b, p, Math.Min(20, b.Length - p));
                    if (line.Length < 18 || !long.TryParse(line[..10], out var off) || !int.TryParse(line.Substring(11, 5), out var gen))
                        throw new PdfFormatException("bad cross-reference entry");
                    var n = (int)first.Number + i;
                    if (line[17] == 'n') Add(n, (off, gen)); else Add(n, null);
                    p += 20;
                    // Some writers end entries with one byte instead of two.
                    if (p - 1 < b.Length && b[p - 1] is not (10 or 13 or 32)) p--;
                }
            }
            var trailer = Parse(b, ref p);
            // A hybrid file: objects packed in object streams are "free" in the table and listed in this stream.
            if (hybrid && IntValue(trailer.Get("XRefStm")) is { } stm)
                try { ReadSection(stm, false, true); } catch (PdfFormatException) { }
            return trailer;
        }
        // A cross-reference stream.
        var obj = ObjectAt(pos);
        if (obj.Value.Get("Type") is not { Kind: PdfKind.Name, Text: "XRef" } || obj.Stream is not { } span)
            throw new PdfFormatException("not a cross-reference stream");
        var d = obj.Value;
        var data = Decode(d, b.AsSpan(span.Start, span.End - span.Start).ToArray()) ?? throw new PdfFormatException("bad cross-reference stream");
        var w = (Resolve(d.Get("W"))?.Elements ?? throw new PdfFormatException("no /W")).Select(x => (int)x.Number).ToArray();
        if (w.Length != 3 || w.Any(x => x is < 0 or > 8)) throw new PdfFormatException("bad /W");
        var size = IntValue(d.Get("Size")) ?? 0;
        var idx = Resolve(d.Get("Index"))?.Elements?.Select(x => (int)x.Number).ToArray() ?? new[] { 0, size };
        var step = w.Sum();
        var r = 0;
        long Field(int at, int len) { long v = 0; for (var k = 0; k < len; k++) v = v << 8 | data[at + k]; return v; }
        for (var k = 0; k + 1 < idx.Length; k += 2)
            for (var n = idx[k]; n < idx[k] + idx[k + 1] && r + step <= data.Length; n++, r += step)
            {
                var type = w[0] == 0 ? 1 : Field(r, w[0]);
                var f1 = Field(r + w[0], w[1]);
                var f2 = Field(r + w[0] + w[1], w[2]);
                if (Packed.ContainsKey(n) || (Offsets.TryGetValue(n, out var had) && (had != null || !fillFree || type == 0))) continue;
                if (type == 1) Offsets[n] = (f1, (int)f2);
                else if (type == 2) { Offsets.Remove(n); Packed[n] = ((int)f1, (int)f2); }
                else Offsets[n] = null;
            }
        return d;
    }

    /// <summary>Damaged cross-reference data: every "n g obj" in the file (the last of each number wins).</summary>
    PdfValue Rebuild()
    {
        Offsets.Clear(); Packed.Clear(); objectStreams.Clear();
        PdfValue? trailer = null;
        var objRegex = new System.Text.RegularExpressions.Regex(@"(?<![0-9])(\d+)[ \t\r\n]+(\d+)[ \t\r\n]+obj\b");
        var text = Encoding.Latin1.GetString(b);
        foreach (System.Text.RegularExpressions.Match m in objRegex.Matches(text))
            if (int.TryParse(m.Groups[1].Value, out var n) && int.TryParse(m.Groups[2].Value, out var g)) Offsets[n] = (m.Index, g);
        for (var i = text.IndexOf("trailer", StringComparison.Ordinal); i >= 0; i = text.IndexOf("trailer", i + 7, StringComparison.Ordinal))
        {
            try { var p = i + 7; var t = Parse(b, ref p); if (t.Kind == PdfKind.Dict && t.Get("Root") != null) trailer = t; }
            catch (PdfFormatException) { }
        }
        foreach (var (n, e) in Offsets.ToList())
        {
            if (e is not { } at) continue;
            try
            {
                var obj = ObjectAt(at.Offset);
                var type = obj.Value.Get("Type");
                if (type is { Text: "XRef" } && obj.Value.Get("Root") != null) trailer = obj.Value;
                if (type is { Text: "ObjStm" })
                {
                    var (index, _) = ObjectStream(n);
                    for (var k = 0; k < index.Count; k++) Packed.TryAdd(index[k].Number, (n, k));
                }
            }
            catch (PdfFormatException) { }
        }
        if (trailer == null)
            foreach (var n in Offsets.Keys)
                if (Get(n) is { Kind: PdfKind.Dict } v && v.Get("Type") is { Text: "Catalog" })
                {
                    var raw = Encoding.ASCII.GetBytes($"<< /Root {n} 0 R >>");
                    var p = 0;
                    trailer = Parse(raw, ref p);
                    break;
                }
        return trailer ?? throw new PdfFormatException("it has no document catalogue");
    }

    // ---- filters

    /// <summary>The stream's filter names (empty when none), or null when they can't be read.</summary>
    public List<string>? Filters(PdfValue d)
    {
        var f = Resolve(d.Get("Filter"));
        if (f == null) return new();
        if (f.Kind == PdfKind.Name) return new() { f.Text };
        if (f.Kind == PdfKind.Array && f.Elements!.All(e => e.Kind == PdfKind.Name)) return f.Elements!.Select(e => e.Text).ToList();
        return null;
    }

    /// <summary>The stream's data with its filters undone (only Flate, PNG predictors and the ASCII ones), or null.</summary>
    public byte[]? Decode(PdfValue d, byte[] data)
    {
        var names = Filters(d);
        if (names == null) return null;
        var (rest, bytes) = Unwrap(names, data);
        if (rest == null || bytes == null) return null;
        if (rest.Count == 0) return bytes;
        if (rest.Count != 1 || rest[0] is not ("FlateDecode" or "Fl")) return null;
        var parms = Resolve(d.Get("DecodeParms"));
        if (parms is { Kind: PdfKind.Array }) parms = parms.Elements!.Count > 0 ? Resolve(parms.Elements![^1]) : null;
        var raw = Inflate(bytes);
        return raw == null ? null : Unpredict(raw, parms);
    }

    public static (List<string>? Names, byte[]? Data) Unwrap(List<string> names, byte[] data)
    {
        var i = 0;
        byte[]? d = data;
        for (; i < names.Count && names[i] is "ASCII85Decode" or "A85" or "ASCIIHexDecode" or "AHx"; i++)
        {
            d = names[i] is "ASCII85Decode" or "A85" ? Ascii85(d) : AsciiHex(d);
            if (d == null) return (null, null);
        }
        return (names.Skip(i).ToList(), d);
    }

    static byte[]? Ascii85(byte[] data)
    {
        var o = new MemoryStream();
        long group = 0;
        var n = 0;
        var end = data.AsSpan().IndexOf("~>"u8);
        foreach (var c in end >= 0 ? data.AsSpan(0, end) : data)
        {
            if (White(c)) continue;
            if (c == 'z' && n == 0) { o.Write(new byte[4]); continue; }
            if (c is < 33 or > 117) return null;
            group = group * 85 + (c - 33);
            if (++n == 5)
            {
                if (group > 0xFFFFFFFF) return null;
                o.Write(new[] { (byte)(group >> 24), (byte)(group >> 16), (byte)(group >> 8), (byte)group });
                group = 0; n = 0;
            }
        }
        if (n == 1) return null;
        if (n > 0)
        {
            for (var k = n; k < 5; k++) group = group * 85 + 84;
            var bytes = new[] { (byte)(group >> 24), (byte)(group >> 16), (byte)(group >> 8), (byte)group };
            o.Write(bytes, 0, n - 1);
        }
        return o.ToArray();
    }

    static byte[]? AsciiHex(byte[] data)
    {
        var o = new List<byte>();
        int? high = null;
        foreach (var c in data)
        {
            if (c == '>') break;
            if (White(c)) continue;
            var v = c is >= (byte)'0' and <= (byte)'9' ? c - '0' : c is >= (byte)'a' and <= (byte)'f' ? c - 'a' + 10 : c is >= (byte)'A' and <= (byte)'F' ? c - 'A' + 10 : -1;
            if (v < 0) return null;
            if (high is { } h) { o.Add((byte)(h << 4 | v)); high = null; } else high = v;
        }
        if (high is { } last) o.Add((byte)(last << 4));
        return o.ToArray();
    }

    /// <summary>
    /// The most one stream may unpack to. A small file can hold a "zip bomb" that unpacks to gigabytes; such a stream
    /// is left as it is instead of filling the memory.
    /// </summary>
    public const int MaxInflated = 256 * 1024 * 1024;

    static byte[]? Inflate(byte[] data)
    {
        var o = new MemoryStream();
        try
        {
            using var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress);
            if (!Shrink.CopyAtMost(z, o, MaxInflated)) return null;
        }
        catch (InvalidDataException) { if (o.Length == 0) return null; }  // keeps what a cut-off stream had
        return o.ToArray();
    }

    /// <summary>Undoes PNG predictors (10-15). Null for TIFF predictors or bad data.</summary>
    static byte[]? Unpredict(byte[] data, PdfValue? parms)
    {
        int P(string key, int fallback) => parms?.Get(key) is { IsInt: true } v ? (int)v.Number : fallback;
        var predictor = P("Predictor", 1);
        if (predictor == 1) return data;
        if (predictor < 10) return null;
        var colours = P("Colors", 1);
        var bpc = P("BitsPerComponent", 8);
        var columns = P("Columns", 1);
        var bpp = Math.Max(1, colours * bpc / 8);
        var row = (colours * bpc * columns + 7) / 8;
        if (row <= 0) return null;
        var o = new byte[data.Length / (row + 1) * row];
        var prev = new byte[row];
        var line = new byte[row];
        for (int i = 0, r = 0; i + 1 + row <= data.Length; i += 1 + row, r++)
        {
            var f = data[i];
            Array.Copy(data, i + 1, line, 0, row);
            for (var x = 0; x < row; x++)
            {
                int a = x >= bpp ? line[x - bpp] : 0, up = prev[x], c = x >= bpp ? prev[x - bpp] : 0;
                switch (f)
                {
                    case 0: break;
                    case 1: line[x] = (byte)(line[x] + a); break;
                    case 2: line[x] = (byte)(line[x] + up); break;
                    case 3: line[x] = (byte)(line[x] + ((a + up) >> 1)); break;
                    case 4:
                        int pa = Math.Abs(up - c), pb = Math.Abs(a - c), pc = Math.Abs(a + up - 2 * c);
                        line[x] = (byte)(line[x] + (pa <= pb && pa <= pc ? a : pb <= pc ? up : c));
                        break;
                    default: return null;
                }
            }
            Array.Copy(line, 0, o, r * row, row);
            (prev, line) = (line, prev);
        }
        return o;
    }

    /// <summary>How many colour components a colour space has, when it's plain grey or RGB (directly or as ICC).</summary>
    public int? ColourCount(PdfValue? cs)
    {
        cs = Resolve(cs);
        if (cs is { Kind: PdfKind.Name })
            return cs.Text switch { "DeviceRGB" or "RGB" or "CalRGB" => 3, "DeviceGray" or "G" or "CalGray" => 1, _ => null };
        if (cs is { Kind: PdfKind.Array } && cs.Elements!.Count > 0 && cs.Elements[0].Kind == PdfKind.Name)
        {
            switch (cs.Elements[0].Text)
            {
                case "CalRGB": return 3;
                case "CalGray": return 1;
                case "ICCBased" when cs.Elements.Count > 1 && cs.Elements[1].Kind == PdfKind.Ref
                                     && Offsets.GetValueOrDefault(cs.Elements[1].RefNumber) is { } at:
                    try { return IntValue(ObjectAt(at.Offset).Value.Get("N")) is var n and (1 or 3) ? n : null; }
                    catch (PdfFormatException) { return null; }
            }
        }
        return null;
    }
}
