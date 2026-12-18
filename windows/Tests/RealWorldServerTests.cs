using System.Diagnostics;
using System.Text.Json;
using Nexonic.Core;
using Xunit;

/// <summary>
/// Real downloads from scripts/bad-server.py, a server that misbehaves the way file hosts do: links that expire (403/404/410,
/// or the site's web page with 200), connections accepted and never answered, ranges ignored or wrong, connections cut,
/// "too many connections" answered with 429/503/403, files that change between pause and resume. Each download must
/// finish with exactly the right bytes, or keep its progress and wait for a fresh link. Skipped when Python is missing.
/// </summary>
public sealed class BadServer : IDisposable
{
    readonly Process? process;
    public string? Url { get; }
    public HttpClient Http { get; } = new();

    public BadServer()
    {
        var script = Path.Combine(Root(), "scripts", "bad-server.py");
        foreach (var python in new[] { "python3", "python" })
        {
            try
            {
                var p = Process.Start(new ProcessStartInfo(python) { ArgumentList = { script }, RedirectStandardOutput = true, UseShellExecute = false });
                if (p == null) continue;
                var line = p.StandardOutput.ReadLine();
                if (int.TryParse(line, out var port)) { process = p; Url = $"http://127.0.0.1:{port}"; return; }
                p.Kill();
            }
            catch { /* this name isn't installed: try the next */ }
        }
    }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "scripts", "bad-server.py"))) d = d.Parent;
        return d?.FullName ?? ".";
    }

    public void Dispose() { try { process?.Kill(); } catch { } }
}

public class RealWorldServerTests(BadServer server) : IClassFixture<BadServer>
{
    static readonly SemaphoreSlim one = new(1, 1);  // scenarios share the server's counters: one at a time

    DownloadRecord Fresh(string scenario)
    {
        var folder = Path.Combine(Path.GetTempPath(), "ndm-badserver", scenario + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(folder);
        return new DownloadRecord { Url = $"{server.Url}/s/{scenario}/file.bin", Folder = folder, FileName = "file.bin" };
    }

    static DownloadRecord RoundTrip(DownloadRecord r) => JsonSerializer.Deserialize<DownloadRecord>(JsonSerializer.Serialize(r))!;

    /// <summary>Runs the download like the app: automatic retries happen at once, and the list is saved and loaded between runs.</summary>
    static async Task<DownloadRecord> Drive(DownloadRecord r, bool auto, Func<Transfer, DownloadRecord, Task>? during = null, int connections = 8)
    {
        for (var run = 0; run < 12; run++)
        {
            var t = new Transfer(r, connections, new SpeedLimiter(), options: new TransferOptions(ReadTimeoutSeconds: 5), autoConnections: auto);
            var task = t.StartAsync();
            if (during != null) { var d = during; during = null; await d(t, r); }
            if (await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(120))) != task)
            {
                t.Pause();
                Assert.Fail($"Stuck: {r.Status} {r.Received}/{r.Size} {r.Error}");
            }
            if (r.Status == DownloadStatus.Failed && r.RetryAt != null) { r = RoundTrip(r); continue; }
            break;
        }
        return r;
    }

    async Task<byte[]> Payload(int version) => await server.Http.GetByteArrayAsync($"{server.Url}/payload/{version}");

    static void AssertFile(DownloadRecord r, byte[] expected)
    {
        Assert.True(r.Status == DownloadStatus.Finished, $"{r.Status}: {r.Error}");
        var path = r.SavedPath!;
        Assert.True(File.ReadAllBytes(path).AsSpan().SequenceEqual(expected), "The saved file has different bytes");
        Assert.Empty(Directory.GetFiles(r.Folder).Where(f => f != path));
    }

    async Task Scenario(Func<Task> body)
    {
        if (server.Url == null)
        {
            // No Python on this machine: skipped, except where the checks require these tests (NDM_REQUIRE_BAD_SERVER=1).
            Assert.True(Environment.GetEnvironmentVariable("NDM_REQUIRE_BAD_SERVER") != "1", "scripts/bad-server.py could not be started (Python is missing)");
            return;
        }
        await one.WaitAsync();
        try { await server.Http.GetAsync($"{server.Url}/reset"); await body(); }
        finally { one.Release(); }
    }

    public static TheoryData<string, bool> Finishing()
    {
        var data = new TheoryData<string, bool>();
        foreach (var s in new[] { "ok", "noranges", "chunked", "closeend", "redirect", "noetag", "ignorerange", "wrongrange", "earlyclose",
                     "shortlength", "flaky500", "hangheaders", "hangbody", "busy429", "busy503", "busy403", "slow" })
            foreach (var auto in new[] { true, false }) data.Add(s, auto);
        return data;
    }

    [Theory, MemberData(nameof(Finishing))]
    public Task FinishesWithTheRightBytes(string scenario, bool auto) => Scenario(async () =>
        AssertFile(await Drive(Fresh(scenario), auto), await Payload(1)));

    [Theory]
    [InlineData("expire403")]
    [InlineData("expire404")]
    [InlineData("expire410")]
    [InlineData("expirehtml")]
    [InlineData("headerhtml")]
    public Task ExpiredLinkKeepsProgressAndContinuesWithAFreshOne(string scenario) => Scenario(async () =>
    {
        var r = await Drive(Fresh(scenario), auto: true);
        Assert.Equal(DownloadStatus.Paused, r.Status);
        Assert.True(r.AwaitingRefresh, r.Error);
        var kept = r.Received;
        Assert.True(kept > 0, "The progress was lost");
        r.Url = $"{server.Url}/s/ok/file.bin"; r.AwaitingRefresh = null; r.Error = null;  // Refresh Link
        AssertFile(await Drive(RoundTrip(r), auto: true), await Payload(1));
    });

    [Fact]
    public Task PauseAndResumeAfterRestartContinues() => Scenario(async () =>
    {
        var r = await Drive(Fresh("slow"), auto: true, connections: 4, during: async (t, rec) =>
        {
            while (rec.Received < 2 * 1024 * 1024) await Task.Delay(50);
            t.Pause();
        });
        Assert.Equal(DownloadStatus.Paused, r.Status);
        AssertFile(await Drive(RoundTrip(r), auto: true), await Payload(1));
    });

    [Theory]
    [InlineData("changed")]
    [InlineData("resized")]
    public Task AFileChangedBetweenPauseAndResumeIsDownloadedAgain(string scenario) => Scenario(async () =>
    {
        var r = await Drive(Fresh(scenario), auto: false, connections: 2, during: async (t, rec) =>
        {
            while (rec.Received < 2 * 1024 * 1024) await Task.Delay(50);
            t.Pause();
        });
        await server.Http.GetAsync($"{server.Url}/s/flipnow/{scenario}");
        var expected = await server.Http.GetByteArrayAsync($"{server.Url}/s/{scenario}/file.bin");
        AssertFile(await Drive(RoundTrip(r), auto: true), expected);
    });

    [Fact]
    public Task TheBrowserKeepsADownloadTheAppCouldNotFetch() => Scenario(async () =>
    {
        async Task<string?> Check(string path, string name = "file.bin") => await Handoff.RefusedAsync(new DownloadJob($"{server.Url}{path}", name));
        Assert.Null(await Check("/s/ok/file.bin"));                       // the app can fetch it: the browser lets go
        Assert.Null(await Check("/page", "index.html"));                  // a web page that is the file itself
        Assert.Contains("web page", await Check("/page"));               // a web page instead of the file
        Assert.Contains("404", await Check("/s/nothing-here"));
        for (var i = 0; i < 2; i++) try { await server.Http.GetByteArrayAsync($"{server.Url}/s/expire403/x"); } catch (HttpRequestException) { }
        Assert.Contains("403", await Check("/s/expire403/file.bin"));     // a link that no longer works for anyone but the browser
    });

    /// <summary>
    /// What IDM does with a big file from a host that limits each connection (and drops it now and then): it opens several
    /// connections and finishes quickly. 120 MB at about 1.3 MB/s per connection, each cut after 15 MB.
    /// </summary>
    [Fact]
    public Task ABigFileFromASlowHostUsesSeveralConnections() => Scenario(async () =>
    {
        var clock = Stopwatch.StartNew();
        var r = await Drive(Fresh("capdrop"), auto: true);
        clock.Stop();
        AssertFile(r, await Payload(9));
        using var stats = JsonDocument.Parse(await server.Http.GetStringAsync($"{server.Url}/stats"));
        var peak = stats.RootElement.GetProperty("capdrop").GetProperty("peak").GetInt32();
        Assert.True(peak >= 4, $"At most {peak} connections at once");
        // One connection would need about 90 seconds; 8 need about 15 (more on a busy test machine).
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), $"Took {clock.Elapsed.TotalSeconds:0} s");
    });

    [Fact]
    public Task SmallAndEmptyFiles() => Scenario(async () =>
    {
        AssertFile(await Drive(Fresh("small"), auto: true), await server.Http.GetByteArrayAsync($"{server.Url}/s/small/x"));
        AssertFile(await Drive(Fresh("empty"), auto: true), Array.Empty<byte>());
    });
}
