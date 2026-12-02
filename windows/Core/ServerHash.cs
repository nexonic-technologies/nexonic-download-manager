using System.Net.Http.Headers;

namespace Nexonic.Core;

/// <summary>
/// The whole file's hash as the server states it, so every download can be checked without the person typing a
/// checksum: <c>Repr-Digest</c>/<c>Digest</c> (RFC 9530 / 3230) and Google Cloud Storage's <c>x-goog-hash</c>. These
/// describe the whole file even on a range answer. <c>Content-MD5</c> is left out: on a range answer it covers only
/// the part sent.
/// </summary>
public static class ServerHash
{
    /// <summary>"sha256:…" / "md5:…" (hex), the strongest one offered, or null.</summary>
    public static string? From(HttpResponseMessage res)
    {
        var found = new List<(int Rank, string Value)>();
        foreach (var name in new[] { "Repr-Digest", "Digest", "x-goog-hash" })
            if (res.Headers.TryGetValues(name, out var values) || res.Content.Headers.TryGetValues(name, out values))
                foreach (var v in values) found.AddRange(Parse(v));
        return found.Count == 0 ? null : found.MaxBy(f => f.Rank).Value;
    }

    /// <summary>Every hash in one header value ("sha-256=:base64:", "SHA-256=base64", "md5=base64, crc32c=…").</summary>
    public static IEnumerable<(int Rank, string Value)> Parse(string header)
    {
        foreach (var item in header.Split(','))
        {
            var eq = item.IndexOf('=');
            if (eq <= 0) continue;
            var algo = item[..eq].Trim().ToLowerInvariant();
            var b64 = item[(eq + 1)..].Trim().Trim(':').Trim('"');
            var (rank, name, bytes) = algo switch
            {
                "sha-512" => (4, "sha512", 64),
                "sha-256" => (3, "sha256", 32),
                "md5" => (1, "md5", 16),
                _ => (0, "", 0),
            };
            if (rank == 0) continue;
            byte[] raw;
            try { raw = Convert.FromBase64String(b64); } catch { continue; }
            if (raw.Length != bytes) continue;
            yield return (rank, $"{name}:{Convert.ToHexString(raw).ToLowerInvariant()}");
        }
    }
}
