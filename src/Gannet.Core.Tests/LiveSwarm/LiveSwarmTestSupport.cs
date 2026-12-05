using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests.LiveSwarm;

internal static class LiveSwarmTestSupport
{
    internal const string SintelInfoHash = "08ada5a7a6183aae1e09d831df6748d566095a10";
    internal const string SintelMagnet =
        "magnet:?xt=urn:btih:08ada5a7a6183aae1e09d831df6748d566095a10&dn=Sintel" +
        "&tr=udp%3A%2F%2Ftracker.opentrackr.org%3A1337" +
        "&tr=udp%3A%2F%2Fexplodie.org%3A6969" +
        "&tr=udp%3A%2F%2Ftracker.openbittorrent.com%3A6969";

    internal static string? FindAria2c()
    {
        var configured = Environment.GetEnvironmentVariable("GANNET_ARIA2_EXE");
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return configured;

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "publish_out", "aria2c.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    // Fetch the real metadata dictionary through a real aria2 engine. The
    // returned bytes are the engine-saved .torrent artifact, not a fixture.
    internal static async Task<(byte[] Bytes, TorrentPreviewResult Preview)> FetchSintelMetadataAsync(
        string aria2c, string root, CancellationToken ct)
    {
        var metadataDir = Path.Combine(root, "metadata-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(metadataDir);
        await using var engine = await StartEngineAsync(aria2c, root);
        var gid = await engine.AddUriAsync(new[] { SintelMagnet }, new Dictionary<string, string>
        {
            ["dir"] = metadataDir,
            ["bt-metadata-only"] = "true",
            ["bt-save-metadata"] = "true",
            ["seed-time"] = "0"
        });

        try
        {
            string? status = null;
            while (!ct.IsCancellationRequested)
            {
                var node = await engine.TellStatusAsync(gid);
                status = node?["status"]?.ToString();
                if (string.Equals(status, "complete", StringComparison.OrdinalIgnoreCase)) break;
                if (string.Equals(status, "error", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(status, "removed", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("metadata probe ended with status " + status);
                await Task.Delay(250, ct);
            }

            if (!string.Equals(status, "complete", StringComparison.OrdinalIgnoreCase))
                throw new TimeoutException("public metadata probe did not complete");

            string? artifact = null;
            for (var attempt = 0; attempt < 20 && artifact is null; attempt++)
            {
                artifact = Directory.EnumerateFiles(metadataDir, "*.torrent").FirstOrDefault();
                if (artifact is null) await Task.Delay(100, ct);
            }
            if (artifact is null)
                throw new InvalidOperationException("aria2 reported complete but saved no .torrent artifact");

            var bytes = await File.ReadAllBytesAsync(artifact, ct);
            var preview = TorrentPreview.Parse(bytes);
            if (!preview.Available || preview.InfoHashHex != SintelInfoHash)
                throw new InvalidOperationException("metadata verification failed: " + preview.Error);
            return (bytes, preview);
        }
        finally
        {
            try { await engine.ForceRemoveAsync(gid); } catch { }
        }
    }

    internal static async Task<Aria2Engine> StartEngineAsync(string aria2c, string root)
    {
        var dht = Path.Combine(root, "dht.dat").Replace('\\', '/');
        var dht6 = Path.Combine(root, "dht6.dat").Replace('\\', '/');
        var extra = new List<string>
        {
            "--no-conf",
            "--enable-dht=true",
            "--enable-dht6=false",
            "--enable-peer-exchange=true",
            "--bt-enable-lpd=true",
            "--listen-port=" + FreeTcpPort(),
            "--dht-listen-port=" + FreeUdpPort(),
            "--dht-file-path=" + dht,
            "--dht-file-path6=" + dht6
        };
        foreach (var node in TorrentPublicTrackers.DhtBootstrapNodes)
            extra.Add("--dht-entry-point=" + node);

        return await Aria2Engine.StartAsync(new Aria2EngineOptions
        {
            ExecutablePath = aria2c,
            ExtraArguments = extra
        });
    }

    private static int FreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static int FreeUdpPort()
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        socket.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        return ((IPEndPoint)socket.LocalEndPoint!).Port;
    }
}
