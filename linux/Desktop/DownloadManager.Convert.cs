using System.IO;
using Nexonic.Core;

#if NEXONIC_LINUX
namespace Nexonic.Linux;
#else
namespace Nexonic.App;
#endif

/// <summary>The browser extension's "Convert with Nexonic": download into a temporary folder, convert, keep only the result.</summary>
public sealed partial class DownloadManager
{
    readonly Dictionary<Guid, Guid> browserConversions = new();  // conversion job → download
    bool browserConversionsWatched;

    /// <summary>Adds a download that is converted when it finishes (true), or false when the job is a normal download.</summary>
    bool AddForConversion(DownloadJob j)
    {
        if (BrowserConvert.Format(j.Convert) is not { } format) return false;
        WatchBrowserConversions();
        var profile = HostProfiles.Match(Settings.HostProfiles, j.Url);
        var keep = profile?.Folder is { Length: > 0 } f ? f : Settings.Folder;
        var job = j with
        {
            Convert = null, FromBrowser = null, Start = true, Folder = BrowserConvert.NewFolder(),
            AudioOnly = BrowserConvert.SoundOnly(format, j.Url, j.Site) ? true : j.AudioOnly,
        };
        if (Add(job) is not Guid id || Rows.FirstOrDefault(r => r.Record.Id == id) is not { } row) return true;
        row.Record.ConvertTo = format;
        row.Record.ConvertFolder = keep;
        row.Refresh();
        Save();
        return true;
    }

    void WatchBrowserConversions()
    {
        if (browserConversionsWatched) return;
        browserConversionsWatched = true;
#if NEXONIC_LINUX
        Conversions.Changed += job => post(() => BrowserConversionChanged(job));
#else
        Conversions.Changed += job => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => BrowserConversionChanged(job));
#endif
        // Downloads that finished while the app was closed, before they were converted.
        foreach (var row in Rows.Where(r => r.Record.ConvertTo != null && r.Record.Status == DownloadStatus.Finished).ToList())
            ConvertFinished(row.Record);
    }

    /// <summary>Called when a download finishes: true when it is one to convert (its usual after-download steps wait for the result).</summary>
    bool ConvertFinished(DownloadRecord rec)
    {
        if (rec.ConvertTo is not { } format) return false;
        WatchBrowserConversions();
        if (rec.SavedPath is not { } source || !File.Exists(source)) { rec.ConvertTo = null; return false; }
        var folder = rec.ConvertFolder ?? Settings.Folder;
        if (browserConversions.ContainsValue(rec.Id)) return true;
        if (BrowserConvert.AlreadyIs(source, format)) { Converted(rec, source, BrowserConvert.MoveTo(source, folder)); return true; }
        var job = Conversions.Add(new[] { source }, ConvertAction.Convert, new ConvertOptions { Format = format, Folder = folder });
        browserConversions[job.Id] = rec.Id;
        return true;
    }

    void BrowserConversionChanged(ConverterQueue.Job job)
    {
        if (job.State is not (ConvertState.Done or ConvertState.Failed or ConvertState.Cancelled)) return;
        if (!browserConversions.Remove(job.Id, out var id) || Rows.FirstOrDefault(r => r.Record.Id == id) is not { } row) return;
        var rec = row.Record;
        var source = job.Inputs[0];
        if (job.State == ConvertState.Done && job.Output is { } output) { Converted(rec, source, output); return; }
        // Not converted: the original is kept in the download folder instead.
        string? kept = null;
        try { if (File.Exists(source)) kept = BrowserConvert.MoveTo(source, rec.ConvertFolder ?? Settings.Folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        BrowserConvert.Clean(source);
        if (kept != null) { rec.SavedPath = kept; rec.Folder = Path.GetDirectoryName(kept)!; rec.FileName = Path.GetFileName(kept); }
        rec.ConvertTo = null;
        row.Refresh();
        Save();
        Notify?.Invoke("Not converted", $"{rec.FileName}: {job.Error ?? "cancelled"}. The original was saved instead.");
    }

    void Converted(DownloadRecord rec, string source, string output)
    {
        if (!string.Equals(source, output, StringComparison.Ordinal)) BrowserConvert.Clean(source);
        rec.SavedPath = output;
        rec.Folder = Path.GetDirectoryName(output)!;
        rec.FileName = Path.GetFileName(output);
        rec.ConvertTo = null;
        Rows.FirstOrDefault(r => r.Record.Id == rec.Id)?.Refresh();
        Save();
        AfterDownload(rec);
    }
}
