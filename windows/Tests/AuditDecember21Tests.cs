using System.Text;
using Nexonic.Core;
using Xunit;

/// <summary>Problems found in the 21 December audit: a backup that could set the virus-scan command, a PDF that read
/// itself forever, and links in problem reports that kept a login.</summary>
public class AuditDecember21Tests
{
    [Fact]
    public void ABackupNeverSetsTheScanCommandOrMovesASavedPassword()
    {
        var mine = new AppSettings { ScanEnabled = true, ScanCommand = "my-scanner" };
        mine.Proxy.Mode = ProxyMode.Http; mine.Proxy.Host = "proxy.home"; mine.Proxy.Port = 3128; mine.Proxy.Password = "secret";
        var theirs = new AppSettings { ScanEnabled = true, ScanCommand = "calc.exe" };
        theirs.Proxy.Mode = ProxyMode.Http; theirs.Proxy.Host = "attacker.example"; theirs.Proxy.Port = 3128;
        var json = System.Text.Json.JsonSerializer.Serialize(new Backup.Data { Format = Backup.Format, Version = Backup.Version, Settings = theirs });
        var parsed = Backup.Parse(json).Settings!;
        Assert.False(parsed.ScanEnabled);
        Assert.NotEqual("calc.exe", parsed.ScanCommand);
        Backup.KeepLocal(parsed, mine);
        Assert.Equal("my-scanner", parsed.ScanCommand);
        Assert.True(parsed.ScanEnabled);
        Assert.Equal("", parsed.Proxy.Password);  // a different proxy never gets this computer's password
        parsed.Proxy.Host = "proxy.home";
        Backup.KeepLocal(parsed, mine);
        Assert.Equal("secret", parsed.Proxy.Password);
    }

    [Fact]
    public void APdfWhoseLengthPointsToItselfDoesNotCrash()
    {
        // Object 4's stream length is object 4 itself: reading it used to recurse until the stack overflowed.
        var pdf = Encoding.ASCII.GetBytes(
            "%PDF-1.4\n1 0 obj << /Type /Catalog /Pages 2 0 R >> endobj\n2 0 obj << /Type /Pages /Kids [] /Count 0 >> endobj\n" +
            "4 0 obj << /Length 4 0 R >> stream\nabc\nendstream endobj\ntrailer << /Root 1 0 R /Size 5 >>\n%%EOF\n");
        var e = Record.Exception(() => Shrink.Pdf(pdf, ShrinkLevel.Medium, null));
        Assert.True(e == null || e is not StackOverflowException);
    }

    [Fact]
    public void ProblemReportsDropLoginsAndMagnetDetails()
    {
        var r = new DownloadRecord
        {
            Url = "https://files.example.com/x", Status = DownloadStatus.Failed,
            Error = "Failed for https://alice:hunter2@cdn.example.com/x and magnet:?xt=urn:btih:ABCDEF0123&tr=udp://t.example",
        };
        var text = ProblemReport.Text(r);
        Assert.Contains("https://cdn.example.com/…", text);
        foreach (var secret in new[] { "alice", "hunter2", "ABCDEF0123", "t.example" }) Assert.DoesNotContain(secret, text);
    }

    [Fact]
    public void AiToolsMayOnlyChooseTheirOwnMediaFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assert.True(McpServer.MayUseFolder(Path.Combine(home, "Downloads", "Music")));
        Assert.False(McpServer.MayUseFolder(Path.Combine(home, "Downloads", "..", ".ssh")));
        Assert.False(McpServer.MayUseFolder(Path.Combine(home, ".ssh")));
        Assert.False(McpServer.MayUseFolder("relative/folder"));
    }
}
