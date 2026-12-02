namespace Nexonic.Core;

public static class SegmentPlanner
{
    public const long MinSegment = 512 * 1024;
    public const long MinSplit = 1 << 20;

    /// <summary>Equal segments of at least <paramref name="minSegment"/> (512 KB), between 1 and <see cref="Limits.MaxConnections"/> of them.</summary>
    public static List<Segment> Plan(long? size, int connections, long minSegment = MinSegment)
    {
        if (size is not > 0) return new() { new Segment { Id = 0, Start = 0, End = -1, Durable = 0 } };
        var n = (int)Math.Max(1, Math.Min(Math.Min(connections, Limits.MaxConnections), Math.Max(1, size.Value / Math.Max(1, minSegment))));
        var basis = size.Value / n;
        var list = new List<Segment>();
        long start = 0;
        for (var i = 0; i < n; i++)
        {
            var end = i == n - 1 ? size.Value - 1 : start + basis - 1;
            list.Add(new Segment { Id = i, Start = start, End = end, Durable = 0 });
            start = end + 1;
        }
        return list;
    }

    /// <summary>Halves the unfinished segment with the most bytes left (at least 1 MB, or two minimum parts).</summary>
    public static (int Index, long NewEnd, Segment Added)? SplitLargest(IReadOnlyList<Segment> segments, int nextId, long minSegment = MinSegment)
    {
        int best = -1;
        long bestLeft = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            if (s.End >= 0 && !s.IsComplete && s.Remaining > bestLeft) { best = i; bestLeft = s.Remaining; }
        }
        if (best < 0 || bestLeft < Math.Max(MinSplit, 2 * minSegment)) return null;
        var seg = segments[best];
        var mid = seg.Start + seg.Written + bestLeft / 2;
        return (best, mid - 1, new Segment { Id = nextId, Start = mid, End = seg.End, Durable = 0 });
    }
}

/// <summary>Limits shared by every part of the app.</summary>
public static class Limits
{
    /// <summary>Connections per download (Options and site settings): 1 to 256. Servers often limit how many they allow;
    /// the planner never makes parts smaller than 512 KB, so small files still use few connections.</summary>
    public const int MaxConnections = 256;
}
