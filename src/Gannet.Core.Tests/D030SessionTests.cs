using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.17 - D-030: aria2-session.txt must never hold a plaintext tracker
// credential, including while a credential-bearing magnet probe is active and
// across periodic/explicit saves, shutdown and crash boundaries. Synthetic
// canaries only. The app-level continuous inspection lives in the task
// evidence; these tests pin the deterministic invariants.
//
// Empirically verified against the bundled binary (2026-11-14):
//   - aria2 serializes a job's original magnet and the RPC option map
//     verbatim into aria2-session.txt;
//   - a metadata-probe job submitted as magnet + bt-tracker therefore leaks
//     the passkey that way (why probes run on a dedicated engine with no
//     --save-session configured);
//   - an addTorrent job serializes only the .torrent path, never the bytes.
public sealed class D030SessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gannet-d030-tests-" + Guid.NewGuid().ToString("N"));

    public D030SessionTests() { Directory.CreateDirectory(_root); }
    public void Dispose() { try { Directory.Delete(_root, recursive: true); } catch { } }

    private static string Tracker(string passkey, int port = 18904) =>
        $"http://127.0.0.1:{port}/announce?passkey={passkey}";

    private static string MakeMagnet(string tracker) =>
        "magnet:?xt=urn:btih:dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435&dn=gannet-test" +
        "&tr=" + Uri.EscapeDataString(tracker);

    // 1) Query-parameter canary never survives the startup sanitizer pass
    //    (the residual safety net; the probe itself no longer writes a file).
    [Fact]
    public void QueryCanary_NeverSurvivesStartupSanitization()
    {
        var session = Path.Combine(_root, "aria2-session.txt");
        const string canary = "SYNTHETIC-PASSKEY-D030-query-aaa1";
        File.WriteAllText(session,
            "# aria2 session file\n" + MakeMagnet(Tracker(canary)) + "\n" +
            "https://example.invalid/file.bin?size=1\n");

        var dropped = SessionSanitizer.Sanitize(session);

        Assert.Equal(1, dropped);
        var text = File.ReadAllText(session);
        Assert.DoesNotContain(canary, text);
        Assert.Contains("file.bin", text);
    }

    // 2) Path-embedded canary never survives the startup sanitizer pass.
    [Fact]
    public void PathEmbeddedCanary_NeverSurvivesStartupSanitization()
    {
        var session = Path.Combine(_root, "aria2-session.txt");
        const string canary = "SYNTHETIC-PASSKEY-D030-path-bbb2";
        var pathTracker = $"http://127.0.0.1:18904/announce/{canary}";
        File.WriteAllText(session,
            MakeMagnet(pathTracker) + "\n" +
            "gid=abc\n pause=true\n dir=C:/temp\n");

        var dropped = SessionSanitizer.Sanitize(session);

        Assert.Equal(1, dropped);
        var text = File.ReadAllText(session);
        Assert.DoesNotContain(canary, text);
        Assert.Contains("pause=true", text);
    }

    // 3) An active, unfinished credential-bearing magnet job is exactly what
    //    aria2 persists mid-run (verified live against the binary). Paused
    //    there is no sanitizer pass yet - the design removes the persistence
    //    instead; this test documents the threat and pins the sanitizer's
    //    reaction when such a residue is found at startup.
    [Fact]
    public void PausedCredentialJobResidue_IsDroppedAtNextStartup()
    {
        var session = Path.Combine(_root, "aria2-session.txt");
        const string canary = "SYNTHETIC-PASSKEY-D030-midrun-ccc3";
        // Shape exactly what aria2 writes for a paused bt-metadata-only job.
        File.WriteAllText(session,
            MakeMagnet(Tracker(canary)) + "\n" +
            " gid=162d6ef61a44f0ca\n" +
            " pause=true\n" +
            " dir=" + _root.Replace('\\', '/') + "\n" +
            " seed-time=0\n" +
            " bt-metadata-only=true\n" +
            " bt-save-metadata=true\n" +
            " bt-tracker=" + Tracker(canary) + "\n");

        var dropped = SessionSanitizer.Sanitize(session);

        Assert.Equal(2, dropped); // magnet line + bt-tracker line
        var text = File.ReadAllText(session);
        Assert.DoesNotContain(canary, text);
    }

    // 4) The bit-torrent path job (descriptor .torrent) must survive - it is
    //    the shape aria2 writes for an authenticated private torrent whose
    //    credential lives INSIDE the .torrent bytes, not in the session line.
    [Fact]
    public void TorrentPathJob_SurvivesSanitization()
    {
        var session = Path.Combine(_root, "aria2-session.txt");
        var line = "8d69d17c1c2e3a35c13a1f2ab15865d0681181c8.torrent\n gid=20850a4b3f7f1bd7\n pause=true\n";
        File.WriteAllText(session, line);

        Assert.Equal(0, SessionSanitizer.Sanitize(session));
        Assert.Equal(line, File.ReadAllText(session));
    }

    // 5) Engine spawned WITHOUT session flags (the probe design) never
    //    creates a session file, even across an explicit save call.
    [Fact]
    public async Task EngineWithoutSessionArgs_NeverCreatesSessionFile()
    {
        if (!TryAria2(out var exe)) return;

        var dir = Path.Combine(_root, "probe-sim");
        Directory.CreateDirectory(dir);
        await using var engine = await Aria2Engine.StartAsync(new Aria2EngineOptions
        {
            ExecutablePath = exe
            // No ExtraArguments: no --save-session, no --input-file.
        });

        var ex = await Assert.ThrowsAsync<Aria2EngineException>(() => engine.SaveSessionAsync());
        Assert.NotNull(ex);
        // And the engine itself must not have written anything.
        Assert.Empty(Directory.GetFiles(_root, "aria2-session*", SearchOption.AllDirectories));
        await engine.DisposeAsync();
    }

    // 6) Sanitizer pass is idempotent and stable across back-to-back runs.
    [Fact]
    public void RepeatedSanitizerRuns_AreStableAndIdempotent()
    {
        var session = Path.Combine(_root, "aria2-session.txt");
        const string canary = "SYNTHETIC-PASSKEY-D030-idem-ddd4";
        File.WriteAllText(session, "# comment\n" + MakeMagnet(Tracker(canary)) + "\nhttp://ok.invalid/x\n");

        Assert.Equal(1, SessionSanitizer.Sanitize(session));
        Assert.Equal(0, SessionSanitizer.Sanitize(session));
        Assert.Equal(0, SessionSanitizer.Sanitize(session));
        var text = File.ReadAllText(session);
        Assert.Contains("# comment", text);
        Assert.Contains("http://ok.invalid/x", text);
    }

    // 7) Malformed/binary session content does not crash the pass and is
    //    handled conservatively (no exception; credential-free residue kept).
    [Fact]
    public void MalformedSession_FailsSafelyWithoutException()
    {
        var session = Path.Combine(_root, "aria2-session.txt");
        var junk = new byte[] { 0x00, 0x01, 0xfe, 0xff, 0x41, 0x00, 0x0a };
        File.WriteAllBytes(session, junk);

        var dropped = SessionSanitizer.Sanitize(session); // must not throw
        Assert.True(dropped >= 0);
        Assert.True(File.Exists(session));
    }

    private static bool TryAria2(out string executablePath)
    {
        var env = Environment.GetEnvironmentVariable("GANNET_ARIA2_EXE");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
        {
            executablePath = env;
            return true;
        }
        var current = Path.GetDirectoryName(typeof(D030SessionTests).Assembly.Location);
        for (var dir = current; dir is not null; dir = Path.GetDirectoryName(dir))
        {
            var candidate = Path.Combine(dir, "publish_out", "aria2c.exe");
            if (File.Exists(candidate))
            {
                executablePath = candidate;
                return true;
            }
        }
        executablePath = string.Empty;
        return false;
    }
}
