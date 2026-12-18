using System.Diagnostics;
using System.Text;
using Nexonic.Core;
using Xunit;

/// <summary>
/// Random-input tests: every parser that reads text from outside (servers, feeds, pasted lists, the video engine, curl
/// commands, file names) gets thousands of damaged versions of real examples. None may throw an error it doesn't promise
/// or take more than two seconds. Pull requests use a fixed seed (the same inputs every time); the nightly Fuzz workflow
/// sets NDM_FUZZ_SEED and NDM_FUZZ_ROUNDS to try new ones. A failure names the seed, so it can be run again.
/// </summary>
public class FuzzTests
{
    static readonly string[] Seeds =
    {
        "curl 'https://example.com/a.zip' -H 'Cookie: a=b' -H 'Referer: https://x' --compressed -o out.zip -u user:pw --data-raw 'x=1'",
        "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=800000,RESOLUTION=640x360,CODECS=\"avc1,mp4a\"\nlow.m3u8\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",URI=\"a.m3u8\"\n",
        "#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\",IV=0x00112233445566778899aabbccddeeff\n#EXT-X-MAP:URI=\"init.mp4\",BYTERANGE=\"100@0\"\n#EXTINF:4.0,\n#EXT-X-BYTERANGE:1000@100\nseg1.ts\n#EXT-X-ENDLIST\n",
        "<rss><channel><item><title>Show S01E02 1080p</title><enclosure url=\"https://x/a.torrent\" length=\"123\"/><link>https://x</link><guid>1</guid><pubDate>Mon, 01 Jan 2024 00:00:00 GMT</pubDate></item></channel></rss>",
        "<feed xmlns=\"http://www.w3.org/2005/Atom\"><entry><title>a</title><link href=\"https://x/b.zip\"/><id>q</id></entry></feed>",
        "https://a.com/x.zip\nhttps://b.com/y.zip\thttp://c/d e https://x/[01-10].jpg",
        "{\"tag_name\":\"v1.2.3\",\"html_url\":\"https://x\",\"assets\":[{\"name\":\"a\",\"browser_download_url\":\"https://g\",\"digest\":\"sha256:ab\"}],\"body\":\"## 1.2.3\\n- x\"}",
        "{\"_type\":\"playlist\",\"title\":\"t\",\"entries\":[{\"url\":\"https://y/1\",\"title\":\"a\",\"id\":\"1\",\"ie_key\":\"Youtube\"},{\"id\":\"2\"}]}",
        "{\"id\":\"1\",\"url\":\"https://www.youtube.com/watch?v=1\",\"title\":\"x\",\"duration\":12.5,\"playlist_uploader\":\"me\",\"timestamp\":1700000000}",
        "zsync: 0.6.2\nFilename: a\nBlocksize: 2048\nLength: 10000\nHash-Lengths: 2,2,5\nURL: a\nSHA-1: 00\n\n\u0001\u0002",
        "Some org:1.2.3.4-1.2.3.255\n001.002.003.004 - 001.002.003.010 , 000 , x\n# c\n::1-::ff",
        "<?xml version=\"1.0\"?><metalink xmlns=\"urn:ietf:params:xml:ns:metalink\"><file name=\"a.iso\"><size>10</size><hash type=\"sha-256\">ab</hash><url priority=\"1\">https://m1/a.iso</url></file></metalink>",
        "sha-256=:AAAA:, md5=:BBBB:",
        "attachment; filename*=UTF-8''%E2%82%AC%20rates.pdf; filename=\"=?UTF-8?B?w6kudHh0?=\"",
        "Mon-Fri 09:00-17:00 300\nDaily 23:00-07:00 0\nweekends 10:00-12:00 50",
    };

    static readonly string[] Pieces =
    {
        "\"", "'", "\\", "\n", "\r", "%", "%%", "=:", ":", "@", "-", "--", "<", ">", "&", "&#x0;", "]]>", "\u202E", "\0",
        "99999999999999999999", "-1", "\u0663", "\U0001F389", "\t", " ", "#EXT-X-STREAM-INF:", "BYTERANGE=", "0x", "${", "{", "}",
        "[", "]", "\uD800", "1e308", "NaN", "-0", "=?", "?=", "''",
    };

    static string Mutate(Random rng, string s)
    {
        var sb = new StringBuilder(s);
        for (int i = 0, n = rng.Next(1, 8); i < n; i++)
        {
            var at = sb.Length == 0 ? 0 : rng.Next(sb.Length);
            switch (rng.Next(5))
            {
                case 0: if (sb.Length > 0) sb.Remove(at, Math.Min(sb.Length - at, rng.Next(1, 6))); break;
                case 1: sb.Insert(at, Pieces[rng.Next(Pieces.Length)]); break;
                case 2: sb.Insert(at, (char)rng.Next(0, 0x3000)); break;
                case 3: if (sb.Length > 0) sb[at] = (char)rng.Next(32, 127); break;
                case 4: sb.Insert(at, sb.ToString(at, Math.Min(sb.Length - at, rng.Next(1, 30)))); break;
            }
        }
        return sb.ToString();
    }

    /// <summary>Each parser, with the errors it is allowed to throw for broken input.</summary>
    static readonly (string Name, Action<string> Run, Type[] Allowed)[] Parsers =
    {
        ("curl", s => CurlCommand.Parse(s), []),
        ("curl split", s => CurlCommand.Split(s), [typeof(FormatException)]),  // "A quote is not closed."
        ("hls", s => HLS.Parse(s, new Uri("https://h/p/index.m3u8")), [typeof(HLS.Failure)]),
        ("hls attributes", s => HLS.Attributes(s), []),
        ("feeds", s => Feeds.Parse(s), [typeof(System.Xml.XmlException)]),
        ("feed size", s => Feeds.ParseSize(s), []),
        ("episode", s => Feeds.EpisodeKey(s), []),
        ("links", s => Links.Split(s), []),
        ("unwrap", s => Links.Unwrap(s), []),
        ("direct", s => Links.Direct(s), []),
        ("download lists", s => DownloadLists.Read(s), []),
        ("updates", s => Updates.Parse(s), []),
        ("release notes", s => Updates.Notes(s, "0.1.0"), []),
        ("playlists", s => Playlists.Parse(s), []),
        ("profile batch line", s => ProfileBatch.ParseLine(s), []),
        ("instagram page", s => InstagramPage.Read(s), []),
        ("zsync", s => ZsyncControl.Parse(Encoding.UTF8.GetBytes(s)), []),
        ("blocklist", s => TorrentBlocklist.Parse(new StringReader(s)), []),
        ("metalink", s => Metalink.Parse(s), [typeof(System.Xml.XmlException)]),
        ("server hash", s => ServerHash.Parse(s).ToList(), []),
        ("content disposition", s => FileNames.FromContentDisposition(s), []),
        ("name repair", s => FileNames.Repair(s), []),
        ("name from link", s => FileNames.FromUrl(s), []),
        ("sanitize", s => FileNames.Sanitize(s), []),
        ("batch pattern", s => BatchPattern.Count(s), []),
        ("speed schedule", s => SpeedSchedule.Parse(s), []),
    };

    [Fact]
    public void ParsersSurviveDamagedInput()
    {
        var seed = int.TryParse(Environment.GetEnvironmentVariable("NDM_FUZZ_SEED"), out var s) ? s : 20261218;
        var rounds = int.TryParse(Environment.GetEnvironmentVariable("NDM_FUZZ_ROUNDS"), out var r) ? r : 2000;
        var rng = new Random(seed);
        // One example per parser and error: the first input that showed it.
        var problems = new Dictionary<string, string>();
        for (var round = 0; round < rounds && problems.Count < 20; round++)
            foreach (var example in Seeds)
            {
                var input = Mutate(rng, example);
                foreach (var (name, run, allowed) in Parsers)
                {
                    var clock = Stopwatch.StartNew();
                    try { run(input); }
                    catch (Exception e) when (!allowed.Contains(e.GetType()))
                    {
                        problems.TryAdd($"{name}: {e.GetType().Name}", $"{e.Message} — input {Escape(input)}");
                    }
                    catch { }
                    if (clock.ElapsedMilliseconds > 2000) problems.TryAdd($"{name}: slow", $"{clock.ElapsedMilliseconds} ms — input {Escape(input)}");
                }
            }
        Assert.True(problems.Count == 0, $"NDM_FUZZ_SEED={seed} NDM_FUZZ_ROUNDS={rounds}\n" + string.Join("\n", problems.Select(p => $"{p.Key}: {p.Value}")));
    }

    /// <summary>The input as a C# string literal, exactly (also lone surrogates and control characters), for a new test.</summary>
    static string Escape(string s)
    {
        var sb = new StringBuilder("\"");
        foreach (var c in s.Length > 400 ? s[..400] : s)
            sb.Append(c is '"' or '\\' ? "\\" + c : c < ' ' || c > '~' ? $"\\u{(int)c:X4}" : c.ToString());
        return sb.Append('"').ToString();
    }
}
