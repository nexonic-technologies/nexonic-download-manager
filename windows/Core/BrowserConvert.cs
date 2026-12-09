namespace Nexonic.Core;

/// <summary>
/// The browser extension's "Convert with Nexonic": the file is downloaded into a temporary folder of the app's own,
/// converted, and only the result is kept (in the usual download folder). The original is deleted once the result is
/// saved; if converting fails, the original is moved to the download folder instead, so nothing is lost.
/// </summary>
public static class BrowserConvert
{
    /// <summary>What the extension can ask for.</summary>
    public static readonly string[] Formats = { "mp4", "mp3", "jpg", "png", "pdf" };

    /// <summary>The format, when it is one the extension may ask for; else null (the job is then a normal download).</summary>
    public static string? Format(string? requested) =>
        requested?.Trim().ToLowerInvariant() is { } f && Formats.Contains(f) ? f : null;

    /// <summary>A new, empty folder for one download that will be converted.</summary>
    public static string NewFolder()
    {
        var folder = Path.Combine(AppPaths.Support, "Converting", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    /// <summary>Only folders made by NewFolder are ever deleted.</summary>
    public static bool IsOurs(string? folder) =>
        folder != null && Path.GetFullPath(Path.GetDirectoryName(Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar)) ?? "")
            .Equals(Path.GetFullPath(Path.Combine(AppPaths.Support, "Converting")), OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    /// <summary>A sound-only download is enough for MP3 from a video website.</summary>
    public static bool SoundOnly(string format, string url, bool? site) =>
        format == "mp3" && (site == true || SiteVideo.IsSupported(url));

    /// <summary>The file already is that format (a JPG asked for as JPG): it is only moved.</summary>
    public static bool AlreadyIs(string path, string format)
    {
        var ext = Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        return ext == format || ext == "jpeg" && format == "jpg";
    }

    /// <summary>A file moved to the folder under a free name ("name (2).mp3" when needed).</summary>
    public static string MoveTo(string file, string folder)
    {
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, Path.GetFileName(file));
        var stem = Path.GetFileNameWithoutExtension(file);
        var ext = Path.GetExtension(file);
        for (var n = 2; File.Exists(target) || Directory.Exists(target); n++) target = Path.Combine(folder, $"{stem} ({n}){ext}");
        File.Move(file, target);
        return target;
    }

    /// <summary>Deletes the temporary folder (and the original in it), never anything else.</summary>
    public static void Clean(string? file)
    {
        var folder = file == null ? null : Path.GetDirectoryName(file);
        if (!IsOurs(folder)) return;
        try { Directory.Delete(folder!, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
