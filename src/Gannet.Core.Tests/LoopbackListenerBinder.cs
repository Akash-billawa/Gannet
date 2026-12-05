using System.Net;

namespace Gannet.Core.Tests;

/// <summary>
/// WP-M6: deterministic loopback HttpListener binding under full-suite parallel
/// load. A free-port probe can be stolen by another test before AddPrefix runs;
/// retry with a fresh port instead of failing the test.
/// </summary>
internal static class LoopbackListenerBinder
{
    public static HttpListener Bind(string path, out string prefix)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            var port = FindFreePort();
            prefix = $"http://127.0.0.1:{port}/{path.TrimStart('/')}";
            var listener = new HttpListener();
            try
            {
                listener.Prefixes.Add(prefix);
                listener.Start();
                return listener;
            }
            catch (HttpListenerException)
            {
                try { listener.Close(); } catch { }
                Thread.Sleep(20 + attempt * 10);
            }
        }
        throw new InvalidOperationException("Could not bind loopback HttpListener after retries.");
    }

    private static int FindFreePort()
    {
        using var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try { return ((IPEndPoint)probe.LocalEndpoint).Port; }
        finally { probe.Stop(); }
    }
}
