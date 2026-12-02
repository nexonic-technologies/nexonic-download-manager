using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;

namespace Nexonic.Core;

/// <summary>
/// Downloads that stop for a temporary reason (the network dropped, the computer slept, the server was briefly
/// unavailable) are tried again by themselves, from where they stopped: after 30 seconds, then 1, 2, 4 and every 5
/// minutes, and at once when the network comes back. Pausing the download, or a final error (the file is gone, the
/// login is wrong, the disk is full), stops the retries.
/// </summary>
public static class AutoRetry
{
    /// <summary>The wait before retry number <paramref name="n"/> (1 = the first).</summary>
    public static TimeSpan Delay(int n) => TimeSpan.FromSeconds(n <= 1 ? 30 : Math.Min(300, 30 << Math.Min(n - 1, 4)));

    /// <summary>Marks the download to be tried again later and returns the message to show.</summary>
    public static void Plan(DownloadRecord r, DateTime now)
    {
        r.AutoRetries = (r.AutoRetries ?? 0) + 1;
        r.RetryAt = now + Delay(r.AutoRetries.Value);
    }

    /// <summary>No more automatic retries (the download finished, or was paused, stopped or resumed by hand).</summary>
    public static void Clear(DownloadRecord r)
    {
        r.RetryAt = null;
        r.AutoRetries = null;
    }

    public static bool Waiting(DownloadRecord r) => r.Status == DownloadStatus.Failed && r.RetryAt != null;

    public static bool Due(DownloadRecord r, DateTime now) => Waiting(r) && r.RetryAt <= now;

    /// <summary>The network came back or the computer woke up: waiting downloads are tried now.</summary>
    public static void Soon(DownloadRecord r, DateTime now)
    {
        if (Waiting(r) && r.RetryAt > now) r.RetryAt = now;
    }

    /// <summary>True for problems that usually go away by themselves.</summary>
    public static bool IsTemporary(Exception e)
    {
        if (e is AggregateException { InnerException: { } inner }) return IsTemporary(inner);
        if (IsDiskFull(e)) return false;
        return e switch
        {
            HttpRequestException { StatusCode: { } code } => IsTemporaryStatus((int)code),
            HttpRequestException => true,  // no answer: the connection failed
            AuthenticationException => true,  // often a captive portal or a dropped connection during the handshake
            SocketException or TimeoutException => true,
            IOException { InnerException: SocketException } => true,
            IOException when e.GetType() == typeof(IOException) => true,  // "connection closed early", "no data received"
            _ => false,
        };
    }

    /// <summary>Server answers worth waiting for: timeouts, too busy, and server-side failures.</summary>
    public static bool IsTemporaryStatus(int code) => code is 408 or 425 or 429 or >= 500 and <= 599;

    /// <summary>The disk (or the user's quota on it) is full.</summary>
    public static bool IsDiskFull(Exception e)
    {
        for (var x = e; x != null; x = x.InnerException)
        {
            if (x is not IOException io) continue;
            var h = io.HResult & 0xFFFF;
            if (h is 0x70 or 0x27) return true;  // ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL
            if (h is 28 or 122) return true;     // ENOSPC, EDQUOT
            if (io.Message.Contains("No space left", StringComparison.OrdinalIgnoreCase)
                || io.Message.Contains("not enough space", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>A short, plain message for an error, instead of the system's own text.</summary>
    public static string Describe(Exception e)
    {
        if (e is AggregateException { InnerException: { } inner }) return Describe(inner);
        if (IsDiskFull(e)) return "The disk is full. Free up some space, then resume: nothing downloaded so far is lost";
        if (e is HttpRequestException { StatusCode: { } code }) return Status((int)code);
        if (e is HttpRequestException { InnerException: SocketException s }) return Socket(s);
        if (e is IOException { InnerException: SocketException s2 }) return Socket(s2);
        if (e is SocketException s3) return Socket(s3);
        if (e is AuthenticationException || e is HttpRequestException { InnerException: AuthenticationException })
            return "The secure connection to the server failed";
        if (e is HttpRequestException) return "The connection to the server failed";
        return e.Message;
    }

    static string Status(int code) => code switch
    {
        401 => "The server asks for a user name and password (use Properties → Login)",
        403 => "The server refused the download (HTTP 403)",
        404 or 410 => $"The file is no longer on the server (HTTP {code})",
        407 => "The proxy asks for a user name and password (Options → Connection)",
        429 => "The server is busy (HTTP 429)",
        >= 500 => $"The server had a problem (HTTP {code})",
        _ => $"The server answered HTTP {code}",
    };

    static string Socket(SocketException s) => s.SocketErrorCode switch
    {
        SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData => "The server's name could not be found (no internet connection?)",
        SocketError.ConnectionRefused => "The server refused the connection",
        SocketError.TimedOut => "The server did not answer",
        SocketError.NetworkUnreachable or SocketError.NetworkDown or SocketError.HostUnreachable => "No network connection",
        _ => "The connection was lost",
    };

    /// <summary>The message shown while a download waits for its next try.</summary>
    public static string WaitingMessage(string reason, bool startsOver) =>
        startsOver ? $"{reason}. Trying again automatically; this server can't resume, so the file starts over"
                   : $"{reason}. Trying again automatically from where it stopped";

    /// <summary>
    /// Watches for the network coming back and for the computer waking up (a long gap between ticks), so waiting
    /// downloads don't sit out the rest of their wait.
    /// </summary>
    public sealed class Watcher : IDisposable
    {
        readonly Action wake;
        DateTime lastTick = DateTime.UtcNow;

        public Watcher(Action wake)
        {
            this.wake = wake;
            try
            {
                System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged += OnAvailability;
                System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged += OnAddress;
            }
            catch { /* not available here: the timed retries still run */ }
        }

        void OnAvailability(object? s, System.Net.NetworkInformation.NetworkAvailabilityEventArgs e) { if (e.IsAvailable) wake(); }
        void OnAddress(object? s, EventArgs e) => wake();

        /// <summary>Call on every timer tick: a gap of over 30 seconds means the computer was asleep.</summary>
        public void Tick(DateTime utcNow)
        {
            var gap = utcNow - lastTick;
            lastTick = utcNow;
            if (gap > TimeSpan.FromSeconds(30)) wake();
        }

        public void Dispose()
        {
            try
            {
                System.Net.NetworkInformation.NetworkChange.NetworkAvailabilityChanged -= OnAvailability;
                System.Net.NetworkInformation.NetworkChange.NetworkAddressChanged -= OnAddress;
            }
            catch { }
        }
    }
}
