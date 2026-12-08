using System.Text;
using System.Text.Json.Nodes;
using Nexonic.Core;
using Xunit;

namespace Nexonic.Tests;

/// <summary>Fixes from the December 2026 security review of the Windows/Linux core.</summary>
public class SecurityFixTests
{
    sealed class Control : IDownloadControl
    {
        public string? Folder;
        public IReadOnlyList<DownloadRecord> AllDownloads() => new List<DownloadRecord>();
        public IReadOnlyList<DownloadQueue> AllQueues() => new List<DownloadQueue> { DownloadQueue.Main() };
        public string QueueName(string id) => "Main queue";
        public List<Guid> AddFromApi(IReadOnlyList<string> urls, string? fileName, string? folder, string? queue, bool start)
        {
            Folder = folder;
            return urls.Select(_ => Guid.NewGuid()).ToList();
        }
        public bool PauseById(Guid id) => false;
        public bool ResumeById(Guid id) => false;
        public bool RemoveById(Guid id) => false;
        public bool StartQueueById(string id) => false;
        public bool StopQueueById(string id) => false;
    }

    [Fact]
    public void AnotherDeviceCannotChooseTheFolder()
    {
        var folder = OperatingSystem.IsWindows() ? @"C:\Users\me\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup" : "/home/me/.config/autostart";
        var body = $"{{\"url\":\"https://example.com/a.exe\",\"folder\":{System.Text.Json.JsonSerializer.Serialize(folder)}}}";
        var remote = new Control();
        Assert.Equal(403, LocalApi.Route("POST", "/v1/downloads", body, remote, remote: true).Status);
        Assert.Null(remote.Folder);
        Assert.Equal(201, LocalApi.Route("POST", "/v1/downloads", "{\"url\":\"https://example.com/a.zip\"}", remote, remote: true).Status);
        var local = new Control();
        Assert.Equal(201, LocalApi.Route("POST", "/v1/downloads", body, local).Status);  // this computer's own scripts still may
        Assert.Equal(folder, local.Folder);
    }

    [Fact]
    public async Task AContentLengthThatIsNotANumberIsABadRequest()
    {
        async Task<LocalApi.Request?> Read(string raw) => await LocalApi.ReadRequest(new MemoryStream(Encoding.ASCII.GetBytes(raw)), CancellationToken.None);
        Assert.Null(await Read("POST /v1/downloads HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: abc\r\n\r\n{}"));
        Assert.Null(await Read("POST /v1/downloads HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: -1\r\n\r\n{}"));
        Assert.Null(await Read("POST /v1/downloads HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: +2\r\n\r\n{}"));
        Assert.Equal("{}", (await Read("POST /v1/downloads HTTP/1.1\r\nHost: 127.0.0.1\r\nContent-Length: 2\r\n\r\n{}"))!.Body);
        Assert.Equal("", (await Read("GET /v1/status HTTP/1.1\r\nHost: 127.0.0.1\r\n\r\n"))!.Body);
    }

    [Fact]
    public async Task TheMcpServerAnswersFieldsOfTheWrongTypeInsteadOfStopping()
    {
        var mcp = new McpServer(_ => true, api: null);
        async Task<JsonObject?> Call(string json) => await mcp.HandleAsync(JsonNode.Parse(json)!.AsObject());
        Assert.Equal(-32600, (await Call("""{"jsonrpc":"2.0","id":1,"method":123}"""))!["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await Call("""{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":5}}"""))!["error"]!["code"]!.GetValue<int>());
        var r = await Call("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"add_download","arguments":{"url":42}}}""");
        Assert.True(r!["result"]!["isError"]!.GetValue<bool>());
        var output = new StringWriter();
        await mcp.RunAsync(new StringReader("{\"id\":4,\"method\":123}\n{\"id\":5,\"method\":\"ping\"}\n"), output);
        Assert.Contains("-32600", output.ToString());
        Assert.Contains("\"id\":5", output.ToString());  // still serving after the bad message
    }

    [Fact]
    public void TheEngineOptionsFileIsPrivateFromTheStart()
    {
        var path = SiteVideo.WriteConfig("--add-header 'Cookie:sid=1'\n")!;
        try
        {
            Assert.Equal("--add-header 'Cookie:sid=1'\n", File.ReadAllText(path));
            if (!OperatingSystem.IsWindows())
                Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        }
        finally { File.Delete(path); }
    }
}
