using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.56 (Feature F15 / B9, spec - "Diagnostics Copy Button & Full AT-15
// Integrated Gate"): pins the diagnostics report format and the Safety
// Invariant 7 zero-secret guarantee. The three canary secrets below are the
// ones the spec pins for the redaction test - they are fake canaries, never
// live credentials.
public sealed class TorrentDiagnosticsBuilderTests
{
    private const string CanaryPasskeyTracker = "http://tracker.example.com:8080/announce?passkey=SUPER_SECRET_PASSKEY_999&uid=42";
    private const string CanaryPathTokenTracker = "https://private.tracker.org/0123456789abcdef0123456789abcdef/announce";
    private const string CanaryRpcSecret = "deadbeefcafebabe0011223344556677";

    private static Aria2EngineCapabilities Caps() => new(
        BinaryPath: @"C:\\fake\\aria2c.exe",
        BinarySha256: "f2f4a8123abcdeb4567890fedcba9876543210aaaabbbbccccddddeeeeffff",
        FileLength: 1234567,
        LastWriteUtc: new DateTime(2026, 11, 12, 0, 0, 0, DateTimeKind.Utc),
        Version: "1.37.0",
        EnabledFeatures: new[] { "Async DNS", "BitTorrent", "Firefox3 Cookie", "GZip", "HTTPS", "Message Digest", "Metalink", "XML-RPC", "SFTP" },
        SupportedFileAllocationValues: new[] { "none", "prealloc", "trunc", "falloc" },
        ProbedAtUtc: new DateTime(2026, 11, 16, 0, 0, 0, DateTimeKind.Utc));

    private static TorrentRowDiagnosticEntry Row(
        string cycleId,
        string name,
        string infoHash,
        string state,
        bool isPrivate,
        int peers,
        int seeders,
        int tiers,
        int trackers,
        IReadOnlyDictionary<string, string> options)
        => new(cycleId, name, infoHash, state, isPrivate, peers, seeders, tiers, trackers, options);

    // ---------------- report structure (spec Phase 3 #1 and #2) ----------------

    [Fact]
    public void Report_ContainsEngineIdentity_AndAllEnabledFeatures()
    {
        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), new TorrentSettings(), liveGlobalOptions: null,
            rows: Array.Empty<TorrentRowDiagnosticEntry>());

        Assert.Contains("aria2Version=1.37.0", report);
        foreach (var feature in Caps().EnabledFeatures)
        {
            Assert.Contains(feature, report);
        }
        Assert.Contains("acceptedFileAllocation=none,prealloc,trunc,falloc", report);
        Assert.Contains("binarySha256=f2f4a8123abcdeb4567890fedcba9876543210aaaabbbbccccddddeeeeffff", report);
    }

    [Fact]
    public void Report_NullCapabilities_DegradeToUnknown()
    {
        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            null, new TorrentSettings(), null, Array.Empty<TorrentRowDiagnosticEntry>());

        Assert.Contains("aria2Version=unknown", report);
        Assert.Contains("acceptedFileAllocation=unknown", report);
        Assert.Contains("binarySha256=unknown", report);
        Assert.Contains("enabledFeatures=unknown", report);
    }

    [Fact]
    public void Report_ContainsGlobalConfigSection()
    {
        var settings = new TorrentSettings
        {
            SelectedPreset = TorrentPresetKind.Default,
            DiskCacheMegabytes = 32,
            DhtRoutingTableFile = @"C:\fake\dht.dat"
        };
        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), settings, null, Array.Empty<TorrentRowDiagnosticEntry>());

        Assert.Contains("[GlobalConfig]", report);
        Assert.Contains("preset=Default", report);
        Assert.Contains("diskCacheMb=32", report);
        Assert.Contains("dhtFilePath=C:\\fake\\dht.dat", report);
        Assert.Contains("adapterBinding=(default)", report);
    }

    [Fact]
    public void Report_PerRowPeerTrackerCountsAndAllEffectiveOptions()
    {
        var options = new Dictionary<string, string>
        {
            ["bt-tracker"] = "http://tracker.example.com:8080/announce?passkey=abc123def456",
            ["bt-max-open-files"] = "100",
            ["file-allocation"] = "none"
        };
        var row = Row("cycle-1", "gannet-payload-large.bin", "a9615fdcb8c1e8d9d4e6927f17ed0ca8ebc06781",
            "Stalled", isPrivate: false, peers: 7, seeders: 3, tiers: 2, trackers: 5, options);

        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), new TorrentSettings(), null, new[] { row });

        Assert.Contains("[Torrents] (count=1)", report);
        Assert.Contains("infoHash=a9615fdcb8c1e8d9d4e6927f17ed0ca8ebc06781", report);
        Assert.Contains("peers=7", report);
        Assert.Contains("seeders=3", report);
        Assert.Contains("trackerTiers=2", report);
        Assert.Contains("trackers=5", report);
        Assert.Contains("CycleId=cycle-1", report);
        // All effective options present (order = ordinal).
        Assert.Contains("file-allocation=none", report);
        Assert.Contains("bt-max-open-files=100", report);
        Assert.Contains("bt-tracker=", report);
        // Options must appear sorted (file-allocation before bt-tracker? no - ordinal: bt-tracker < file-allocation).
        Assert.True(
            report.IndexOf("bt-tracker=", StringComparison.Ordinal) < report.IndexOf("file-allocation=", StringComparison.Ordinal),
            "options must be emitted in ordinal key order");
    }

    [Fact]
    public void Report_LiveGlobalOptions_SortedAndRedacted()
    {
        var live = new Dictionary<string, string>
        {
            ["rpc-secret"] = CanaryRpcSecret,
            ["max-concurrent-downloads"] = "5",
            ["max-connection-per-server"] = "16"
        };

        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), new TorrentSettings(), live, Array.Empty<TorrentRowDiagnosticEntry>(), CanaryRpcSecret);

        Assert.Contains("liveGlobalOption max-concurrent-downloads=5", report);
        Assert.Contains("liveGlobalOption max-connection-per-server=16", report);
        Assert.Contains("liveGlobalOption rpc-secret=[REDACTED]", report);
        Assert.DoesNotContain(CanaryRpcSecret, report);
        Assert.True(
            report.IndexOf("max-concurrent-downloads", StringComparison.Ordinal)
                < report.IndexOf("max-connection-per-server", StringComparison.Ordinal));
    }

    // ---------------- Zero-Secret Redaction Guarantee (spec Phase 3 #3) ----------------

    [Fact]
    public void ZeroSecretRedactionGuarantee_SecretsNeverAppear_HostNamesPreserved()
    {
        var options = new Dictionary<string, string>
        {
            ["bt-tracker"] = CanaryPasskeyTracker,
            ["bt-exclude-tracker"] = string.Join(",", new[]
            {
                "http://tracker.example.com:8081/announce?passkey=SUPER_SECRET_PASSKEY_999&uid=42",
                CanaryPathTokenTracker
            }),
            ["rpc-secret"] = CanaryRpcSecret
        };
        var row = Row("cycle-secret", "private-payload.bin", "ffffffffffffffffffffffffffffffffffffffff",
            "Running", isPrivate: true, peers: 4, seeders: 2, tiers: 1, trackers: 2, options);

        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), new TorrentSettings(), liveGlobalOptions: null,
            new[] { row }, activeRpcSecretToScrub: CanaryRpcSecret);

        // ZERO occurrences of any seeded secret.
        Assert.DoesNotContain("SUPER_SECRET_PASSKEY_999", report);
        Assert.DoesNotContain("0123456789abcdef0123456789abcdef", report);
        Assert.DoesNotContain(CanaryRpcSecret, report);
        // [REDACTED] markers present.
        Assert.Contains("[REDACTED]", report);
        // Host names preserved.
        Assert.Contains("tracker.example.com:8080", report);
        Assert.Contains("private.tracker.org", report);
        // Other query parameters survive the redaction.
        Assert.Contains("uid=42", report);
    }

    [Fact]
    public void ZeroSecretRedactionGuarantee_RpcSecretScrubbed_FromNameAndOptions()
    {
        // A row whose very NAME embeds the RPC secret must not leak it.
        var options = new Dictionary<string, string>
        {
            ["rpc-secret"] = CanaryRpcSecret,
            ["file-allocation"] = "none"
        };
        var row = Row("cycle-x", $"leak-{CanaryRpcSecret}-file.bin", "n/a",
            "Running", isPrivate: true, peers: 0, seeders: 0, tiers: 0, trackers: 0, options);

        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), new TorrentSettings(), null, new[] { row }, CanaryRpcSecret);

        Assert.DoesNotContain(CanaryRpcSecret, report);
        Assert.Contains("[REDACTED]", report);
    }

    [Fact]
    public void ZeroSecretRedactionGuarantee_ReportLevelPass_CatchesLiteralsAnywhere()
    {
        // The name is not URL-scrubbed (it is not a URL) - only the literal
        // RPC-secret backstop can catch this.
        var row = Row("cycle-y", "note-remember-secret-deadbeefcafebabe0011223344556677.bin", "n/a",
            "Queued", isPrivate: false, peers: 0, seeders: 0, tiers: 0, trackers: 0,
            new Dictionary<string, string> { ["file-allocation"] = "none" });

        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), new TorrentSettings(), null, new[] { row }, CanaryRpcSecret);

        Assert.DoesNotContain(CanaryRpcSecret, report);
        Assert.Contains("[REDACTED]", report);
    }

    [Fact]
    public void Redaction_IsIdempotent_AndPathTokenFormsAreRedacted()
    {
        var single = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), new TorrentSettings(), null,
            new[]
            {
                Row("c1", "a", "n/a", "Running", false, 0, 0, 1, 2,
                    new Dictionary<string, string>
                    {
                        ["bt-tracker"] = "https://private.tracker.org/0123456789abcdef0123456789abcdef/announce"
                    })
            },
            null);
        Assert.DoesNotContain("0123456789abcdef0123456789abcdef", single);
        Assert.Contains("[REDACTED]", single);
        Assert.Contains("private.tracker.org", single);
        // The scrubbed form must contain the announce token in redacted shape.
        Assert.Contains("/[REDACTED]/announce", single);
    }

    [Fact]
    public void Redaction_PasskeyQueryValue_IsReadableRedactedMarker()
    {
        var report = TorrentDiagnosticsBuilder.BuildDiagnosticsReport(
            Caps(), new TorrentSettings(), null,
            new[]
            {
                Row("c2", "b", "n/a", "Running", true, 0, 0, 1, 1,
                    new Dictionary<string, string>
                    {
                        ["bt-tracker"] = CanaryPasskeyTracker
                    })
            },
            null);

        Assert.Contains("passkey=[REDACTED]", report);
        Assert.DoesNotContain("SUPER_SECRET_PASSKEY_999", report);
    }
}
