using System.Net;
using System.Net.Http.Headers;

namespace Nexonic.Core;

/// <summary>
/// The Add window's quick look at a link before anything downloads: the size, the server's file name and whether a
/// stopped download could continue ("can resume"). It asks for the first byte only, follows redirects by hand so
/// cookies never reach another server, and never sends a password.
/// </summary>
public static class AddProbe
{
    public sealed record Result(long? Size, bool? Resumable, string? FileName);

    public static async Task<Result> RunAsync(ProxySettings proxy, DownloadJob job, CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient(Network.Handler(proxy)) { Timeout = TimeSpan.FromSeconds(10) };
            var origin = new Uri(job.Url);
            using var res = await Network.SendAsync(http, origin, url =>
            {
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("identity"));
                req.Headers.TryAddWithoutValidation("Range", "bytes=0-0");
                if (!string.IsNullOrEmpty(job.UserAgent)) req.Headers.TryAddWithoutValidation("User-Agent", job.UserAgent);
                if (!string.IsNullOrEmpty(job.Referrer)) req.Headers.TryAddWithoutValidation("Referer", job.Referrer);
                Network.AddPrivateHeaders(req, url, origin, job.Cookies, null, null);
                return req;
            }, HttpCompletionOption.ResponseHeadersRead, ct);
            var name = res.Content.Headers.NonValidated.TryGetValues("Content-Disposition", out var cdv)
                ? FileNames.FromContentDisposition(string.Join(", ", cdv)) : null;
            if (Network.IsEmptyRange(res)) return new Result(0, false, name);
            if (res.StatusCode == HttpStatusCode.PartialContent && res.Content.Headers.ContentRange?.Length is long total)
                return new Result(total, Network.Validator(res) != null, name);
            if (res.StatusCode == HttpStatusCode.OK)  // the whole file for a range request: this server can't continue
                return new Result(res.Content.Headers.ContentLength is >= 0 and var n ? n : null, false, name);
            return new Result(null, null, null);
        }
        catch { return new Result(null, null, null); }
    }

    /// <summary>"1.2 GB · can resume", "1.2 GB · can't resume if stopped" or "Unknown".</summary>
    public static string Describe(Result r, Func<long, string> bytes)
    {
        var size = r.Size is long s ? bytes(s) : L.T("Unknown");
        return r.Resumable switch
        {
            true => $"{size} · {L.T("can resume")}",
            false => $"{size} · {L.T("can't resume if stopped")}",
            _ => size,
        };
    }
}
