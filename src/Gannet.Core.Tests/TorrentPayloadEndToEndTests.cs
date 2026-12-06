using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// End-to-end regression coverage for the "payload target occupied by the
// torrent descriptor" defect, driven against the real aria2c binary with a
// synthetic local .torrent fixture. No network: the fixture announces to an
// unroutable loopback port, so peers never respond - only local hash checks
// and the process exit path are exercised.
public sealed class TorrentPayloadEndToEndTests
{
    private const int PayloadBytesLength = 1024 * 1024; // 1 MiB, deterministic
    private const int PieceLength = 256 * 1024;

    private static byte[] PayloadBytes()
    {
        var bytes = new byte[PayloadBytesLength];
        new Random(20261110).NextBytes(bytes);
        return bytes;
    }

    [SkippableFact]
    public async Task CompletePayloadAlreadyAtTarget_SucceedsViaIntegrityCheck()
    {
        var aria2c = FindAria2c();
        if (aria2c is null) throw Xunit.Sdk.SkipException.ForSkip("aria2c not available in this environment.");

        var dir = NewTempDir();
        try
        {
            var target = Path.Combine(dir, "fixture-payload.bin");
            await File.WriteAllBytesAsync(target, PayloadBytes());
            var descriptor = Path.Combine(dir, "fixture.torrent");
            await File.WriteAllBytesAsync(descriptor, BuildDescriptor());

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var progressTotals = new List<long>();
            var result = await BitTorrentDownloader.RunAsync(
                aria2c, descriptor, dir, "fixture-payload.bin",
                (done, total) => { lock (progressTotals) progressTotals.Add(total); },
                cts.Token, payloadIndex: 1, expectedPayloadSize: PayloadBytesLength);

            Assert.True(result.Completed, result.Error);
            Assert.Equal(PayloadBytesLength, result.WrittenBytes);
            Assert.Equal(PayloadBytes(), await ReadAllBytesWhenFreeAsync(target));
            Assert.False(File.Exists(target + ".aria2"), ".aria2 control file must be removed for a verified complete payload");
        }
        finally { Cleanup(dir); }
    }

    [SkippableFact]
    public async Task DescriptorBytesAtPayloadTarget_NeverReportedComplete_AndNeverOverwritten()
    {
        var aria2c = FindAria2c();
        if (aria2c is null) throw Xunit.Sdk.SkipException.ForSkip("aria2c not available in this environment.");

        var dir = NewTempDir();
        try
        {
            var target = Path.Combine(dir, "fixture-payload.bin");
            var descriptorBytes = BuildDescriptor();
            // The exact failure mode from the field: bencode descriptor bytes
            // sitting at the payload path.
            await File.WriteAllBytesAsync(target, descriptorBytes);
            var descriptor = Path.Combine(dir, "fixture.torrent");
            await File.WriteAllBytesAsync(descriptor, descriptorBytes);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var result = await BitTorrentDownloader.RunAsync(
                aria2c, descriptor, dir, "fixture-payload.bin",
                (_, _) => { }, cts.Token, payloadIndex: 1, expectedPayloadSize: PayloadBytesLength);

            Assert.False(result.Completed);
            Assert.NotNull(result.Error);
            // Depending on timing, aria2 either refuses (file already exists
            // -> actionable exit 13 message) or waits on an unreachable swarm
            // until the token cancels ("Cancelled."). Both outcomes satisfy
            // the safety invariants asserted below.
            // The descriptor bytes must NOT be silently overwritten nor extended.
            Assert.Equal(descriptorBytes, await ReadAllBytesWhenFreeAsync(target));
        }
        finally { Cleanup(dir); }
    }

    [SkippableFact]
    public async Task MissingPayload_WithNoReachableSwarm_DoesNotReportComplete()
    {
        var aria2c = FindAria2c();
        if (aria2c is null) throw Xunit.Sdk.SkipException.ForSkip("aria2c not available in this environment.");

        var dir = NewTempDir();
        try
        {
            var descriptor = Path.Combine(dir, "fixture.torrent");
            await File.WriteAllBytesAsync(descriptor, BuildDescriptor());

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var result = await BitTorrentDownloader.RunAsync(
                aria2c, descriptor, dir, "fixture-payload.bin",
                (_, _) => { }, cts.Token, payloadIndex: 1, expectedPayloadSize: PayloadBytesLength);

            Assert.False(result.Completed);
        }
        finally { Cleanup(dir); }
    }

    // The regression from the field (2026-11-11): the first attempt succeeds
    // and leaves .iso.torrent next to the payload; every RE-RUN dies with
    // exit 13 while aria2 re-saves that descriptor. With --follow-torrent=mem
    // the descriptor is never written, so a stale side file cannot block a
    // re-run deterministically.
    [SkippableFact]
    public async Task PreExistingDescriptorSideFile_ResumeDoesNotDieWithExit13()
    {
        var aria2c = FindAria2c();
        if (aria2c is null) throw Xunit.Sdk.SkipException.ForSkip("aria2c not available in this environment.");

        var descriptor = BuildDescriptor();

        // One-shot loopback server: GET /fixture.torrent -> descriptor bytes.
        var listener = LoopbackListenerBinder.Bind("/", out var prefix);
        _ = Task.Run(async () =>
        {
            try
            {
                var ctx = await listener.GetContextAsync();
                ctx.Response.ContentType = "application/x-bittorrent";
                await ctx.Response.OutputStream.WriteAsync(descriptor);
                ctx.Response.Close();
            }
            catch { /* listener torn down */ }
        });

        var dir = NewTempDir();
        try
        {
            // Stale descriptor side file from a "previous successful run" -
            // byte-identical to what the fixture server serves.
            await File.WriteAllBytesAsync(Path.Combine(dir, "fixture.torrent"), descriptor);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var wall = System.Diagnostics.Stopwatch.StartNew();
            var result = await BitTorrentDownloader.RunAsync(
                aria2c, prefix + "fixture.torrent", dir, "fixture-payload.bin",
                (_, _) => { }, cts.Token, payloadIndex: 1, expectedPayloadSize: PayloadBytesLength);

            // Deterministic: the fixture announces to an unroutable loopback
            // address, so no peer ever arrives; the payload is missing; aria2
            // never completes. The only sane outcome is Cancelled from the
            // token after the full window. Anything else (exit 13, an early
            // error, a missing-binary false pass) fails the test.
            Assert.Equal("Cancelled.", result.Error);
            Assert.False(result.Completed);
            Assert.True(wall.Elapsed > TimeSpan.FromSeconds(5), $"test completed too fast ({wall.Elapsed}) - aria2 may not have actually run");
        }
        finally
        {
            Cleanup(dir);
            try { listener.Stop(); } catch { }
        }
    }

    private static int FreeTcpPort()
    {
        using var probe = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        return ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
    }

    [SkippableFact]
    public async Task TruncatedCompletePayloadAtTarget_WithNoSwarm_DoesNotReportComplete()
    {
        var aria2c = FindAria2c();
        if (aria2c is null) throw Xunit.Sdk.SkipException.ForSkip("aria2c not available in this environment.");

        var dir = NewTempDir();
        try
        {
            var payload = PayloadBytes();
            var target = Path.Combine(dir, "fixture-payload.bin");
            // 40% of the payload, matching a stopped mid-download attempt.
            var truncated = new byte[payload.Length * 2 / 5];
            Buffer.BlockCopy(payload, 0, truncated, 0, truncated.Length);
            await File.WriteAllBytesAsync(target, truncated);

            var descriptor = Path.Combine(dir, "fixture.torrent");
            await File.WriteAllBytesAsync(descriptor, BuildDescriptor());

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var result = await BitTorrentDownloader.RunAsync(
                aria2c, descriptor, dir, "fixture-payload.bin",
                (_, _) => { }, cts.Token, payloadIndex: 1, expectedPayloadSize: PayloadBytesLength);

            Assert.False(result.Completed, "a truncated payload must never be reported complete");
        }
        finally { Cleanup(dir); }
    }

    private static string? FindAria2c()
    {
        var appDir = AppContext.BaseDirectory;
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs", "Gannet", "app", "aria2c.exe");
        foreach (var candidate in new[]
                 {
                     Path.Combine(appDir, "aria2c.exe"),
                     Path.GetFullPath(Path.Combine(appDir, "..", "..", "..", "..", "..", "publish_out", "aria2c.exe")),
                     Path.GetFullPath(Path.Combine(appDir, "..", "..", "..", "..", "..", "src", "Gannet.Shell", "bin", "Release", "net10.0-windows", "win-x64", "publish", "aria2c.exe")),
                     local
                 })
        {
            try { if (File.Exists(candidate)) return candidate; } catch { }
        }
        return null;
    }

    private static async Task<byte[]> ReadAllBytesWhenFreeAsync(string path)
    {
        // aria2c may still be shutting down after cancellation and hold the
        // payload file briefly; wait for the sharing lock to clear.
        for (var attempt = 0; ; attempt++)
        {
            try { return await File.ReadAllBytesAsync(path); }
            catch (IOException) when (attempt < 100)
            {
                await Task.Delay(100);
            }
        }
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "gannet-torrent-it-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Cleanup(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { }
    }

    // A valid single-file descriptor for PayloadBytes: announces to an
    // unroutable loopback address and carries piece hashes matching the
    // payload bytes exactly, so local integrity checks behave deterministically.
    private static byte[] BuildDescriptor()
    {
        var payload = PayloadBytes();
        var pieces = new List<byte>(20 * ((payload.Length + PieceLength - 1) / PieceLength));
        for (var offset = 0; offset < payload.Length; offset += PieceLength)
        {
            var piece = payload.AsSpan(offset, Math.Min(PieceLength, payload.Length - offset));
            pieces.AddRange(SHA1.HashData(piece));
        }
        var info = BDict(
            ("length", Int(payload.Length)),
            ("name", Enc("fixture-payload.bin")),
            ("piece length", Int(PieceLength)),
            ("pieces", EncRaw(pieces.ToArray())));
        return BDict(
            ("announce", Enc("http://127.0.0.1:9/announce")),
            ("info", info));
    }

    private static byte[] Enc(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return Cat(Encoding.ASCII.GetBytes($"{bytes.Length}:"), bytes);
    }

    private static byte[] EncRaw(byte[] bytes) =>
        Cat(Encoding.ASCII.GetBytes($"{bytes.Length}:"), bytes);

    private static byte[] Int(long value) => Encoding.ASCII.GetBytes($"i{value}e");

    private static byte[] BDict(params (string Key, byte[] Value)[] entries) =>
        Cat(new[] { new[] { (byte)'d' } }
            .Concat(entries
                .OrderBy(e => e.Key, StringComparer.Ordinal)
                .SelectMany(e => new[] { Enc(e.Key), e.Value }))
            .Append(new[] { (byte)'e' })
            .ToArray());

    private static byte[] Cat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }
        return result;
    }
}
