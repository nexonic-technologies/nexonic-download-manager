using System.Net;
using System.Net.Sockets;

/// <summary>
/// A port the system says is free on 127.0.0.1. A random number in a fixed range is not enough on Windows: some blocks of
/// ports are reserved (Hyper-V, WinNAT), and binding to one fails with "access a socket in a way forbidden".
/// </summary>
static class FreePort
{
    public static int Next()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
    }
}
