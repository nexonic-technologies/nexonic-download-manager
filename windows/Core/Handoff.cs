using System.Net;
using System.Net.Http.Headers;

namespace Nexonic.Core;

/// <summary>
/// Before the browser lets go of a download it handed over, the helper asks for the file once itself, with the
/// browser's cookies. A server that refuses that request, or answers with a web page, would refuse the app too (a link
/// that works once, a download started by a form, a link tied to the browser): the browser then keeps its download
/// instead of losing it. A slow server or a network problem is no answer, and the app takes the download as before.
/// </summary>
public static class Handoff
{
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(5);  // the extension waits 8 s for the answer

    /// <summary>Why the app couldn't fetch this file itself, or null when it can (or it couldn't be told in time).</summary>
    public static async Task<string?> RefusedAsync(DownloadJob job, HttpMessageHandler? handler = null, TimeSpan? budget = null)
    {
        if (!Uri.TryCreate(job.Url, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https")) return null;
        // Redirects are followed here, one step at a time, so the browser's cookies go only to the site they belong to
        // and the referrer is never sent from https to http.
        using var http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None,
            UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(4) }, disposeHandler: true) { Timeout = budget ?? Budget };
        Uri.TryCreate(job.Referrer, UriKind.Absolute, out var referrer);
        try
        {
            var current = url;
            for (var hop = 0; ; hop++)
            {
                if (DangerousSites.Contains(current.AbsoluteUri)) return "The link leads to a site known to spread malware";
                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.Range = new RangeHeaderValue(0, 0);
                request.Headers.AcceptEncoding.ParseAdd("identity");
                if (!string.IsNullOrEmpty(job.UserAgent)) request.Headers.TryAddWithoutValidation("User-Agent", job.UserAgent);
                var sameSite = string.Equals(current.Host, url.Host, StringComparison.OrdinalIgnoreCase) && current.Scheme == url.Scheme;
                if (!string.IsNullOrEmpty(job.Cookies) && sameSite) request.Headers.TryAddWithoutValidation("Cookie", job.Cookies.Replace("\r", "").Replace("\n", ""));
                if (referrer != null && referrer.Scheme is "http" or "https" && !(referrer.Scheme == "https" && current.Scheme == "http")) request.Headers.Referrer = referrer;
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
                var code = (int)response.StatusCode;
                if (code is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } location)
                {
                    if (hop >= 5) return null; // too many steps to judge: let the app try
                    var next = location.IsAbsoluteUri ? location : new Uri(current, location);
                    if (next.Scheme is not ("http" or "https")) return null;
                    current = next;
                    continue;
                }
                if (code is 401 or 403 or 404 or 405 or 410) return $"The server refused Nexonic's own request (HTTP {code})";
                if (code >= 400 && code != 416 && code != 429 && code < 500) return $"The server refused Nexonic's own request (HTTP {code})";
                var type = response.Content.Headers.ContentType?.MediaType ?? "";
                var name = job.FileName ?? Path.GetFileName(current.AbsolutePath);
                if (response.IsSuccessStatusCode && type.Equals("text/html", StringComparison.OrdinalIgnoreCase)
                    && !name.EndsWith(".htm", StringComparison.OrdinalIgnoreCase) && !name.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
                    return "The server sent Nexonic a web page instead of the file";
                return null;
            }
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException) { return null; }  // no answer: no reason to refuse
    }
}
