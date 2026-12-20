using Nexonic.Core;
using Xunit;

public class DangerousSitesTests
{
    [Fact]
    public void MatchesTheSiteAndItsSubdomainsOnly()
    {
        DangerousSites.Use(new[] { "evil.test" });
        try
        {
            Assert.True(DangerousSites.Contains("https://evil.test/setup.exe"));
            Assert.True(DangerousSites.Contains("http://cdn.EVIL.test/a.zip"));
            Assert.False(DangerousSites.Contains("https://notevil.test/"));
            Assert.False(DangerousSites.Contains("not a link"));
        }
        finally { DangerousSites.Use(null); }
    }

    [Fact]
    public void BundledListReads()
    {
        DangerousSites.Use(null);
        Assert.False(DangerousSites.Contains("https://example.org/"));
    }

    [Fact]
    public void HexIsLowercaseSha256() =>
        Assert.Equal("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855", DangerousSites.Hex([]));
}
