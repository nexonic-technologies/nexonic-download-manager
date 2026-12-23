using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Nexonic.Core;

/// <summary>What a file is, for the Converter.</summary>
public enum ConvertKind { Video, Audio, Image, Pdf, Document, Other }

/// <summary>What the Converter does with the files of one job.</summary>
public enum ConvertAction
{
    /// <summary>Into another format (Options.Format); copied without re-encoding when the streams already fit.</summary>
    Convert,
    /// <summary>
    /// Smaller file in the same format: videos, sounds and pictures at a lower quality and size (or Options.TargetSizeMB),
    /// PDFs and Office files with smaller pictures inside. Options.Quality picks how much: Best = light, Small = strong.
    /// </summary>
    Compress,
    /// <summary>The part between Options.Start and Options.End.</summary>
    Trim,
    /// <summary>Several videos or sounds, one after another, into one file.</summary>
    Join,
    /// <summary>Several PDFs into one.</summary>
    PdfMerge,
    /// <summary>The text of a PDF.</summary>
    PdfToText,
    /// <summary>Pictures, one per page, into a PDF.</summary>
    ImagesToPdf,
    /// <summary>The pictures inside a PDF, into a folder.</summary>
    PdfImages,
    /// <summary>Pictures from a video, one every Options.FrameEvery seconds, into a folder.</summary>
    Frames,
    /// <summary>A video (first file) with the sound of another file (second file) instead of its own.</summary>
    AddSound,
    /// <summary>Each page of a PDF as its own PDF, into a folder.</summary>
    PdfSplit,
    /// <summary>The pages in Options.Pages ("1-3, 5") as a new PDF.</summary>
    PdfPages,
    /// <summary>A PDF's text as a Word document, one page after another.</summary>
    PdfToWord,
    /// <summary>A PDF's tables (text in rows and columns) as an Excel sheet, one sheet per page.</summary>
    PdfToExcel,
    /// <summary>A Word, Excel, PowerPoint or OpenDocument file as a PDF (with LibreOffice or Microsoft Office).</summary>
    OfficeToPdf,
    /// <summary>The PDF without the pages in Options.Pages.</summary>
    PdfDelete,
    /// <summary>The first PDF with the other files (PDFs, pictures, text, Office files) put in after page Options.InsertAfter (0 = before the first page).</summary>
    PdfInsert,
    /// <summary>PDFs, pictures, text and Office files, in the order given, into one PDF (or one Word document when Options.Format is "docx").</summary>
    Combine,
    /// <summary>A video or sound with only the parts in Options.Parts kept (or, with Options.RemoveParts, those parts taken out), joined.</summary>
    Cut,
    /// <summary>A video or sound in pieces: every Options.SplitMinutes, or at the times in Options.SplitAt, into a folder.</summary>
    SplitMedia,
}

/// <summary>A part of a video or sound, from Start to End.</summary>
public sealed record MediaPart(TimeSpan Start, TimeSpan End);

public enum ConvertQuality { Best, Balanced, Small }

public enum ConvertState { Queued, Converting, Done, Failed, Cancelled }

/// <summary>Where a watermark goes.</summary>
public enum Corner { BottomRight, BottomLeft, TopRight, TopLeft, Center }

/// <summary>A format the Converter can make: its name ("mp4", "mp4-hevc"…), a label for menus, and what kind of file it is.</summary>
public sealed record ConvertTarget(string Format, string Label, ConvertKind Kind);

/// <summary>How to convert. Unset values keep the original (size, orientation, whole length, sound).</summary>
public sealed class ConvertOptions
{
    /// <summary>Target format ("mp4", "mp4-hevc", "mp3", "png", "docx"…), for Convert.</summary>
    public string Format { get; set; } = "";
    public ConvertQuality Quality { get; set; } = ConvertQuality.Balanced;
    public TimeSpan? Start { get; set; }
    public TimeSpan? End { get; set; }
    /// <summary>Fit within this width (pictures and videos keep their shape; never made larger).</summary>
    public int? MaxWidth { get; set; }
    /// <summary>Clockwise: 0, 90, 180 or 270.</summary>
    public int Rotate { get; set; }
    public bool FlipHorizontal { get; set; }
    public bool FlipVertical { get; set; }
    /// <summary>Pixels cut off each side, before resizing.</summary>
    public int CropLeft { get; set; }
    public int CropTop { get; set; }
    public int CropRight { get; set; }
    public int CropBottom { get; set; }
    public bool Grayscale { get; set; }
    /// <summary>Smooths the comb lines of interlaced video (TV recordings, old cameras).</summary>
    public bool Deinterlace { get; set; }
    /// <summary>Playback speed, 0.25–4 (sound keeps its pitch).</summary>
    public double Speed { get; set; } = 1;
    /// <summary>Frames per second of the result; null keeps the original.</summary>
    public int? FrameRate { get; set; }
    /// <summary>Seconds of fading in from black/silence at the start, and out at the end.</summary>
    public double FadeIn { get; set; }
    public double FadeOut { get; set; }
    /// <summary>Sound level in percent (100 = unchanged).</summary>
    public int Volume { get; set; } = 100;
    /// <summary>Evens out loudness to a standard level (EBU R128, like streaming services).</summary>
    public bool Normalize { get; set; }
    /// <summary>Leaves the sound out.</summary>
    public bool Mute { get; set; }
    /// <summary>1 = mono, 2 = stereo; null keeps the original.</summary>
    public int? Channels { get; set; }
    /// <summary>Make the result about this size (videos and sounds), by choosing the bit rate.</summary>
    public double? TargetSizeMB { get; set; }
    public string? WatermarkText { get; set; }
    /// <summary>A picture (logo) put over the video or picture.</summary>
    public string? WatermarkImage { get; set; }
    public Corner WatermarkCorner { get; set; } = Corner.BottomRight;
    /// <summary>A subtitle file (.srt, .vtt, .ass) added to the video.</summary>
    public string? Subtitles { get; set; }
    /// <summary>Draws the subtitles into the picture (always visible) instead of adding them as a track that players can turn on.</summary>
    public bool BurnSubtitles { get; set; }
    /// <summary>For Frames: one picture every this many seconds.</summary>
    public double FrameEvery { get; set; } = 1;
    /// <summary>For PdfPages and PdfDelete: which pages, like "1-3, 5, 8-". For PdfSplit: one file per range ("1-3, 4-6, 7-").</summary>
    public string? Pages { get; set; }
    /// <summary>For PdfSplit: this many pages per file (0 = by Pages, or one page per file).</summary>
    public int SplitEvery { get; set; }
    /// <summary>For PdfInsert: the page after which the other files go in (0 = at the start).</summary>
    public int InsertAfter { get; set; }
    /// <summary>For Cut: the parts to keep (or to take out, with RemoveParts).</summary>
    public List<MediaPart> Parts { get; set; } = new();
    public bool RemoveParts { get; set; }
    /// <summary>For SplitMedia: a piece every this many minutes…</summary>
    public double SplitMinutes { get; set; }
    /// <summary>…or pieces starting at these times ("1:30, 5:00").</summary>
    public string? SplitAt { get; set; }
    /// <summary>Where the result goes; null = next to the (first) original.</summary>
    public string? Folder { get; set; }

    /// <summary>A copy, so jobs made from the same choices don't share one object.</summary>
    public ConvertOptions Clone()
    {
        var c = (ConvertOptions)MemberwiseClone();
        c.Parts = Parts.ToList();
        return c;
    }
}

/// <summary>What ffmpeg reports about a media file.</summary>
public sealed record MediaInfo(TimeSpan? Duration, string? VideoCodec, string? AudioCodec, int Width, int Height)
{
    public bool HasVideo => VideoCodec != null;
    public bool HasAudio => AudioCodec != null;
    /// <summary>Pictures per second, as ffmpeg writes it for a filter ("25", "30000/1001"), or null.</summary>
    public string? FrameRate { get; init; }
}

/// <summary>One subtitle: when it shows and its text (lines separated by \n).</summary>
public sealed record SubtitleCue(TimeSpan Start, TimeSpan End, string Text);

/// <summary>A conversion that could not be done; the message is shown to the person.</summary>
public sealed class ConvertException(string message) : Exception(message);

/// <summary>
/// The built-in, offline file converter: videos, sounds and pictures through the bundled ffmpeg, PDFs with a managed
/// PDF library, Office files through LibreOffice or Microsoft Office when installed. Never changes or overwrites the
/// original: results get a new name ("name (2).mp4" when needed), and are written under a temporary name first, so a
/// cancelled or failed conversion leaves nothing behind.
/// </summary>
public static class Converter
{
    static readonly Dictionary<string, ConvertKind> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = ConvertKind.Video, [".m4v"] = ConvertKind.Video, [".mkv"] = ConvertKind.Video, [".webm"] = ConvertKind.Video,
        [".mov"] = ConvertKind.Video, [".avi"] = ConvertKind.Video, [".wmv"] = ConvertKind.Video, [".flv"] = ConvertKind.Video,
        [".mpg"] = ConvertKind.Video, [".mpeg"] = ConvertKind.Video, [".ts"] = ConvertKind.Video, [".m2ts"] = ConvertKind.Video,
        [".mts"] = ConvertKind.Video, [".3gp"] = ConvertKind.Video, [".ogv"] = ConvertKind.Video, [".asf"] = ConvertKind.Video,
        [".vob"] = ConvertKind.Video,
        [".mp3"] = ConvertKind.Audio, [".m4a"] = ConvertKind.Audio, [".aac"] = ConvertKind.Audio, [".wav"] = ConvertKind.Audio,
        [".flac"] = ConvertKind.Audio, [".ogg"] = ConvertKind.Audio, [".oga"] = ConvertKind.Audio, [".opus"] = ConvertKind.Audio,
        [".wma"] = ConvertKind.Audio, [".aiff"] = ConvertKind.Audio, [".aif"] = ConvertKind.Audio, [".mka"] = ConvertKind.Audio,
        [".ac3"] = ConvertKind.Audio, [".m4r"] = ConvertKind.Audio, [".m4b"] = ConvertKind.Audio,
        [".jpg"] = ConvertKind.Image, [".jpeg"] = ConvertKind.Image, [".png"] = ConvertKind.Image, [".webp"] = ConvertKind.Image,
        [".bmp"] = ConvertKind.Image, [".gif"] = ConvertKind.Image, [".tif"] = ConvertKind.Image, [".tiff"] = ConvertKind.Image,
        [".ico"] = ConvertKind.Image,
        [".pdf"] = ConvertKind.Pdf,
        [".doc"] = ConvertKind.Document, [".docx"] = ConvertKind.Document, [".odt"] = ConvertKind.Document, [".rtf"] = ConvertKind.Document,
        [".xls"] = ConvertKind.Document, [".xlsx"] = ConvertKind.Document, [".ods"] = ConvertKind.Document, [".csv"] = ConvertKind.Document,
        [".ppt"] = ConvertKind.Document, [".pptx"] = ConvertKind.Document, [".odp"] = ConvertKind.Document,
        [".txt"] = ConvertKind.Document,
    };

    public static ConvertKind KindOf(string path) => Kinds.TryGetValue(Path.GetExtension(path), out var k) ? k : ConvertKind.Other;

    static readonly ConvertTarget[] VideoTargets =
    {
        new("mp4", "MP4 video", ConvertKind.Video), new("mp4-hevc", "MP4 video, H.265 (smaller)", ConvertKind.Video),
        new("mkv", "MKV video", ConvertKind.Video), new("webm", "WebM video", ConvertKind.Video),
        new("mov", "MOV video", ConvertKind.Video), new("avi", "AVI video", ConvertKind.Video),
        new("wmv", "WMV video", ConvertKind.Video), new("flv", "FLV video", ConvertKind.Video),
        new("3gp", "3GP video (old phones)", ConvertKind.Video), new("gif", "Animated GIF", ConvertKind.Image),
    };
    static readonly ConvertTarget[] AudioTargets =
    {
        new("mp3", "MP3 sound", ConvertKind.Audio), new("m4a", "M4A sound (AAC)", ConvertKind.Audio),
        new("wav", "WAV sound", ConvertKind.Audio), new("flac", "FLAC sound (lossless)", ConvertKind.Audio),
        new("ogg", "OGG sound", ConvertKind.Audio), new("opus", "Opus sound", ConvertKind.Audio),
        new("wma", "WMA sound", ConvertKind.Audio), new("aiff", "AIFF sound", ConvertKind.Audio),
        new("ac3", "AC3 sound (surround)", ConvertKind.Audio), new("m4r", "iPhone ringtone (M4R, 40 s)", ConvertKind.Audio),
    };
    static readonly ConvertTarget[] ImageTargets =
    {
        new("jpg", "JPG picture", ConvertKind.Image), new("png", "PNG picture", ConvertKind.Image),
        new("webp", "WebP picture", ConvertKind.Image), new("bmp", "BMP picture", ConvertKind.Image),
        new("tiff", "TIFF picture", ConvertKind.Image), new("ico", "ICO icon", ConvertKind.Image),
        new("gif", "GIF picture", ConvertKind.Image), new("pdf", "PDF document", ConvertKind.Pdf),
    };
    static readonly ConvertTarget[] PdfTargets =
    {
        new("txt", "Text (TXT)", ConvertKind.Other), new("docx", "Word document (DOCX, text)", ConvertKind.Document),
        new("xlsx", "Excel sheet (XLSX, tables)", ConvertKind.Document),
    };
    static readonly ConvertTarget[] DocumentTargets = { new("pdf", "PDF document", ConvertKind.Pdf) };

    /// <summary>What a file of this kind can be converted into (a video also into sound only).</summary>
    public static IReadOnlyList<ConvertTarget> TargetsFor(ConvertKind kind) => kind switch
    {
        ConvertKind.Video => VideoTargets.Concat(AudioTargets).ToArray(),
        ConvertKind.Audio => AudioTargets,
        ConvertKind.Image => ImageTargets,
        ConvertKind.Pdf => PdfTargets,
        ConvertKind.Document => DocumentTargets,
        _ => Array.Empty<ConvertTarget>(),
    };

    /// <summary>Targets for this file, without its own format (a .mp3 is not offered "MP3").</summary>
    public static IReadOnlyList<ConvertTarget> TargetsFor(string path)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var same = ext switch { "jpeg" => "jpg", "tif" => "tiff", "m4v" => "mp4", "aif" => "aiff", _ => ext };
        return TargetsFor(KindOf(path)).Where(t => t.Format != same).ToList();
    }

    /// <summary>The file extension of a target format ("mp4-hevc" → "mp4").</summary>
    public static string Extension(string format) => format.ToLowerInvariant() switch { "mp4-hevc" => "mp4", "jpeg" => "jpg", "tif" => "tiff", var f => f };

    /// <summary>A path for the result that does not exist yet and is never the original: "name.ext", else "name (2).ext"…</summary>
    public static string OutputPath(string input, string extension, string? folder = null, string? suffix = null)
    {
        var dir = string.IsNullOrEmpty(folder) ? Path.GetDirectoryName(Path.GetFullPath(input)) ?? "." : folder;
        var stem = Path.GetFileNameWithoutExtension(input) + (string.IsNullOrEmpty(suffix) ? "" : " " + suffix);
        var ext = extension.TrimStart('.');
        string Name(string s) => ext.Length == 0 ? s : $"{s}.{ext}";
        var path = Path.Combine(dir, Name(stem));
        var original = Path.GetFullPath(input);
        for (var n = 2; File.Exists(path) || Directory.Exists(path) || string.Equals(Path.GetFullPath(path), original, StringComparison.OrdinalIgnoreCase); n++)
            path = Path.Combine(dir, Name($"{stem} ({n})"));
        return path;
    }

    /// <summary>
    /// Moves a finished result to the first free name <paramref name="pick"/> gives. The name is claimed atomically first
    /// (created only if no file has it), so two conversions finishing at once ("song.mp4" and "song.webm" to MP3) never
    /// write the same file; the second gets "song (2).mp3". Folder results are moved the same way.
    /// </summary>
    public static string MoveToFreeName(string source, Func<string> pick)
    {
        var folder = Directory.Exists(source);
        for (var tries = 0; ; tries++)
        {
            var target = pick();
            try
            {
                if (folder) { Directory.Move(source, target); return target; }
                using (new FileStream(target, FileMode.CreateNew, FileAccess.Write)) { }  // claimed: nobody else can take it now
                File.Move(source, target, overwrite: true);
                return target;
            }
            catch (IOException) when (tries < 100 && (File.Exists(target) || Directory.Exists(target))) { }  // taken meanwhile: the next name
        }
    }

    /// <summary>Page numbers from "1-3, 5, 8-" (1-based, in that order, each once), within 1..count.</summary>
    public static List<int> ParsePages(string? text, int count)
    {
        var pages = new List<int>();
        foreach (var part in (text ?? "").Split(',', ';', ' ').Select(p => p.Trim()).Where(p => p.Length > 0))
        {
            var m = Regex.Match(part, @"^(\d*)\s*-\s*(\d*)$");
            int from, to;
            if (m.Success)
            {
                // A number too big for a page is past the end (int.Parse would throw a different error).
                from = m.Groups[1].Value.Length == 0 ? 1 : int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var f) ? f : int.MaxValue;
                to = m.Groups[2].Value.Length == 0 ? count : int.TryParse(m.Groups[2].Value, CultureInfo.InvariantCulture, out var t) ? t : int.MaxValue;
            }
            else if (part.All(char.IsAsciiDigit)) from = to = int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var one) ? one : int.MaxValue;
            else throw new ConvertException($"“{part}” is not a page number or a range like 2-5");
            if (from < 1 || to > count || from > to) throw new ConvertException($"Pages {part}: this PDF has {count} pages");
            for (var p = from; p <= to; p++) if (!pages.Contains(p)) pages.Add(p);
        }
        if (pages.Count == 0) throw new ConvertException("Type which pages to keep, like 1-3, 5");
        return pages;
    }

    // ---- subtitles ----

    /// <summary>Reads SubRip (.srt), WebVTT (.vtt) and Advanced SubStation (.ass/.ssa) subtitles; formatting is dropped.</summary>
    public static List<SubtitleCue> ParseSubtitles(string content)
    {
        var cues = new List<SubtitleCue>();
        var text = content.Replace("\r\n", "\n").Replace('\r', '\n').TrimStart('﻿');
        if (Regex.IsMatch(text, @"^\[Script Info\]", RegexOptions.Multiline))
        {
            foreach (Match m in Regex.Matches(text, @"^Dialogue:\s*[^,]*,([^,]+),([^,]+),(?:[^,]*,){6}(.*)$", RegexOptions.Multiline))
            {
                if (AssTime(m.Groups[1].Value) is not { } a || AssTime(m.Groups[2].Value) is not { } b) continue;
                var line = Regex.Replace(m.Groups[3].Value, @"\{[^}]*\}", "").Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " ").Trim();
                if (line.Length > 0 && b > a) cues.Add(new SubtitleCue(a, b, line));
            }
            return cues.OrderBy(c => c.Start).ToList();
        }
        var timing = new Regex(@"^\s*((?:[0-9]+:)?[0-9]{1,2}:[0-9]{2}[,.][0-9]{1,3})\s*-->\s*((?:[0-9]+:)?[0-9]{1,2}:[0-9]{2}[,.][0-9]{1,3})");
        foreach (var block in Regex.Split(text, @"\n\s*\n"))
        {
            var lines = block.Split('\n').ToList();
            var at = lines.FindIndex(l => timing.IsMatch(l));
            if (at < 0) continue;
            var t = timing.Match(lines[at]);
            if (SrtTime(t.Groups[1].Value) is not { } a || SrtTime(t.Groups[2].Value) is not { } b) continue;
            var body = string.Join("\n", lines.Skip(at + 1).Select(l => Regex.Replace(l, @"<[^>]*>", "").Trim()).Where(l => l.Length > 0));
            if (body.Length > 0 && b > a) cues.Add(new SubtitleCue(a, b, body));
        }
        return cues.OrderBy(c => c.Start).ToList();

        // A time too big to be real (hours with many digits) is skipped instead of failing the whole file.
        static TimeSpan? SrtTime(string s)
        {
            var p = s.Replace(',', '.').Split(':');
            var h = 0;
            if (p.Length == 3 && !int.TryParse(p[0], CultureInfo.InvariantCulture, out h)) return null;
            if (!int.TryParse(p[^2], CultureInfo.InvariantCulture, out var m)) return null;
            return double.TryParse(p[^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var sec) ? Clock(h, m, sec) : null;
        }
        static TimeSpan? AssTime(string s)
        {
            var m = Regex.Match(s.Trim(), @"^([0-9]+):([0-9]{2}):([0-9]{2}(?:\.[0-9]+)?)$");
            return m.Success && int.TryParse(m.Groups[1].Value, CultureInfo.InvariantCulture, out var h)
                   ? Clock(h, int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture))
                   : null;
        }
    }

    /// <summary>Hours, minutes and seconds as a time, or null past ten thousand hours (a broken file, not a real time).</summary>
    static TimeSpan? Clock(long hours, long minutes, double seconds)
    {
        var total = hours * 3600.0 + minutes * 60.0 + seconds;
        return double.IsFinite(total) && total >= 0 && total < 36_000_000 ? TimeSpan.FromSeconds(total) : null;
    }

    // ---- ffmpeg ----

    /// <summary>Which encoders an ffmpeg has (from "ffmpeg -encoders"), so the best available one is chosen.</summary>
    public sealed class Encoders(IEnumerable<string> names)
    {
        readonly HashSet<string> set = new(names, StringComparer.OrdinalIgnoreCase);
        public bool Has(string name) => set.Contains(name);

        /// <summary>The same list without one encoder (to try the next one when the computer's own encoder fails).</summary>
        public Encoders Without(string name) => new(set.Where(n => !string.Equals(n, name, StringComparison.OrdinalIgnoreCase)));

        /// <summary>Encoders listed by "ffmpeg -encoders" (lines like " V....D libx264  …").</summary>
        public static Encoders Parse(string listing) => new(listing.Split('\n')
            .Select(l => Regex.Match(l, @"^\s*[VAS][F.][S.][X.][B.][D.]\s+(\S+)"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value));

        /// <summary>
        /// H.264 when this ffmpeg has one: the computer's own encoder first (Windows, Mac), then those of a system ffmpeg
        /// (Linux), else the older MPEG-4 Part 2.
        /// </summary>
        public string MainVideo => new[] { "h264_mf", "h264_videotoolbox", "libx264", "libopenh264" }.FirstOrDefault(Has) ?? "mpeg4";

        public bool HasH264 => MainVideo != "mpeg4";

        /// <summary>An H.265 encoder, or null when there is none.</summary>
        public string? Hevc => new[] { "hevc_mf", "hevc_videotoolbox", "libx265" }.FirstOrDefault(Has);
    }

    static readonly Dictionary<string, Encoders> encoderCache = new();

    public static async Task<Encoders> EncodersOfAsync(string ffmpeg, CancellationToken ct = default)
    {
        lock (encoderCache) if (encoderCache.TryGetValue(ffmpeg, out var known)) return known;
        var (_, output, _) = await RunAsync(ffmpeg, new[] { "-hide_banner", "-encoders" }, null, ct);
        var found = Encoders.Parse(output);
        lock (encoderCache) encoderCache[ffmpeg] = found;
        return found;
    }

    /// <summary>
    /// Other ffmpeg programs on this computer (the PATH and the usual places): on Linux a system ffmpeg usually has an
    /// H.264 and H.265 encoder that the bundled one leaves out, so it is used for those formats when there is one.
    /// </summary>
    public static IEnumerable<string> OtherFfmpegs(string? bundled)
    {
        var name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).ToList();
        if (!OperatingSystem.IsWindows()) dirs.AddRange(new[] { "/usr/bin", "/usr/local/bin", "/opt/homebrew/bin", "/snap/bin" });
        var seen = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        if (bundled != null) seen.Add(Path.GetFullPath(bundled));
        foreach (var d in dirs)
        {
            string path;
            try { path = Path.GetFullPath(Path.Combine(d, name)); } catch (ArgumentException) { continue; }
            if (seen.Add(path) && File.Exists(path)) yield return path;
        }
    }

    /// <summary>Reads what ffmpeg says about a file (its length, codecs and picture size).</summary>
    public static MediaInfo ParseInfo(string ffmpegOutput)
    {
        TimeSpan? duration = null;
        var d = Regex.Match(ffmpegOutput, @"Duration: (\d+):(\d{2}):(\d{2}(?:\.\d+)?)");
        if (d.Success && long.TryParse(d.Groups[1].Value, CultureInfo.InvariantCulture, out var hours))
            duration = Clock(hours, int.Parse(d.Groups[2].Value, CultureInfo.InvariantCulture), double.Parse(d.Groups[3].Value, CultureInfo.InvariantCulture));
        var v = Regex.Match(ffmpegOutput, @"Stream #\S+.*?: Video: ([A-Za-z0-9_]+)[^\n]*?, (\d{1,5})x(\d{1,5})");
        var a = Regex.Match(ffmpegOutput, @"Stream #\S+.*?: Audio: ([A-Za-z0-9_]+)");
        return new MediaInfo(duration, v.Success ? v.Groups[1].Value : null, a.Success ? a.Groups[1].Value : null,
            v.Success ? int.Parse(v.Groups[2].Value, CultureInfo.InvariantCulture) : 0,
            v.Success ? int.Parse(v.Groups[3].Value, CultureInfo.InvariantCulture) : 0) { FrameRate = ParseRate(ffmpegOutput) };
    }

    static string? ParseRate(string ffmpegOutput)
    {
        var m = Regex.Match(ffmpegOutput, @"Stream #\S+.*?: Video: [^\n]*?, (\d+(?:\.\d+)?) fps");
        if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) || fps is < 1 or > 240) return null;
        // 23.98, 29.97 and 59.94 are 24, 30 and 60 pictures in 1.001 seconds.
        var whole = Math.Ceiling(fps);
        return Math.Abs(fps - whole / 1.001) < 0.01 && fps != whole ? $"{whole * 1000}/1001" : Num(fps);
    }

    public static async Task<MediaInfo> ProbeAsync(string ffmpeg, string input, CancellationToken ct = default)
    {
        // "ffmpeg -i file" with no output describes the file and ends with an error by design.
        var (_, _, error) = await RunAsync(ffmpeg, new[] { "-hide_banner", "-nostdin", "-i", FileArg(input) }, null, ct);
        return ParseInfo(error);
    }

    /// <summary>The time written so far, from one line of "-progress pipe:1" (out_time_us / out_time_ms, both microseconds).</summary>
    public static TimeSpan? ParseProgress(string line)
    {
        var m = Regex.Match(line, @"^out_time_(?:us|ms)=(\d+)\s*$");
        return m.Success && long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var us) ? TimeSpan.FromTicks(us * 10) : null;
    }

    /// <summary>
    /// A path for ffmpeg: "file:" keeps a name like "x|y" or "http:…" from being read as anything but a local file,
    /// and an absolute path never starts with "-" (so it can't be taken for an option).
    /// </summary>
    public static string FileArg(string path) => "file:" + Path.GetFullPath(path);

    static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    static string Seconds(TimeSpan t) => Num(t.TotalSeconds);

    static readonly string[] Muxable = { "mp4", "mkv", "webm", "mov", "avi", "wmv", "flv", "3gp" };
    static readonly string[] SoundFormats = { "mp3", "m4a", "wav", "flac", "ogg", "opus", "wma", "aiff", "ac3", "m4r" };
    static readonly string[] PictureFormats = { "jpg", "png", "webp", "bmp", "tiff", "ico" };

    static bool CanCopyVideo(string format, MediaInfo info) => format switch
    {
        "mp4" => info.VideoCodec is "h264" or "hevc" or "mpeg4" or "av1",
        "mov" => info.VideoCodec is "h264" or "hevc" or "mpeg4",  // QuickTime files hold no AV1
        "mkv" => true,
        "webm" => info.VideoCodec is "vp8" or "vp9" or "av1",
        _ => false,
    };
    static bool CanCopyAudio(string format, MediaInfo info) => format switch
    {
        "mp4" or "m4a" => info.AudioCodec is "aac" or "mp3" or "alac" or "opus" or "ac3" or "eac3",
        "mov" => info.AudioCodec is "aac" or "mp3" or "alac" or "ac3" or "eac3",  // …and no Opus
        "mkv" => info.AudioCodec is not ("adpcm_ima_qt" or "adpcm_swf" or "nellymoser" or "amr_nb" or "amr_wb" or "pcm_dvd"),  // no place for these
        "webm" => info.AudioCodec is "opus" or "vorbis",
        _ => false,
    };
    /// <summary>Recordings without an index, where a jump to a time isn't exact.</summary>
    static readonly string[] NoIndex = { ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".vob" };

    static bool CanCopy(string format, MediaInfo info) =>
        (!info.HasVideo || CanCopyVideo(format, info)) && (!info.HasAudio || CanCopyAudio(format, info));

    /// <summary>The size of the picture after cropping, resizing and turning (for placing text and logos).</summary>
    static (int W, int H) FinalSize(ConvertOptions o, MediaInfo info, int? defaultMaxWidth)
    {
        double w = info.Width > 0 ? info.Width : 1280, h = info.Height > 0 ? info.Height : 720;
        w = Math.Max(16, w - o.CropLeft - o.CropRight);
        h = Math.Max(16, h - o.CropTop - o.CropBottom);
        if ((o.MaxWidth ?? defaultMaxWidth) is int max and > 0 && w > max) { h = h * max / w; w = max; }
        return (((o.Rotate % 360) + 360) % 360) is 90 or 270 ? ((int)h, (int)w) : ((int)w, (int)h);
    }

    /// <summary>Picture filters in order: smooth interlacing, crop, fit within MaxWidth (never larger), turn, flip, grey.</summary>
    static List<string> PictureFilters(ConvertOptions o, int? defaultMaxWidth = null)
    {
        var f = new List<string>();
        if (o.Deinterlace) f.Add("yadif");
        if (o.CropLeft > 0 || o.CropTop > 0 || o.CropRight > 0 || o.CropBottom > 0)
            f.Add($"crop=iw-{Math.Max(0, o.CropLeft) + Math.Max(0, o.CropRight)}:ih-{Math.Max(0, o.CropTop) + Math.Max(0, o.CropBottom)}:{Math.Max(0, o.CropLeft)}:{Math.Max(0, o.CropTop)}");
        var width = o.MaxWidth ?? defaultMaxWidth;
        if (width is > 0) f.Add($"scale='min({width},iw)':-2");
        switch (((o.Rotate % 360) + 360) % 360)
        {
            case 90: f.Add("transpose=1"); break;
            case 180: f.Add("hflip,vflip"); break;
            case 270: f.Add("transpose=2"); break;
        }
        if (o.FlipHorizontal) f.Add("hflip");
        if (o.FlipVertical) f.Add("vflip");
        if (o.Grayscale) f.Add("format=gray");
        return f;
    }

    /// <summary>
    /// Text drawn on the picture: subtitle cues and the watermark text. Their words are in files in ffmpeg's working
    /// folder ("s1.txt"…, "w.txt", the font "font.ttf"), so no text needs escaping in the filter.
    /// </summary>
    static List<string> TextFilters(ConvertOptions o, IReadOnlyList<SubtitleCue>? cues, (int W, int H) size, TimeSpan offset)
    {
        var f = new List<string>();
        if (cues != null)
        {
            var px = Math.Max(14, size.H / 18);
            for (var i = 0; i < cues.Count; i++)
            {
                var a = cues[i].Start - offset; var b = cues[i].End - offset;
                if (b <= TimeSpan.Zero) continue;
                f.Add($"drawtext=fontfile=font.ttf:textfile=s{i + 1}.txt:expansion=none:fontsize={px}:fontcolor=white:borderw={Math.Max(1, px / 12)}:bordercolor=black"
                      + $":line_spacing={px / 5}:x=(w-text_w)/2:y=h-text_h-{Math.Max(10, size.H / 14)}:enable='between(t,{Seconds(a < TimeSpan.Zero ? TimeSpan.Zero : a)},{Seconds(b)})'");
            }
        }
        if (!string.IsNullOrWhiteSpace(o.WatermarkText))
        {
            var px = Math.Max(12, size.H / 24);
            var m = Math.Max(8, size.H / 40);
            var (x, y) = Place(o.WatermarkCorner, m, "text_w", "text_h", "w", "h");
            f.Add($"drawtext=fontfile=font.ttf:textfile=w.txt:expansion=none:fontsize={px}:fontcolor=white@0.85:borderw={Math.Max(1, px / 14)}:bordercolor=black@0.6:x={x}:y={y}");
        }
        return f;
    }

    static (string X, string Y) Place(Corner c, int m, string ow, string oh, string w, string h) => c switch
    {
        Corner.TopLeft => ($"{m}", $"{m}"),
        Corner.TopRight => ($"{w}-{ow}-{m}", $"{m}"),
        Corner.BottomLeft => ($"{m}", $"{h}-{oh}-{m}"),
        Corner.Center => ($"({w}-{ow})/2", $"({h}-{oh})/2"),
        _ => ($"{w}-{ow}-{m}", $"{h}-{oh}-{m}"),
    };

    /// <summary>Speed as atempo steps (each between 0.5 and 2, so any speed from 0.25 to 4 keeps the pitch).</summary>
    static IEnumerable<string> Tempo(double speed)
    {
        var s = Math.Clamp(speed, 0.25, 4);
        while (s > 2) { yield return "atempo=2"; s /= 2; }
        while (s < 0.5) { yield return "atempo=0.5"; s /= 0.5; }
        if (Math.Abs(s - 1) > 0.001) yield return $"atempo={Num(s)}";
    }

    static List<string> SoundFilters(ConvertOptions o, TimeSpan? length)
    {
        var f = new List<string>();
        if (o.Volume is > 0 and not 100) f.Add($"volume={Num(o.Volume / 100.0)}");
        if (o.Normalize) f.Add("loudnorm=I=-16:TP=-1.5:LRA=11");
        f.AddRange(Tempo(o.Speed));
        if (o.FadeIn > 0) f.Add($"afade=t=in:st=0:d={Num(o.FadeIn)}");
        if (o.FadeOut > 0 && length is { } l && l.TotalSeconds > o.FadeOut)
            f.Add($"afade=t=out:st={Num(l.TotalSeconds - o.FadeOut)}:d={Num(o.FadeOut)}");
        return f;
    }

    /// <summary>After the picture is final: frame rate, speed and fades (in the result's own time).</summary>
    static List<string> TimeFilters(ConvertOptions o, TimeSpan? length)
    {
        var f = new List<string>();
        if (Math.Abs(o.Speed - 1) > 0.001) f.Add($"setpts=PTS/{Num(Math.Clamp(o.Speed, 0.25, 4))}");
        if (o.FrameRate is > 0) f.Add($"fps={o.FrameRate}");
        if (o.FadeIn > 0) f.Add($"fade=t=in:st=0:d={Num(o.FadeIn)}");
        if (o.FadeOut > 0 && length is { } l && l.TotalSeconds > o.FadeOut)
            f.Add($"fade=t=out:st={Num(l.TotalSeconds - o.FadeOut)}:d={Num(o.FadeOut)}");
        return f;
    }

    /// <summary>"Make smaller": the widest a video or a picture may be, from light (Best) to strong (Small).</summary>
    public static int ShrinkVideoWidth(ConvertOptions o) => o.Quality switch { ConvertQuality.Best => 1920, ConvertQuality.Small => 854, _ => 1280 };
    public static int ShrinkPictureWidth(ConvertOptions o) => o.Quality switch { ConvertQuality.Best => 2560, ConvertQuality.Small => 1280, _ => 1920 };

    static string Rate(ConvertQuality q, string best, string balanced, string small) =>
        q switch { ConvertQuality.Best => best, ConvertQuality.Small => small, _ => balanced };

    static string[] AudioCodec(string format, ConvertQuality q, Encoders enc, int? kbps = null)
    {
        string B(string best, string bal, string small) => kbps is { } k ? $"{k}k" : Rate(q, best, bal, small);
        return format switch
        {
            "mp3" or "avi" => kbps is { } k ? new[] { "-c:a", "libmp3lame", "-b:a", $"{Math.Clamp(k, 32, 320)}k" }
                                            : new[] { "-c:a", "libmp3lame", "-q:a", Rate(q, "0", "2", "6") },
            "flv" when !enc.HasH264 => new[] { "-c:a", "libmp3lame", "-ar", "44100", "-b:a", B("192k", "128k", "96k") },
            "m4a" or "m4r" or "mp4" or "mov" or "mkv" or "3gp" or "flv" => new[] { "-c:a", "aac", "-b:a", B("256k", "160k", "96k") },
            "wav" => new[] { "-c:a", "pcm_s16le" },
            "aiff" => new[] { "-c:a", "pcm_s16be" },
            "flac" => new[] { "-c:a", "flac" },
            "wma" or "wmv" => new[] { "-c:a", "wmav2", "-b:a", B("192k", "128k", "64k") },
            "ac3" => new[] { "-c:a", "ac3", "-b:a", B("448k", "384k", "192k") },
            // ffmpeg's own Vorbis and Opus encoders (no extra libraries): marked experimental by ffmpeg, they work well at these rates.
            "ogg" => kbps is { } v ? new[] { "-c:a", "vorbis", "-strict", "-2", "-ac", "2", "-b:a", $"{Math.Clamp(v, 64, 320)}k" }
                                    : new[] { "-c:a", "vorbis", "-strict", "-2", "-ac", "2", "-q:a", Rate(q, "8", "5", "3") },
            "opus" or "webm" => new[] { "-c:a", "opus", "-strict", "-2", "-ar", "48000", "-ac", "2", "-b:a", B("192k", "128k", "64k") },
            _ => throw new ConvertException($"Sound can't be saved as {format.ToUpperInvariant()}"),
        };
    }

    static string[] VideoCodec(string format, bool hevc, ConvertQuality q, Encoders enc, int? kbps)
    {
        string[] Bitrate(int k) => new[] { "-b:v", $"{k}k", "-maxrate", $"{k * 3 / 2}k", "-bufsize", $"{k * 2}k" };
        var rate = Rate(q, "8M", "4M", "1500k");
        if (hevc)
        {
            var h = enc.Hevc ?? throw new ConvertException(OperatingSystem.IsWindows()
                ? "This computer has no H.265 encoder. Install “HEVC Video Extensions” from the Microsoft Store, or choose MP4 (H.264)."
                : "No H.265 encoder found. Install ffmpeg from your system's software center, or choose MP4.");
            var head = new[] { "-c:v", h, "-tag:v", "hvc1" };
            return h switch
            {
                "libx265" => head.Concat(kbps is { } k1 ? Bitrate(k1) : new[] { "-crf", Rate(q, "22", "26", "30") }).Concat(new[] { "-preset", "medium", "-pix_fmt", "yuv420p" }).ToArray(),
                _ => head.Concat(kbps is { } k2 ? Bitrate(k2) : new[] { "-b:v", Rate(q, "5M", "2500k", "1M") }).Concat(new[] { "-pix_fmt", h == "hevc_mf" ? "nv12" : "yuv420p" }).ToArray(),
            };
        }
        switch (format)
        {
            case "webm":
                return new[] { "-c:v", "libvpx-vp9" }.Concat(kbps is { } k ? Bitrate(k) : new[] { "-b:v", "0", "-crf", Rate(q, "28", "33", "40") })
                    .Concat(new[] { "-row-mt", "1", "-deadline", "good", "-cpu-used", "4", "-pix_fmt", "yuv420p" }).ToArray();
            case "avi":
                return new[] { "-c:v", "mpeg4", "-vtag", "xvid" }.Concat(kbps is { } ka ? Bitrate(ka) : new[] { "-q:v", Rate(q, "2", "4", "7") })
                    .Concat(new[] { "-pix_fmt", "yuv420p" }).ToArray();
            case "wmv":
                return new[] { "-c:v", "wmv2", "-b:v", kbps is { } kw ? $"{kw}k" : rate, "-pix_fmt", "yuv420p" };
            case "flv" when !enc.HasH264:
                return new[] { "-c:v", "flv" }.Concat(kbps is { } kf ? Bitrate(kf) : new[] { "-q:v", Rate(q, "2", "5", "9") })
                    .Concat(new[] { "-pix_fmt", "yuv420p" }).ToArray();
        }
        var main = enc.MainVideo;
        return main switch
        {
            "libx264" => new[] { "-c:v", "libx264", "-preset", "medium" }.Concat(kbps is { } kx ? Bitrate(kx) : new[] { "-crf", Rate(q, "18", "22", "28") })
                .Concat(new[] { "-pix_fmt", "yuv420p" }).ToArray(),
            "mpeg4" => new[] { "-c:v", "mpeg4" }.Concat(kbps is { } km ? Bitrate(km) : new[] { "-q:v", Rate(q, "2", "4", "7") })
                .Concat(new[] { "-pix_fmt", "yuv420p" }).ToArray(),
            "libopenh264" => new[] { "-c:v", "libopenh264", "-b:v", kbps is { } ko ? $"{ko}k" : rate, "-pix_fmt", "yuv420p" },
            _ => new[] { "-c:v", main }.Concat(kbps is { } kh ? Bitrate(kh) : new[] { "-b:v", rate })
                .Concat(new[] { "-pix_fmt", main == "h264_videotoolbox" ? "yuv420p" : "nv12" }).ToArray(),
        };
    }

    /// <summary>Bit rates (kbit/s) that make a result of about TargetSizeMB: (video, sound).</summary>
    public static (int Video, int Audio)? BitratesFor(double? targetMB, TimeSpan? length, bool hasVideo, bool hasAudio)
    {
        if (targetMB is not > 0 || length is not { TotalSeconds: > 0.5 } l) return null;
        var total = targetMB.Value * 8 * 1024 * 1024 / 1000 / l.TotalSeconds * 0.96;  // a little room for the container
        if (!hasVideo) return (0, (int)Math.Clamp(total, 32, 320));
        var audio = !hasAudio ? 0 : total < 400 ? 64 : total < 1500 ? 96 : 128;
        return ((int)Math.Max(80, total - audio), audio);
    }

    /// <summary>
    /// The ffmpeg command for a media job: progress on standard output ("-progress pipe:1"), never overwriting ("-n"),
    /// every path as its own argument (no shell, no quoting). <paramref name="infos"/> are the inputs' details (from
    /// ProbeAsync), used to copy streams that already fit and to size joined videos alike. Burned subtitles and a
    /// watermark text are read from files in ffmpeg's working folder (see TextFilters).
    /// </summary>
    public static List<string> FfmpegArguments(ConvertAction action, IReadOnlyList<string> inputs, string output, ConvertOptions o,
        Encoders enc, IReadOnlyList<MediaInfo> infos, IReadOnlyList<SubtitleCue>? cues = null)
    {
        if (inputs.Count == 0) throw new ConvertException("Add a file to convert");
        var format = Path.GetExtension(output).TrimStart('.').ToLowerInvariant();
        var hevc = o.Format.Equals("mp4-hevc", StringComparison.OrdinalIgnoreCase);
        var kind = KindOf(inputs[0]);
        var info = infos.Count > 0 ? infos[0] : new MediaInfo(null, null, null, 0, 0);
        var a = new List<string> { "-hide_banner", "-nostdin", "-n", "-loglevel", "error", "-progress", "pipe:1", "-nostats" };
        var logo = string.IsNullOrWhiteSpace(o.WatermarkImage) ? null : o.WatermarkImage;

        // Pictures (and a picture from a video's first frame): one frame out.
        if (action != ConvertAction.Frames && (PictureFormats.Contains(format) || (format == "gif" && kind == ConvertKind.Image)))
        {
            if (kind == ConvertKind.Image && Path.GetExtension(inputs[0]).ToLowerInvariant() is not ".gif")
                a.AddRange(new[] { "-f", "image2", "-pattern_type", "none" });  // a name with "%d" is a name, not a numbered series
            a.AddRange(new[] { "-i", FileArg(inputs[0]) });
            if (logo != null) a.AddRange(new[] { "-i", FileArg(logo) });
            var max = action == ConvertAction.Compress ? ShrinkPictureWidth(o) : (int?)null;
            var f = PictureFilters(o, max);
            f.AddRange(TextFilters(o, null, FinalSize(o, info, max), TimeSpan.Zero));
            var tail = new List<string>();
            if (format == "ico") tail.Add("scale='min(256,iw)':'min(256,ih)':force_original_aspect_ratio=decrease");
            if (format == "gif") tail.Add("split[pa][pb];[pa]palettegen[pp];[pb][pp]paletteuse");
            AddPictureGraph(a, f, tail, logo, o, FinalSize(o, info, max));
            a.AddRange(new[] { "-frames:v", "1" });
            var q = o.Quality;
            var shrink = action == ConvertAction.Compress;
            a.AddRange(format switch
            {
                "jpg" => new[] { "-c:v", "mjpeg", "-q:v", shrink ? Rate(q, "5", "10", "16") : Rate(q, "2", "4", "10"), "-pix_fmt", "yuvj420p", "-f", "image2", "-update", "1" },
                "png" => new[] { "-c:v", "png", "-f", "image2", "-update", "1" },
                "bmp" => new[] { "-c:v", "bmp", "-f", "image2", "-update", "1" },
                "tiff" => new[] { "-c:v", "tiff", "-f", "image2", "-update", "1" },
                "webp" => new[] { "-c:v", "libwebp", "-quality", shrink ? Rate(q, "75", "60", "45") : Rate(q, "92", "80", "60"), "-f", "webp" },
                "ico" => new[] { "-c:v", "png", "-pix_fmt", "rgba", "-f", "ico" },
                _ => new[] { "-f", "gif" },
            });
            a.Add(FileArg(output));
            return a;
        }

        // Several files, one after another.
        if (action == ConvertAction.Join)
        {
            if (inputs.Count < 2) throw new ConvertException("Choose at least two files to join");
            foreach (var input in inputs) a.AddRange(new[] { "-i", FileArg(input) });
            var all = Enumerable.Range(0, inputs.Count).Select(i => i < infos.Count ? infos[i] : info).ToList();
            var video = Muxable.Contains(format) && all.All(i => i.HasVideo);
            var audio = all.All(i => i.HasAudio) && !o.Mute;
            if (!video && !audio) throw new ConvertException("These files can't be joined: some have no sound and some no picture");
            var graph = new List<string>();
            var w = Math.Max(2, info.Width / 2 * 2); var h = Math.Max(2, info.Height / 2 * 2);
            var chain = "";
            for (var i = 0; i < inputs.Count; i++)
            {
                if (video)
                {
                    // Every part takes the first one's picture size (black bars where the shape differs).
                    graph.Add($"[{i}:v:0]scale={w}:{h}:force_original_aspect_ratio=decrease,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2,setsar=1,fps=30[v{i}]");
                    chain += $"[v{i}]";
                }
                if (audio) { graph.Add($"[{i}:a:0]aresample=48000,aformat=channel_layouts=stereo[a{i}]"); chain += $"[a{i}]"; }
            }
            graph.Add($"{chain}concat=n={inputs.Count}:v={(video ? 1 : 0)}:a={(audio ? 1 : 0)}{(video ? "[v]" : "")}{(audio ? "[a]" : "")}");
            a.AddRange(new[] { "-filter_complex", string.Join(";", graph) });
            var bits = BitratesFor(o.TargetSizeMB, ResultLength(action, o, all), video, audio);
            if (video) { a.AddRange(new[] { "-map", "[v]" }); a.AddRange(VideoCodec(format, hevc, o.Quality, enc, bits?.Video)); }
            if (audio) { a.AddRange(new[] { "-map", "[a]" }); a.AddRange(AudioCodec(format, o.Quality, enc, bits?.Audio)); }
            Container(a, format);
            a.Add(FileArg(output));
            return a;
        }

        // A video with the sound of another file.
        if (action == ConvertAction.AddSound)
        {
            if (inputs.Count != 2) throw new ConvertException("Choose a video and a sound file");
            var sound = infos.Count > 1 ? infos[1] : new MediaInfo(null, null, null, 0, 0);
            if (!info.HasVideo && info.Duration != null) throw new ConvertException("The first file has no picture");
            if (!sound.HasAudio && sound.Duration != null) throw new ConvertException("The second file has no sound");
            a.AddRange(new[] { "-i", FileArg(inputs[0]), "-i", FileArg(inputs[1]), "-map", "0:v:0", "-map", "1:a:0" });
            a.AddRange(CanCopyVideo(format, info) && !hevc ? new[] { "-c:v", "copy" } : VideoCodec(format, hevc, o.Quality, enc, null));
            a.AddRange(CanCopyAudio(format, sound) ? new[] { "-c:a", "copy" } : AudioCodec(format, o.Quality, enc));
            a.Add("-shortest");
            Container(a, format);
            a.Add(FileArg(output));
            return a;
        }

        // One file: the whole of it or a part, converted, compressed or copied.
        var trimmed = o.Start is { } || o.End is { };
        // Recordings (.ts, .mpg) have no index, so ffmpeg may land between two full pictures and lose the first seconds: it
        // starts a little earlier there, and what comes before the part is cut away again.
        var noIndex = NoIndex.Contains(Path.GetExtension(inputs[0]).ToLowerInvariant());
        var ahead = o.Start is { } cut && !SoundFormats.Contains(format) && noIndex
            ? TimeSpan.FromSeconds(Math.Min(cut.TotalSeconds, 12)) : TimeSpan.Zero;
        // Changing the times makes ffmpeg forget the frame rate, and the MPEG-4 encoder can't work with a recording's fine clock.
        var steady = noIndex && info.FrameRate is { } rate ? $",fps={rate}" : "";
        string[] skipPicture = [], skipSound = [];
        if (ahead > TimeSpan.Zero)
        {
            var from = Num(ahead.TotalSeconds);
            var part = $"trim=start={from}" + (o.End is { } to ? $":end={Num((to - o.Start!.Value + ahead).TotalSeconds)}" : "");
            skipPicture = [$"{part},setpts=PTS-{from}/TB{steady}"];
            skipSound = [$"a{part},asetpts=PTS-{from}/TB"];
        }
        if (o.Start is { } start && start > ahead) a.AddRange(new[] { "-ss", Seconds(start - ahead) });
        if (o.End is { } end) a.AddRange(new[] { "-to", Seconds(end) });
        if (format == "m4r" && o.End == null) a.AddRange(new[] { "-t", "40" });  // ringtones are at most 40 seconds
        // Old formats (MPEG, some AVI) leave times out that MKV and MP4 need when the video is copied as it is.
        if (Muxable.Contains(format)) a.AddRange(new[] { "-fflags", "+genpts" });
        a.AddRange(new[] { "-i", FileArg(inputs[0]) });
        var shrinking = action == ConvertAction.Compress && o.TargetSizeMB == null;
        // Making smaller: light keeps the "balanced" quality, medium and strong use the "small" one (strong also at a lower size).
        var quality = shrinking ? (o.Quality == ConvertQuality.Best ? ConvertQuality.Balanced : ConvertQuality.Small) : o.Quality;
        int? shrinkSound = shrinking && o.Quality == ConvertQuality.Small ? 64 : null;
        var length = ResultLength(action, o, infos);
        if (length is { } len && Math.Abs(o.Speed - 1) > 0.001) length = TimeSpan.FromSeconds(len.TotalSeconds / Math.Clamp(o.Speed, 0.25, 4));
        if (format == "m4r" && length is { TotalSeconds: > 40 }) length = TimeSpan.FromSeconds(40);

        if (action == ConvertAction.Frames)  // pictures from a video, into a folder (output is a numbered name: "…%04d.jpg")
        {
            var f = PictureFilters(o);
            f.Insert(0, $"fps=1/{Num(Math.Max(0.04, o.FrameEvery))}");
            f.InsertRange(0, skipPicture);
            a.AddRange(new[] { "-vf", string.Join(",", f), "-c:v", "mjpeg", "-q:v", Rate(o.Quality, "2", "3", "6"), "-pix_fmt", "yuvj420p", "-f", "image2", FileArg(output) });
            return a;
        }
        if (format == "gif")  // animated, from a video
        {
            var f = PictureFilters(o, 480);
            f.Insert(0, $"fps={(o.FrameRate is > 0 and <= 30 ? o.FrameRate : 12)}");
            f.InsertRange(0, skipPicture);
            f.AddRange(TextFilters(o, cues, FinalSize(o, info, 480), o.Start ?? TimeSpan.Zero));
            if (Math.Abs(o.Speed - 1) > 0.001) f.Add($"setpts=PTS/{Num(Math.Clamp(o.Speed, 0.25, 4))}");
            AddPictureGraph(a, f, new List<string> { "split[pa][pb];[pa]palettegen[pp];[pb][pp]paletteuse" }, null, o, FinalSize(o, info, 480));
            a.AddRange(new[] { "-an", "-loop", "0", "-f", "gif", FileArg(output) });
            return a;
        }
        if (SoundFormats.Contains(format))
        {
            if (!info.HasAudio && info.Duration != null) throw new ConvertException("This file has no sound");
            if (o.Mute) throw new ConvertException("“Remove the sound” leaves nothing to save as sound");
            a.AddRange(new[] { "-vn", "-map", "0:a:0" });
            var af = SoundFilters(o, length);
            if (af.Count > 0) a.AddRange(new[] { "-af", string.Join(",", af) });
            a.AddRange(AudioCodec(format, quality, enc, BitratesFor(o.TargetSizeMB, length, false, true)?.Audio ?? shrinkSound));
            if (o.Channels is 1 or 2) a.AddRange(new[] { "-ac", o.Channels.Value.ToString(CultureInfo.InvariantCulture) });
            a.AddRange(format switch { "m4r" => new[] { "-f", "ipod" }, "wma" => new[] { "-f", "asf" }, _ => Array.Empty<string>() });
            a.Add(FileArg(output));
            return a;
        }
        if (!Muxable.Contains(format)) throw new ConvertException($"Can't make {format.ToUpperInvariant()} from this file");

        var defaultMax = shrinking ? ShrinkVideoWidth(o) : format == "3gp" ? 640 : (int?)null;
        var size = FinalSize(o, info, defaultMax);
        var picture = PictureFilters(o, defaultMax);
        picture.InsertRange(0, skipPicture);
        var burn = cues is { Count: > 0 } && (o.BurnSubtitles || format is not ("mp4" or "mov" or "mkv" or "webm"));
        picture.AddRange(TextFilters(o, burn ? cues : null, size, o.Start ?? TimeSpan.Zero));
        var timing = TimeFilters(o, length);
        if (Math.Abs(o.Speed - 1) > 0.001 && o.FrameRate is not > 0) timing[0] += steady;
        var sounds = o.Mute ? new List<string>() : SoundFilters(o, length);
        sounds.InsertRange(0, skipSound);
        var softSubs = !string.IsNullOrWhiteSpace(o.Subtitles) && !burn;
        if (logo != null) a.AddRange(new[] { "-i", FileArg(logo) });
        if (softSubs)
        {
            // The subtitles keep to the picture when only a part is kept.
            if (o.Start is { } subsFrom) a.AddRange(new[] { "-ss", Seconds(subsFrom) });
            if (o.End is { } subsTo) a.AddRange(new[] { "-to", Seconds(subsTo) });
            a.AddRange(new[] { "-i", FileArg(o.Subtitles!) });
        }
        var subsInput = logo != null ? 2 : 1;

        // Copy the streams as they are when nothing has to change: fast and without any loss.
        var unchanged = picture.Count == 0 && timing.Count == 0 && sounds.Count == 0 && logo == null && o.TargetSizeMB == null && o.Channels == null;
        if (action == ConvertAction.Convert && !trimmed && unchanged && quality != ConvertQuality.Small && CanCopy(format, info)
            && (!hevc || info.VideoCodec == "hevc"))
        {
            a.AddRange(new[] { "-map", "0:v:0?" });
            if (!o.Mute) a.AddRange(new[] { "-map", "0:a:0?" });
            if (softSubs) a.AddRange(new[] { "-map", $"{subsInput}:s:0" });
            a.AddRange(new[] { "-c", "copy" });
            if (o.Mute) a.Add("-an");
            if (hevc) a.AddRange(new[] { "-tag:v", "hvc1" });
            SubtitleCodec(a, format, softSubs);
            Container(a, format);
            a.Add(FileArg(output));
            return a;
        }

        var hasVideo = info.HasVideo || info.Duration == null;
        var hasAudio = (info.HasAudio || info.Duration == null) && !o.Mute;
        var bitrates = BitratesFor(o.TargetSizeMB, length, hasVideo, hasAudio);
        if (hasVideo)
        {
            var chain = picture.Concat(timing).ToList();
            if (logo != null || burn)
            {
                // One graph: picture filters, the logo over it, then frame rate, speed and fades.
                var g = new List<string>();
                var pre = picture.Count > 0 ? string.Join(",", picture) : "null";
                if (logo != null)
                {
                    var m = Math.Max(8, size.H / 40);
                    var (x, y) = Place(o.WatermarkCorner, m, "w", "h", "W", "H");
                    g.Add($"[0:v:0]{pre}[base]");
                    g.Add($"[1:v:0]scale={Math.Max(16, size.W / 5)}:-1,format=rgba,colorchannelmixer=aa=0.8[logo]");
                    g.Add($"[base][logo]overlay=x={x}:y={y}:eof_action=repeat{(timing.Count > 0 ? "," + string.Join(",", timing) : "")}[v]");
                }
                else g.Add($"[0:v:0]{string.Join(",", chain.DefaultIfEmpty("null"))}[v]");
                if (hasAudio) g.Add($"[0:a:0]{string.Join(",", sounds.DefaultIfEmpty("anull"))}[a]");
                a.AddRange(new[] { "-filter_complex", string.Join(";", g), "-map", "[v]" });
                if (hasAudio) a.AddRange(new[] { "-map", "[a]" });
            }
            else
            {
                a.AddRange(new[] { "-map", "0:v:0?" });
                if (hasAudio) a.AddRange(new[] { "-map", "0:a:0?" });
                if (chain.Count > 0) a.AddRange(new[] { "-vf", string.Join(",", chain) });
                if (hasAudio && sounds.Count > 0) a.AddRange(new[] { "-af", string.Join(",", sounds) });
            }
            a.AddRange(VideoCodec(format, hevc, quality, enc, bitrates?.Video));
        }
        else if (hasAudio)
        {
            a.AddRange(new[] { "-map", "0:a:0?" });
            if (sounds.Count > 0) a.AddRange(new[] { "-af", string.Join(",", sounds) });
        }
        if (softSubs) a.AddRange(new[] { "-map", $"{subsInput}:s:0" });
        if (hasAudio) a.AddRange(AudioCodec(format, quality, enc, bitrates?.Audio is > 0 ? bitrates.Value.Audio : shrinkSound));
        else a.Add("-an");
        if (hasAudio && o.Channels is 1 or 2) a.AddRange(new[] { "-ac", o.Channels.Value.ToString(CultureInfo.InvariantCulture) });
        SubtitleCodec(a, format, softSubs);
        Container(a, format);
        a.Add(FileArg(output));
        return a;
    }

    /// <summary>Picture filters for one picture or a GIF, with a logo laid over it when there is one.</summary>
    static void AddPictureGraph(List<string> a, List<string> filters, List<string> tail, string? logo, ConvertOptions o, (int W, int H) size)
    {
        if (logo == null)
        {
            var all = filters.Concat(tail).ToList();
            if (all.Count > 0) a.AddRange(new[] { "-vf", string.Join(",", all) });
            return;
        }
        var m = Math.Max(8, size.H / 40);
        var (x, y) = Place(o.WatermarkCorner, m, "w", "h", "W", "H");
        var g = $"[0:v:0]{string.Join(",", filters.DefaultIfEmpty("null"))}[base];[1:v:0]scale={Math.Max(16, size.W / 5)}:-1,format=rgba,colorchannelmixer=aa=0.8[logo];"
                + $"[base][logo]overlay=x={x}:y={y}{(tail.Count > 0 ? "," + string.Join(",", tail) : "")}[v]";
        a.AddRange(new[] { "-filter_complex", g, "-map", "[v]" });
    }

    static void SubtitleCodec(List<string> a, string format, bool soft)
    {
        if (!soft) return;
        a.AddRange(new[] { "-c:s", format switch { "mp4" or "mov" => "mov_text", "webm" => "webvtt", _ => "subrip" } });
    }

    static void Container(List<string> a, string format)
    {
        if (format is "mp4" or "mov") a.AddRange(new[] { "-movflags", "+faststart" });
        if (format == "wmv") a.AddRange(new[] { "-f", "asf" });
        if (format == "3gp") a.AddRange(new[] { "-f", "3gp" });
    }

    /// <summary>How long the result plays (for the progress bar), before any speed change.</summary>
    public static TimeSpan? ResultLength(ConvertAction action, ConvertOptions o, IReadOnlyList<MediaInfo> infos)
    {
        if (action == ConvertAction.Join) return infos.All(i => i.Duration != null) ? TimeSpan.FromTicks(infos.Sum(i => i.Duration!.Value.Ticks)) : null;
        var whole = infos.FirstOrDefault()?.Duration;
        if (whole == null) return null;
        if (action == ConvertAction.AddSound && infos.Count > 1 && infos[1].Duration is { } s && s < whole) return s;
        var from = o.Start ?? TimeSpan.Zero;
        var to = o.End is { } e && e < whole ? e : whole.Value;
        return to > from ? to - from : null;
    }

    /// <summary>A file's own format, or the closest one the Converter can write (a part of a .ts or .mpg is saved as MP4).</summary>
    static string OwnFormat(string input)
    {
        var ext = Path.GetExtension(input).TrimStart('.').ToLowerInvariant();
        return KindOf(input) switch
        {
            ConvertKind.Video => Muxable.Contains(ext) ? ext : ext == "asf" ? "wmv" : "mp4",
            ConvertKind.Audio => SoundFormats.Contains(ext) ? ext : ext switch { "aif" => "aiff", "oga" => "ogg", _ => "m4a" },
            _ => ext,
        };
    }

    /// <summary>The format a job writes and the name it is saved under (before its temporary name).</summary>
    public static (string Format, string? Suffix) ResultFormat(ConvertAction action, string input, ConvertOptions o)
    {
        var ext = Path.GetExtension(input).TrimStart('.').ToLowerInvariant();
        return action switch
        {
            ConvertAction.Compress => (KindOf(input) switch
            {
                ConvertKind.Video => Muxable.Contains(ext) ? ext : "mp4",
                ConvertKind.Audio => ext is "mp3" or "m4a" or "ogg" or "opus" ? ext : "mp3",
                ConvertKind.Image => ext is "jpg" or "jpeg" or "webp" ? (ext == "jpeg" ? "jpg" : ext) : "jpg",
                ConvertKind.Pdf => "pdf",
                ConvertKind.Document when ShrinkableDocuments.Contains(ext) => ext,
                ConvertKind.Document => throw new ConvertException("Only Word, Excel and PowerPoint files (DOCX, XLSX, PPTX) and OpenDocument files can be made smaller. Save older files in the new format first."),
                _ => throw new ConvertException("Only videos, sounds, pictures, PDFs and Office files can be made smaller"),
            }, "(small)"),
            ConvertAction.Trim => (string.IsNullOrEmpty(o.Format) ? OwnFormat(input) : Extension(o.Format), "(part)"),
            ConvertAction.Join => (string.IsNullOrEmpty(o.Format) ? (KindOf(input) == ConvertKind.Audio ? "mp3" : "mp4") : Extension(o.Format), "(joined)"),
            ConvertAction.AddSound => (string.IsNullOrEmpty(o.Format) ? (Muxable.Contains(ext) ? ext : "mp4") : Extension(o.Format), "(new sound)"),
            ConvertAction.PdfMerge => ("pdf", "(merged)"),
            ConvertAction.PdfPages => ("pdf", "(pages)"),
            ConvertAction.PdfToText => ("txt", null),
            ConvertAction.PdfToWord => ("docx", null),
            ConvertAction.PdfToExcel => ("xlsx", null),
            ConvertAction.ImagesToPdf or ConvertAction.OfficeToPdf => ("pdf", null),
            ConvertAction.PdfImages => ("", "pictures"),
            ConvertAction.PdfSplit => ("", "pages"),
            ConvertAction.Frames => ("", "frames"),
            ConvertAction.PdfDelete or ConvertAction.PdfInsert => ("pdf", "(edited)"),
            ConvertAction.Combine => (o.Format.Equals("docx", StringComparison.OrdinalIgnoreCase) ? "docx" : "pdf", "(combined)"),
            ConvertAction.Cut => (string.IsNullOrEmpty(o.Format) ? OwnFormat(input) : Extension(o.Format), "(edited)"),
            ConvertAction.SplitMedia => ("", "parts"),
            _ => (Extension(o.Format.TrimStart('.')), null),
        };
    }

    /// <summary>Office files "Make smaller" can open: their pictures are in a ZIP.</summary>
    public static readonly HashSet<string> ShrinkableDocuments = new(StringComparer.OrdinalIgnoreCase) { "docx", "xlsx", "pptx", "odt", "ods", "odp" };

    /// <summary>The task a Convert job really is, from the file and the format (a PDF "to DOCX" is PdfToWord…).</summary>
    public static ConvertAction Route(ConvertAction action, string input, string format) => (action, KindOf(input), format.ToLowerInvariant()) switch
    {
        (ConvertAction.Convert, ConvertKind.Pdf, "txt") => ConvertAction.PdfToText,
        (ConvertAction.Convert, ConvertKind.Pdf, "docx") => ConvertAction.PdfToWord,
        (ConvertAction.Convert, ConvertKind.Pdf, "xlsx") => ConvertAction.PdfToExcel,
        (ConvertAction.Convert, ConvertKind.Image, "pdf") => ConvertAction.ImagesToPdf,
        (ConvertAction.Convert, ConvertKind.Document, "pdf") => ConvertAction.OfficeToPdf,
        _ => action,
    };

    /// <summary>A font for text and subtitles drawn on videos: one the system has, with wide language coverage first.</summary>
    public static string? FindFont()
    {
        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            candidates.AddRange(new[] { "arial.ttf", "segoeui.ttf", "tahoma.ttf", "verdana.ttf" }.Select(f => Path.Combine(fonts, f)));
        }
        else if (OperatingSystem.IsMacOS())
            candidates.AddRange(new[] { "/System/Library/Fonts/Supplemental/Arial Unicode.ttf", "/System/Library/Fonts/Supplemental/Arial.ttf", "/Library/Fonts/Arial.ttf" });
        else
        {
            candidates.AddRange(new[]
            {
                "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", "/usr/share/fonts/dejavu/DejaVuSans.ttf", "/usr/share/fonts/TTF/DejaVuSans.ttf",
                "/usr/share/fonts/dejavu-sans-fonts/DejaVuSans.ttf", "/usr/share/fonts/truetype/noto/NotoSans-Regular.ttf",
                "/usr/share/fonts/noto/NotoSans-Regular.ttf", "/usr/share/fonts/google-noto/NotoSans-Regular.ttf",
                "/usr/share/fonts/truetype/liberation/LiberationSans-Regular.ttf", "/usr/share/fonts/liberation/LiberationSans-Regular.ttf",
            });
            foreach (var root in new[] { "/usr/share/fonts", "/usr/local/share/fonts" })
                try { if (Directory.Exists(root)) candidates.AddRange(Directory.EnumerateFiles(root, "*.ttf", SearchOption.AllDirectories).OrderBy(f => f.Length).Take(20)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>Runs ffmpeg with these arguments (no shell); returns its exit code, standard output and error output.</summary>
    static async Task<(int Code, string Output, string Error)> RunAsync(string ffmpeg, IEnumerable<string> args, string? workDir, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (workDir != null) psi.WorkingDirectory = workDir;
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new ConvertException("The converter could not start");
        var output = p.StandardOutput.ReadToEndAsync(ct);
        var error = p.StandardError.ReadToEndAsync(ct);
        try { await p.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw; }
        return (p.ExitCode, await output, await error);
    }

    /// <summary>
    /// Runs a media job, reporting 0–1 progress. The result is written under a temporary name in the target folder and
    /// renamed when complete; on failure or cancel that file is removed by the caller.
    /// </summary>
    static async Task RunMediaAsync(string ffmpeg, List<string> args, string temp, string workDir, TimeSpan? length, Action<double>? progress, CancellationToken ct)
    {
        var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = workDir };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new ConvertException("The converter could not start");
        var errors = p.StandardError.ReadToEndAsync(CancellationToken.None);
        using var kill = ct.Register(() => { try { p.Kill(true); } catch { } });
        while (await p.StandardOutput.ReadLineAsync(CancellationToken.None) is { } line)
        {
            if (ParseProgress(line) is { } done && length is { TotalSeconds: > 0 } total)
                progress?.Invoke(Math.Clamp(done.TotalSeconds / total.TotalSeconds, 0, 1));
            else if (line == "progress=end") progress?.Invoke(1);
        }
        await p.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        if (p.ExitCode != 0 || !(File.Exists(temp) || Directory.Exists(temp) && Directory.EnumerateFileSystemEntries(temp).Any()))
        {
            var last = (await errors).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
            throw new ConvertException(string.IsNullOrEmpty(last) ? "The file could not be converted" : $"The file could not be converted: {last}");
        }
    }

    /// <summary>Video formats whose picture is made with an H.264 or H.265 encoder.</summary>
    static bool NeedsH264(string format) => format is "mp4" or "mov" or "mkv" or "3gp" or "flv";

    /// <summary>The bundled ffmpeg, or another one on this computer when only that one has the encoder a format needs.</summary>
    static async Task<(string Path, Encoders Enc)> PickFfmpegAsync(string bundled, bool h264, bool hevc, CancellationToken ct)
    {
        var enc = await EncodersOfAsync(bundled, ct);
        if ((!h264 || enc.HasH264) && (!hevc || enc.Hevc != null)) return (bundled, enc);
        foreach (var other in OtherFfmpegs(bundled))
        {
            try
            {
                var e = await EncodersOfAsync(other, ct);
                if ((!h264 || e.HasH264) && (!hevc || e.Hevc != null)) return (other, e);
            }
            catch (Exception x) when (x is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
        }
        return (bundled, enc);
    }

    /// <summary>Does one job; returns the result's path (a folder for PdfImages, PdfSplit and Frames).</summary>
    public static async Task<string> ConvertAsync(ConvertAction action, IReadOnlyList<string> inputs, ConvertOptions o, string? ffmpeg,
        Action<double>? progress = null, CancellationToken ct = default)
    {
        try { return await ConvertCoreAsync(action, inputs, o, ffmpeg, progress, ct); }
        catch (System.ComponentModel.Win32Exception)
        {
            // The converter's program is gone or can't run (removed by an antivirus, a damaged update).
            throw new ConvertException("The converter's tools can't be started (damaged, or blocked by security software). Reinstalling Nexonic Download Manager restores them");
        }
    }

    static string ShowTime(TimeSpan t) => t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    static async Task<string> ConvertCoreAsync(ConvertAction action, IReadOnlyList<string> inputs, ConvertOptions o, string? ffmpeg,
        Action<double>? progress, CancellationToken ct)
    {
        if (inputs.Count == 0) throw new ConvertException("Add a file to convert");
        foreach (var input in inputs) if (!File.Exists(input)) throw new ConvertException($"{Path.GetFileName(input)} is no longer there");
        foreach (var extra in new[] { o.WatermarkImage, o.Subtitles })
            if (!string.IsNullOrWhiteSpace(extra) && !File.Exists(extra)) throw new ConvertException($"{Path.GetFileName(extra)} is no longer there");
        action = Route(action, inputs[0], o.Format);
        var (format, suffix) = ResultFormat(action, inputs[0], o);
        var folderResult = action is ConvertAction.PdfImages or ConvertAction.PdfSplit or ConvertAction.Frames or ConvertAction.SplitMedia;
        if (string.IsNullOrEmpty(format) && !folderResult) throw new ConvertException("Choose a format to convert to");
        var folder = string.IsNullOrEmpty(o.Folder) ? null : o.Folder;
        if (folder != null) Directory.CreateDirectory(folder);

        switch (action)
        {
            case ConvertAction.PdfMerge: case ConvertAction.PdfToText: case ConvertAction.PdfImages: case ConvertAction.ImagesToPdf:
            case ConvertAction.PdfSplit: case ConvertAction.PdfPages: case ConvertAction.PdfToWord: case ConvertAction.PdfToExcel:
            case ConvertAction.OfficeToPdf: case ConvertAction.PdfDelete: case ConvertAction.PdfInsert: case ConvertAction.Combine:
                return await Task.Run(() => PdfTools.Run(action, inputs, o, OutputPath(inputs[0], format, folder, suffix), ffmpeg, progress, ct), ct);
        }
        if (action == ConvertAction.Compress && KindOf(inputs[0]) is ConvertKind.Pdf or ConvertKind.Document)
            return await Task.Run(() => Shrink.Run(inputs[0], OutputPath(inputs[0], format, folder, suffix), o, ffmpeg, progress, ct), ct);

        if (string.IsNullOrEmpty(ffmpeg)) throw new ConvertException("The converter's tools are not installed yet");
        if (action is ConvertAction.Cut or ConvertAction.SplitMedia) return await PiecesAsync(action, inputs[0], o, ffmpeg, format, folder, suffix, progress, ct);
        var hevc = o.Format.Equals("mp4-hevc", StringComparison.OrdinalIgnoreCase);
        var video = KindOf(inputs[0]) == ConvertKind.Video;
        var (tool, enc) = await PickFfmpegAsync(ffmpeg, video && NeedsH264(format) && !hevc, video && hevc, ct);
        var final = OutputPath(inputs[0], format, folder, suffix);
        var dir = Path.GetDirectoryName(final)!;
        var temp = Path.Combine(dir, folderResult ? $".{Path.GetFileName(final)}.converting-{Guid.NewGuid():N}" : $".{Path.GetFileNameWithoutExtension(final)}.converting-{Guid.NewGuid():N}.{format}");
        var work = Path.Combine(Path.GetTempPath(), "nexonic-convert-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var infos = new List<MediaInfo>();
            foreach (var input in inputs) infos.Add(await ProbeAsync(tool, input, ct));
            // A part that starts at or after the end would be an empty, broken file.
            if (o.Start is { } from && from > TimeSpan.Zero && infos[0].Duration is { } whole && from >= whole
                && action is ConvertAction.Trim or ConvertAction.Convert or ConvertAction.Compress)
                throw new ConvertException($"{Path.GetFileName(inputs[0])} is only {ShowTime(whole)} long; the part starts at {ShowTime(from)}");

            // Text drawn on the picture: the font and the words go into the working folder.
            List<SubtitleCue>? cues = null;
            if (!string.IsNullOrWhiteSpace(o.Subtitles) && video)
            {
                cues = ParseSubtitles(await File.ReadAllTextAsync(o.Subtitles!, ct));
                if (cues.Count == 0) throw new ConvertException($"{Path.GetFileName(o.Subtitles)} has no subtitles this converter can read (SRT, VTT or ASS)");
                for (var i = 0; i < cues.Count; i++) await File.WriteAllTextAsync(Path.Combine(work, $"s{i + 1}.txt"), cues[i].Text, ct);
            }
            if (!string.IsNullOrWhiteSpace(o.WatermarkText)) await File.WriteAllTextAsync(Path.Combine(work, "w.txt"), o.WatermarkText.Trim(), ct);
            if (cues != null || !string.IsNullOrWhiteSpace(o.WatermarkText))
                File.Copy(FindFont() ?? throw new ConvertException("No font was found for the text"), Path.Combine(work, "font.ttf"));

            // Frames: a numbered name ("name 0001.jpg"…); a "%" anywhere else in the path is doubled so it stays a "%".
            string Target() => folderResult ? Path.Combine(temp.Replace("%", "%%"), Path.GetFileNameWithoutExtension(inputs[0]).Replace("%", "%%") + " %04d.jpg") : temp;
            if (folderResult) Directory.CreateDirectory(temp);
            var args = FfmpegArguments(action, inputs, Target(), o, enc, infos, cues);
            ScriptLongGraph(args, work);
            var length = ResultLength(action, o, infos);
            if (length is { } l && Math.Abs(o.Speed - 1) > 0.001) length = TimeSpan.FromSeconds(l.TotalSeconds / Math.Clamp(o.Speed, 0.25, 4));
            try { await RunMediaAsync(tool, args, temp, work, length, progress, ct); }
            catch (ConvertException) when (args.Contains(enc.MainVideo) && enc.MainVideo is "h264_mf" or "h264_videotoolbox"
                                           || enc.Hevc is "hevc_mf" && args.Contains("hevc_mf"))
            {
                // The computer's own encoder is missing or busy (some Windows editions have none): use the next one.
                if (File.Exists(temp)) File.Delete(temp);
                var next = args.Contains("hevc_mf") ? enc.Without("hevc_mf") : enc.Without(enc.MainVideo);
                args = FfmpegArguments(action, inputs, Target(), o, next, infos, cues);
                ScriptLongGraph(args, work);
                await RunMediaAsync(tool, args, temp, work, length, progress, ct);
            }
            final = MoveToFreeName(temp, () => OutputPath(inputs[0], format, folder, suffix));
            progress?.Invoke(1);
            return final;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); else if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
            try { Directory.Delete(work, true); } catch { }
        }
    }

    /// <summary>
    /// Cut (keep or take out parts, then join what is kept) and SplitMedia (pieces into a folder): each piece is cut with
    /// the single-file path (so every editing option and the format apply), in a working folder, then joined or moved.
    /// </summary>
    static async Task<string> PiecesAsync(ConvertAction action, string input, ConvertOptions o, string ffmpeg, string format, string? folder,
        string? suffix, Action<double>? progress, CancellationToken ct)
    {
        var info = await ProbeAsync(ffmpeg, input, ct);
        var whole = info.Duration ?? throw new ConvertException($"The length of {Path.GetFileName(input)} can't be read");
        var pieces = action == ConvertAction.Cut ? KeepSegments(o.Parts, o.RemoveParts, whole) : SplitSegments(whole, o.SplitMinutes, ParseTimes(o.SplitAt));
        if (pieces.Count == 0) throw new ConvertException(action == ConvertAction.Cut ? "Nothing would be left: choose the parts to keep or take out" : "Choose where to split");
        var work = Path.Combine(Path.GetDirectoryName(OutputPath(input, format.Length > 0 ? format : "x", folder))!, $".nexonic-pieces-{Guid.NewGuid():N}");
        Directory.CreateDirectory(work);
        try
        {
            var made = new List<string>();
            var share = action == ConvertAction.Cut && pieces.Count > 1 ? 0.7 : 1.0;
            for (var i = 0; i < pieces.Count; i++)
            {
                var p = o.Clone();
                p.Start = pieces[i].Start > TimeSpan.Zero ? pieces[i].Start : null;
                p.End = pieces[i].End < whole ? pieces[i].End : null;
                p.Parts = new();
                p.Folder = work;
                if (action == ConvertAction.Cut && pieces.Count > 1) { p.FadeIn = 0; p.FadeOut = 0; p.TargetSizeMB = null; }
                var n = i;
                made.Add(await ConvertAsync(ConvertAction.Trim, new[] { input }, p, ffmpeg,
                    x => progress?.Invoke((n + x) / pieces.Count * share), ct));
            }
            if (action == ConvertAction.SplitMedia)
            {
                var stem = Path.GetFileNameWithoutExtension(input);
                var parts = Path.Combine(work, "parts");
                Directory.CreateDirectory(parts);
                for (var i = 0; i < made.Count; i++)
                    File.Move(made[i], Path.Combine(parts, $"{stem} - part {i + 1}{Path.GetExtension(made[i])}"));
                var final = MoveToFreeName(parts, () => OutputPath(input, "", folder, suffix));
                progress?.Invoke(1);
                return final;
            }
            string result;
            if (made.Count == 1) result = made[0];
            else
            {
                var j = o.Clone();
                j.Start = null; j.End = null; j.Parts = new(); j.Folder = work;
                // Only what the pieces don't already have: no resizing, cropping, speed or text twice.
                j.MaxWidth = null; j.Rotate = 0; j.FlipHorizontal = j.FlipVertical = false; j.CropLeft = j.CropTop = j.CropRight = j.CropBottom = 0;
                j.Grayscale = j.Deinterlace = false; j.Speed = 1; j.FrameRate = null; j.Volume = 100; j.Normalize = false; j.Channels = null;
                j.WatermarkText = null; j.WatermarkImage = null; j.Subtitles = null;
                j.Format = Path.GetExtension(made[0]).TrimStart('.');
                result = await ConvertAsync(ConvertAction.Join, made, j, ffmpeg, x => progress?.Invoke(share + x * (1 - share)), ct);
            }
            var target = MoveToFreeName(result, () => OutputPath(input, Path.GetExtension(result).TrimStart('.'), folder, suffix));
            progress?.Invoke(1);
            return target;
        }
        finally { try { Directory.Delete(work, true); } catch { } }
    }

    /// <summary>"90", "1:30" or "1:02:03.5" (hours:minutes:seconds); empty or unreadable = null.</summary>
    public static TimeSpan? ParseTime(string? text)
    {
        var parts = (text ?? "").Trim().Replace(',', '.').Split(':');
        if (parts.Length is 0 or > 3 || parts[0].Length == 0) return null;
        double seconds = 0;
        foreach (var p in parts)
        {
            // "NaN" and "Infinity" read as numbers too; neither is a time.
            if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) || n < 0 || !double.IsFinite(n)) return null;
            seconds = seconds * 60 + n;
        }
        return Clock(0, 0, seconds);
    }

    /// <summary>Times from "1:30, 5:00 10:15" (in order, each once); an unreadable one is an error.</summary>
    public static List<TimeSpan> ParseTimes(string? text)
    {
        var list = new List<TimeSpan>();
        foreach (var part in (text ?? "").Split(new[] { ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                     .SelectMany(p => p.Split(',', StringSplitOptions.RemoveEmptyEntries)).Select(p => p.Trim()).Where(p => p.Length > 0))
            list.Add(ParseTime(part) ?? throw new ConvertException($"“{part}” is not a time like 1:30"));
        return list.Distinct().OrderBy(t => t).ToList();
    }

    /// <summary>
    /// The parts to keep: the given ones (clipped to the length, overlaps merged, in time order), or with remove, what is
    /// left of the whole once they are taken out. Pieces shorter than a tenth of a second are dropped.
    /// </summary>
    public static List<MediaPart> KeepSegments(IEnumerable<MediaPart> parts, bool remove, TimeSpan whole)
    {
        var tiny = TimeSpan.FromMilliseconds(100);
        var merged = new List<MediaPart>();
        foreach (var p in parts.Select(p => new MediaPart(p.Start < TimeSpan.Zero ? TimeSpan.Zero : p.Start, p.End > whole ? whole : p.End))
                     .Where(p => p.End - p.Start >= tiny).OrderBy(p => p.Start))
        {
            if (merged.Count > 0 && p.Start <= merged[^1].End) merged[^1] = merged[^1] with { End = p.End > merged[^1].End ? p.End : merged[^1].End };
            else merged.Add(p);
        }
        if (!remove) return merged;
        var keep = new List<MediaPart>();
        var at = TimeSpan.Zero;
        foreach (var p in merged) { if (p.Start - at >= tiny) keep.Add(new MediaPart(at, p.Start)); at = p.End; }
        if (whole - at >= tiny) keep.Add(new MediaPart(at, whole));
        return keep;
    }

    /// <summary>Pieces of the whole: every so many minutes, or starting at the given times.</summary>
    public static List<MediaPart> SplitSegments(TimeSpan whole, double minutes, IReadOnlyList<TimeSpan> at)
    {
        var cuts = new List<TimeSpan>();
        if (at.Count > 0) cuts.AddRange(at.Where(t => t > TimeSpan.Zero && t < whole));
        else if (minutes > 0)
        {
            var step = TimeSpan.FromMinutes(minutes);
            if (step < TimeSpan.FromSeconds(1)) throw new ConvertException("Pieces must be at least a second long");
            if (whole.Ticks / step.Ticks > 1000) throw new ConvertException("That would make more than 1000 pieces");
            for (var t = step; t < whole - TimeSpan.FromMilliseconds(500); t += step) cuts.Add(t);
        }
        var pieces = new List<MediaPart>();
        var from = TimeSpan.Zero;
        foreach (var c in cuts.Distinct().OrderBy(c => c)) { if (c - from >= TimeSpan.FromMilliseconds(100)) pieces.Add(new MediaPart(from, c)); from = c; }
        if (pieces.Count == 0) return new();
        pieces.Add(new MediaPart(from, whole));
        return pieces;
    }

    /// <summary>Page numbers per file for PdfSplit: every n pages, or one file per range ("1-3, 4-6, 8-"), or one per page.</summary>
    public static List<List<int>> ParseRanges(string? text, int every, int count)
    {
        if (every > 0) return Enumerable.Range(0, (count + every - 1) / every).Select(g => Enumerable.Range(g * every + 1, Math.Min(every, count - g * every)).ToList()).ToList();
        if (string.IsNullOrWhiteSpace(text)) return Enumerable.Range(1, count).Select(p => new List<int> { p }).ToList();
        return text.Split(',', ';').Select(t => t.Trim()).Where(t => t.Length > 0).Select(t => ParsePages(t, count)).ToList();
    }

    /// <summary>One picture of a video at a time (for choosing where to cut), as JPEG bytes; null when there is none.</summary>
    public static async Task<byte[]?> FrameAsync(string ffmpeg, string input, TimeSpan at, int width = 480, CancellationToken ct = default)
    {
        var jpg = Path.Combine(Path.GetTempPath(), $"nexonic-frame-{Guid.NewGuid():N}.jpg");
        try
        {
            var psi = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in new[] { "-hide_banner", "-nostdin", "-loglevel", "error", "-ss", Seconds(at), "-i", FileArg(input), "-frames:v", "1",
                         "-vf", $"scale='min({width},iw)':-2", "-c:v", "mjpeg", "-q:v", "4", "-pix_fmt", "yuvj420p", "-f", "image2", "-update", "1", FileArg(jpg) })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return null;
            using (ct.Register(() => { try { p.Kill(true); } catch { } }))
            {
                var o = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
                var e = p.StandardError.ReadToEndAsync(CancellationToken.None);
                await p.WaitForExitAsync(ct);
                await Task.WhenAll(o, e);
            }
            return p.ExitCode == 0 && File.Exists(jpg) ? await File.ReadAllBytesAsync(jpg, ct) : null;
        }
        catch (Exception x) when (x is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { return null; }
        finally { try { File.Delete(jpg); } catch { } }
    }

    /// <summary>A very long filter graph (many burned subtitles) goes into a file, as the command line has a length limit.</summary>
    static void ScriptLongGraph(List<string> args, string work)
    {
        var i = args.IndexOf("-filter_complex");
        if (i < 0 || args[i + 1].Length < 6000) return;
        File.WriteAllText(Path.Combine(work, "graph.txt"), args[i + 1]);
        args[i] = "-filter_complex_script";
        args[i + 1] = "graph.txt";
    }
}

/// <summary>
/// Conversions waiting and running, a few at a time. Changed is raised (on a worker thread) whenever a job's state or
/// progress changes.
/// </summary>
public sealed class ConverterQueue
{
    public sealed class Job
    {
        public Guid Id { get; } = Guid.NewGuid();
        public required IReadOnlyList<string> Inputs { get; init; }
        public required ConvertAction Action { get; init; }
        public required ConvertOptions Options { get; init; }
        public ConvertState State { get; internal set; } = ConvertState.Queued;
        public double Progress { get; internal set; }
        public string? Output { get; internal set; }
        public string? Error { get; internal set; }
        internal readonly CancellationTokenSource Cancel = new();
        public string Title => Inputs.Count == 1 ? Path.GetFileName(Inputs[0]) : $"{Path.GetFileName(Inputs[0])} + {Inputs.Count - 1}";
    }

    readonly Func<string?> ffmpeg;
    readonly int parallel;
    readonly List<Job> jobs = new();
    int running;

    public ConverterQueue(Func<string?> ffmpeg, int parallel = 2)
    {
        this.ffmpeg = ffmpeg;
        this.parallel = Math.Clamp(parallel, 1, 8);
    }

    public event Action<Job>? Changed;

    public IReadOnlyList<Job> Jobs { get { lock (jobs) return jobs.ToList(); } }

    public Job Add(IReadOnlyList<string> inputs, ConvertAction action, ConvertOptions options)
    {
        var job = new Job { Inputs = inputs.ToList(), Action = action, Options = options };
        lock (jobs) jobs.Add(job);
        Changed?.Invoke(job);
        Pump();
        return job;
    }

    /// <summary>Stops a running job (its partial result is removed) or takes a waiting one out of the line.</summary>
    public void Cancel(Guid id)
    {
        Job? job;
        lock (jobs) job = jobs.FirstOrDefault(j => j.Id == id);
        if (job == null) return;
        if (job.State == ConvertState.Queued) { job.State = ConvertState.Cancelled; Changed?.Invoke(job); }
        job.Cancel.Cancel();
    }

    /// <summary>Takes finished, failed and cancelled jobs off the list.</summary>
    public void ClearFinished()
    {
        lock (jobs) jobs.RemoveAll(j => j.State is ConvertState.Done or ConvertState.Failed or ConvertState.Cancelled);
    }

    void Pump()
    {
        while (true)
        {
            Job? next;
            lock (jobs)
            {
                if (running >= parallel) return;
                next = jobs.FirstOrDefault(j => j.State == ConvertState.Queued);
                if (next == null) return;
                next.State = ConvertState.Converting;
                running++;
            }
            _ = RunAsync(next);
        }
    }

    async Task RunAsync(Job job)
    {
        Changed?.Invoke(job);
        var last = -1.0;
        try
        {
            job.Output = await Task.Run(() => Converter.ConvertAsync(job.Action, job.Inputs, job.Options, ffmpeg(), p =>
            {
                job.Progress = p;
                if (p - last >= 0.01 || p >= 1) { last = p; Changed?.Invoke(job); }
            }, job.Cancel.Token));
            job.State = ConvertState.Done;
            job.Progress = 1;
        }
        catch (OperationCanceledException) { job.State = ConvertState.Cancelled; }
        catch (ConvertException e) { job.State = ConvertState.Failed; job.Error = e.Message; }
        catch (Exception e)
        {
            // Any other error (an unreadable file, a bug) fails the job instead of leaving it "running" for ever.
            job.State = ConvertState.Failed;
            job.Error = e.Message;
        }
        finally
        {
            lock (jobs) running--;
        }
        Changed?.Invoke(job);
        Pump();
    }
}
