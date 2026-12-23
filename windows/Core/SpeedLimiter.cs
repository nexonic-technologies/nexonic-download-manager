namespace Nexonic.Core;

/// <summary>Token bucket shared by every transfer. 0 bytes per second means no limit.</summary>
public sealed class SpeedLimiter
{
    readonly object gate = new();
    double rate, tokens;
    int changes;  // counts SetLimit calls: a changed limit ends every wait
    DateTime last = DateTime.UtcNow;

    public SpeedLimiter(int bytesPerSecond = 0) => SetLimit(bytesPerSecond);

    public void SetLimit(int bytesPerSecond)
    {
        lock (gate) { rate = Math.Max(0, bytesPerSecond); tokens = rate; last = DateTime.UtcNow; changes++; }
    }

    /// <summary>Takes bytes from the bucket and returns how long the caller should wait.</summary>
    public TimeSpan Consume(int bytes, DateTime? now = null)
    {
        lock (gate)
        {
            if (rate <= 0) return TimeSpan.Zero;
            var t = now ?? DateTime.UtcNow;
            tokens = Math.Min(rate, tokens + (t - last).TotalSeconds * rate);
            last = t;
            tokens -= bytes;
            return tokens >= 0 ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Min(300, -tokens / rate));
        }
    }

    /// <summary>
    /// How much to read before the next pause: small steps when the limit is low, so many connections share it evenly
    /// and none stays silent for long.
    /// </summary>
    public int Step(int wanted)
    {
        lock (gate) return rate <= 0 ? wanted : Math.Min(wanted, (int)Math.Clamp(rate / 8, 4096, int.MaxValue / 2));
    }

    int Changes { get { lock (gate) return changes; } }

    /// <summary>
    /// Counts bytes against both limits and waits as long as the slower one asks. The whole wait is kept (cutting it short
    /// let many connections together go far over a low limit), but a limit that is changed or switched off ends it at once.
    /// </summary>
    public static async Task PaceAsync(int bytes, SpeedLimiter a, SpeedLimiter b, CancellationToken ct)
    {
        var (seenA, seenB) = (a.Changes, b.Changes);
        var (waitA, waitB) = (a.Consume(bytes), b.Consume(bytes));
        var left = waitA > waitB ? waitA : waitB;
        while (left > TimeSpan.Zero && a.Changes == seenA && b.Changes == seenB)
        {
            var part = left < Slice ? left : Slice;
            await Task.Delay(part, ct);
            left -= part;
        }
    }

    static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(500);
}
