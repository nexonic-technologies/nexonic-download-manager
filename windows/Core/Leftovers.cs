using System.Text.RegularExpressions;

namespace Nexonic.Core;

/// <summary>Files the app made for itself and could not delete at the time: a finished update's installer (it runs from there),
/// and the work folders of conversions that were cut off by a crash or a shutdown.</summary>
public static class Leftovers
{
    // Only names the app itself gives: "nexonic-", what it was for, and a random id.
    static readonly Regex Own = new("^nexonic-(update|convert|office|pdf|shrink|frame|pac)-[0-9a-f]{32}(\\.(jpg|js))?$", RegexOptions.CultureInvariant);
    static readonly TimeSpan Age = TimeSpan.FromDays(1);

    /// <summary>Run once at the start, in the background. Downloads and their parts are never touched.</summary>
    public static void Clear(string parts, string temp)
    {
        SiteVideo.ForgetOldDetails(parts);
        Delete(temp, name => Own.IsMatch(name));
        Delete(Path.Combine(parts, "Torrent previews"), _ => true);
    }

    static void Delete(string folder, Func<string, bool> mine)
    {
        string[] found;
        try { found = Directory.GetFileSystemEntries(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var path in found)
        {
            try
            {
                if (!mine(Path.GetFileName(path)) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < Age) continue;
                if (Directory.Exists(path)) Directory.Delete(path, true); else File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }  // in use, or another user's: next time
        }
    }
}
