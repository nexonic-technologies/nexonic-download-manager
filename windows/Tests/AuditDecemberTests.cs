using System.Text.Json;
using Nexonic.Core;
using Xunit;

/// <summary>Problems found in the 18 December audit: typed or received text that crashed, a disguised file name, and a
/// saved list a power cut could empty.</summary>
public class AuditDecemberTests
{
    [Fact]
    public void BatchPatternsWithHugeOrForeignNumbersNeverCrash()
    {
        // While "[1-99999999999999999999]" is typed, every keystroke counts the links again.
        Assert.True(BatchPattern.Count("https://x/[1-99999999999999999999].jpg") > BatchPattern.Limit);
        Assert.Single(BatchPattern.Expand("https://x/[1-3:99999999999999999999].jpg"));
        // Digits of other scripts are plain text, not a range.
        Assert.Equal(new[] { "https://x/[\u0661-\u0663].jpg" }, BatchPattern.Expand("https://x/[\u0661-\u0663].jpg"));
        Assert.Equal(new[] { "https://x/01.jpg", "https://x/02.jpg" }, BatchPattern.Expand("https://x/[01-02].jpg"));
    }

    [Fact]
    public void FeedTitlesWithForeignDigitsAreNotEpisodes()
    {
        // Used to throw, after the feed's new items were already marked as seen: they were never downloaded.
        Assert.Null(Feeds.EpisodeKey("Show S\u0660\u0661E\u0660\u0662 1080p"));
        Assert.Equal("show|s01e02", Feeds.EpisodeKey("Show.S01E02.1080p"));
    }

    [Fact]
    public void AnImpossibleDateDoesNotEndAProfileScan()
    {
        var line = ProfileBatch.ParseLine("{\"url\":\"https://www.youtube.com/watch?v=1\",\"title\":\"a\",\"timestamp\":1e20}");
        Assert.NotNull(line);
        Assert.Null(line!.Value.Entry.Date);
    }

    [Fact]
    public void NamesCannotHideTheirRealExtension()
    {
        Assert.Equal("invoice_fdp.exe", FileNames.FromContentDisposition("attachment; filename*=UTF-8''invoice%E2%80%AEfdp.exe"));
        Assert.Equal("a_b_c_.txt", FileNames.Sanitize("a\u200Fb\u2066c\u061C.txt"));
        // Right-to-left scripts and emoji joined with zero-width joiners stay as they are.
        Assert.Equal("\u06A9\u062A\u0627\u0628.pdf", FileNames.Sanitize("\u06A9\u062A\u0627\u0628.pdf"));
        Assert.Equal("\U0001F468\u200D\U0001F469\u200D\U0001F467.png", FileNames.Sanitize("\U0001F468\u200D\U0001F469\u200D\U0001F467.png"));
    }

    [Fact]
    public void AFolderWithTheSameNameTakesTheName()
    {
        var dir = Directory.CreateTempSubdirectory("ndm-unique").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "photos"));
            Assert.Equal(Path.Combine(dir, "photos (1)"), FileNames.Unique("photos", dir));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ASavedListSurvivesAnEmptiedFile()
    {
        var dir = Directory.CreateTempSubdirectory("ndm-safefile").FullName;
        var path = Path.Combine(dir, "downloads.json");
        static int[]? Parse(string s) => JsonSerializer.Deserialize<int[]>(s);
        try
        {
            SafeFile.Write(path, "[1]");
            SafeFile.Write(path, "[1,2]");
            Assert.False(File.Exists(path + ".tmp"));
            Assert.Equal(2, SafeFile.Load(path, Parse)!.Length);
            // What a power cut right after a save can leave: the name, with zeros or nothing in it.
            File.WriteAllBytes(path, new byte[64]);
            Assert.Single(SafeFile.Load(path, Parse)!);
            File.WriteAllText(path, "");
            Assert.Single(SafeFile.Load(path, Parse)!);
            File.Delete(path);
            Assert.Single(SafeFile.Load(path, Parse)!);
        }
        finally { Directory.Delete(dir, true); }
    }
}
