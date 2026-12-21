using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace Nexonic.Core;

/// <summary>Sites known to spread malware (built by adblock/build.mjs from the dangerous-sites list). A download from
/// one never starts. The list ships inside the app; a newer copy, downloaded about once a day from the project's main
/// branch when its SHA-256 matches the rules index, is kept in the app's folder and used when it is there.</summary>
public static class DangerousSites
{
    const string Base = "https://raw.githubusercontent.com/nexonic-technologies/nexonic-download-manager/main/";
    const string ListPath = "extension/rules/malware-hosts.json";
    static readonly object Gate = new();
    static HashSet<string>? hosts;

    public static string UpdatedFile => Path.Combine(AppPaths.Support, "Ad-block", "malware-hosts.json");

    /// <summary>Uses this list instead of the bundled one (tests).</summary>
    public static void Use(IEnumerable<string>? list) { lock (Gate) hosts = list == null ? null : new HashSet<string>(list, StringComparer.OrdinalIgnoreCase); }

    static HashSet<string> Hosts()
    {
        lock (Gate)
        {
            if (hosts != null) return hosts;
            hosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var json = File.Exists(UpdatedFile) ? File.ReadAllText(UpdatedFile) : Bundled();
                foreach (var h in JsonSerializer.Deserialize<string[]>(json ?? "[]") ?? []) hosts.Add(h);
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            return hosts;
        }
    }

    static string? Bundled()
    {
        using var s = typeof(DangerousSites).Assembly.GetManifestResourceStream("malware-hosts.json");
        return s == null ? null : new StreamReader(s).ReadToEnd();
    }

    /// <summary>Whether the address is on a dangerous site (the site or one of its parent domains).</summary>
    public static bool Contains(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || string.IsNullOrEmpty(u.Host)) return false;
        var set = Hosts();
        if (set.Count == 0) return false;
        // "evil.com." (with the final dot of a fully written name) is the same site as "evil.com".
        var parts = u.Host.ToLowerInvariant().TrimEnd('.').Split('.');
        for (var i = 0; i < parts.Length - 1; i++)
            if (set.Contains(string.Join('.', parts[i..]))) return true;
        return false;
    }

    /// <summary>Checks the rules index at most once a day and downloads a newer list when its size and SHA-256 match.</summary>
    public static async Task UpdateAsync(HttpClient http, CancellationToken ct = default)
    {
        var stamp = Path.Combine(AppPaths.Support, "Ad-block", "checked");
        try
        {
            if (File.Exists(stamp) && DateTime.UtcNow - File.GetLastWriteTimeUtc(stamp) < TimeSpan.FromDays(1)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(stamp)!);
            File.WriteAllText(stamp, DateTime.UtcNow.ToString("o"));
            using var index = JsonDocument.Parse(await http.GetStringAsync(Base + "adblock/index.json", ct));
            if (!index.RootElement.GetProperty("files").TryGetProperty(ListPath, out var meta)) return;
            var sha = meta.GetProperty("sha256").GetString();
            var size = meta.GetProperty("size").GetInt64();
            if (size <= 0 || size > 30_000_000) return;
            var current = File.Exists(UpdatedFile) ? File.ReadAllBytes(UpdatedFile) : System.Text.Encoding.UTF8.GetBytes(Bundled() ?? "");
            if (Hex(current) == sha) return;
            var data = await http.GetByteArrayAsync(Base + ListPath, ct);
            if (data.Length != size || Hex(data) != sha) return;
            JsonSerializer.Deserialize<string[]>(data);  // must read as a list
            var tmp = UpdatedFile + ".part";
            await File.WriteAllBytesAsync(tmp, data, ct);
            File.Move(tmp, UpdatedFile, overwrite: true);
            lock (Gate) hosts = null;
        }
        catch (Exception e) when (e is IOException or HttpRequestException or JsonException or UnauthorizedAccessException or TaskCanceledException or KeyNotFoundException or InvalidOperationException) { }
    }

    public static string Hex(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
