using System.IO.Compression;
using Nexonic.Core;
using Xunit;

namespace Nexonic.Tests;

public sealed class ArchiveTests
{
    [Fact]
    public void UnzipsIntoNewFolderAndSkipsEntriesOutsideIt()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ndm-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var zip = Path.Combine(dir, "Photos.zip");
            using (var a = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(a.CreateEntry("a/b.txt").Open())) w.Write("hi");
                using (var w = new StreamWriter(a.CreateEntry("../outside.txt").Open())) w.Write("x");
                a.CreateEntry("empty/");
            }
            var first = Archives.ExtractZip(zip);
            var second = Archives.ExtractZip(zip);
            Assert.Equal("Photos", Path.GetFileName(first));
            Assert.Equal("Photos (2)", Path.GetFileName(second));
            Assert.Equal("hi", File.ReadAllText(Path.Combine(first, "a", "b.txt")));
            Assert.True(Directory.Exists(Path.Combine(first, "empty")));
            Assert.False(File.Exists(Path.Combine(dir, "outside.txt")));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AZipWithTheSameNameTwiceKeepsTheFirstAndDoesNotFail()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ndm-zip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var zip = Path.Combine(dir, "Twice.zip");
            using (var a = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(a.CreateEntry("same.txt").Open())) w.Write("first");
                using (var w = new StreamWriter(a.CreateEntry("same.txt").Open())) w.Write("second");
            }
            var folder = Archives.ExtractZip(zip);
            Assert.Equal("first", File.ReadAllText(Path.Combine(folder, "same.txt")));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void AnOverlongRarPartNumberIsNotTheFirstPart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ndm-rar-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var odd = Path.Combine(dir, "set.part99999999999999999999.rar");
            var first = Path.Combine(dir, "set.part1.rar");
            File.WriteAllText(odd, "");
            File.WriteAllText(first, "");
            Assert.False(Archives.IsArchive(odd));  // no crash on a number too long to read
            Assert.True(Archives.IsArchive(first));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }

    [Fact]
    public void NewSettingsDefaultToToolbarShownAndUnzipOff()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<AppSettings>("{}")!;
        Assert.True(s.ShowToolbar);
        Assert.True(s.ToolbarText);
        Assert.False(s.ExtractZips);
    }
}
