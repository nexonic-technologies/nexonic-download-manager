using System.Runtime.InteropServices;

namespace Nexonic.Core;

/// <summary>
/// "Copy Problem Report": what a bug report needs about one download, safe to paste in public. It names only the
/// server (never the full link, which can hold tokens), and never cookies, logins, passwords or folders.
/// </summary>
public static class ProblemReport
{
    public static string Text(DownloadRecord r)
    {
        var host = Uri.TryCreate(r.Url, UriKind.Absolute, out var u) ? $"{u.Scheme}://{u.Host}" : "(not a web link)";
        int parts, done;
        long durable;
        lock (r.Segments)
        {
            parts = r.Segments.Count;
            done = r.Segments.Count(s => s.IsComplete);
            durable = r.Segments.Sum(s => s.Durable ?? 0);
        }
        var version = typeof(ProblemReport).Assembly.GetName().Version?.ToString(3) ?? "?";
        var kind = r.Torrent != null ? "torrent" : r.SiteVideo == true ? "site video" : r.IsStream == true ? "stream" : r.Gallery == true ? "gallery" : "file";
        var validator = string.IsNullOrEmpty(r.Validator) ? "none" : r.Validator.StartsWith('"') || r.Validator.StartsWith("W/", StringComparison.Ordinal) ? "ETag" : "Last-Modified";
        var lines = new List<string>
        {
            $"Nexonic Download Manager {version} on {RuntimeInformation.OSDescription.Trim()} ({RuntimeInformation.OSArchitecture})",
            $"Server: {host}",
            $"Kind: {kind}",
            $"Status: {r.Status}{(r.AwaitingRefresh == true ? " (waiting for a fresh link)" : "")}{(r.RetryAt != null ? $" (retry {r.AutoRetries ?? 0} planned)" : "")}",
            $"Error: {Scrub(r.Error) ?? "none"}",
            $"Size: {(r.Size is long s ? $"{s} bytes" : "unknown")}, received {r.Received} bytes, on disk for sure {durable} bytes",
            $"Can resume: {(r.AcceptsRanges ? "yes" : "no")}, file version by: {validator}",
            $"Parts: {done} of {parts} complete; mirrors: {r.Mirrors?.Count ?? 0}; checksum: {r.ChecksumResult ?? (string.IsNullOrEmpty(r.Checksum) ? "none" : "not checked yet")}",
            $"Added: {r.Added:yyyy-MM-dd HH:mm}{(r.Finished is { } f ? $", finished {f:yyyy-MM-dd HH:mm}" : "")}",
        };
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>Error texts can quote a link: only its server is kept.</summary>
    // Links keep only their site: no path or query, no user:password@ and no magnet details.
    static string? Scrub(string? text) => text == null ? null
        : System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(text, @"(?i)\b(https?|ftp)://(?:[^/\s""'<>@]*@)?([^/\s""'<>@]+)[^\s""'<>]*", "$1://$2/…"),
            @"(?i)\bmagnet:\?[^\s""'<>]*", "magnet:…");
}
