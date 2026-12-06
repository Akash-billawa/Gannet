using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using Gannet.Core.Caps;
using Gannet.Core.Engine;
using Gannet.Core.Health;
using Gannet.Core.Journal;
using Gannet.Core.Observer;
using Gannet.Core.Rules;

namespace Gannet.Core.Tests.Health;

// TASK 0.86 (F12, §5): EXACTLY the 16 FROZEN integration pins —
// R-86-{02,09,11,13,14,16,18,26,33,34,35,36,37,38,42,55}.
// Column mapping (per §5): wired-production = 33/34/35/36/37/38/55;
// view-model-only = 42; unit = 02/09/11/13/14/16/18/26.
public sealed class Task086IntegrationTests : IDisposable
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir;

    public Task086IntegrationTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "hl086-integration-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    // ---------------- helpers ----------------

    private string NewJournalPath() => Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".db");

    private static HealthConfig Cfg(bool master = true, int staleAfter = 10000)
        => new(1, master, 0.30, 0.20, 0.20, 0.15, 0.15, 70, 40, 15, staleAfter);

    private static HealthSnapshot Snap(
        long? seeders = 20, long? connections = 100, long? download = 1024, long? upload = 512,
        long? completed = 50, long? total = 100, string? status = "active", bool? seeder = false,
        TriBool engine = TriBool.True, string torrentId = "t-orion",
        DateTimeOffset? built = null, TimeSpan? maxAge = null,
        DateTimeOffset? seedersAsOf = null, DateTimeOffset? connectionsAsOf = null,
        DateTimeOffset? statusAsOf = null, DateTimeOffset? downloadAsOf = null,
        DateTimeOffset? uploadAsOf = null, DateTimeOffset? completedAsOf = null,
        DateTimeOffset? totalAsOf = null, TimeSpan? signalMaxAge = null)
    {
        var b = built ?? T0;
        return HealthSnapshotBuilder.Build(torrentId, b, maxAge ?? HealthSnapshotBuilder.DefaultMaxFactAge,
            seeders, connections, download, upload, completed, total, status, seeder, engine,
            coreAsOf: b, numSeedersAsOf: seedersAsOf ?? b, connectionsAsOf: connectionsAsOf ?? b,
            seederAsOf: b, statusAsOf: statusAsOf ?? b, downloadSpeedAsOf: downloadAsOf ?? b,
            uploadSpeedAsOf: uploadAsOf ?? b, completedLengthAsOf: completedAsOf ?? b,
            totalLengthAsOf: totalAsOf ?? b, signalMaxAge: signalMaxAge);
    }

    private static HealthScoreResult Eval(HealthSnapshot s, HealthConfig? c = null, DateTimeOffset? now = null)
        => HealthEvaluator.Evaluate(s, c ?? Cfg(), now ?? T0);

    private sealed class FakeSource : IHealthSnapshotSource
    {
        public event EventHandler<HealthSnapshot>? SnapshotPublished;
        public void Raise(HealthSnapshot s) => SnapshotPublished?.Invoke(this, s);
    }

    private static IEnumerable<MethodInfo> HealthMethods() => typeof(HealthEvaluator).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.Health")
        .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        .Where(m => !m.IsSpecialName); // property accessors (get_ObservedPieceCounts, ...) are not authored methods

    private static IEnumerable<FieldInfo> HealthFields() => typeof(HealthEvaluator).Assembly.GetTypes()
        .Where(t => t.Namespace == "Gannet.Core.Health")
        .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance));

    // ---------- R-86-02 ----------

    // R-86-02 — wired: no, view-model-only: no, unit: yes
    [Fact] public void Health_FrozenCompositeWithProvenance()
    {
        var b = T0.AddSeconds(-1);
        var s = Snap(seeders: 30, connections: 100, download: 2048, upload: 1024,
            completed: 25, total: 50, status: "active", built: b,
            seedersAsOf: b.AddMilliseconds(-200), connectionsAsOf: b.AddMilliseconds(-300),
            statusAsOf: b.AddMilliseconds(-400), downloadAsOf: b.AddMilliseconds(-500),
            uploadAsOf: b.AddMilliseconds(-600), completedAsOf: b.AddMilliseconds(-700),
            totalAsOf: b.AddMilliseconds(-800));

        Assert.Equal("t-orion", s.TorrentId);
        Assert.Equal(b, s.BuiltAtUtc);
        Assert.Equal(HealthSnapshotBuilder.DefaultMaxFactAge, s.MaxFactAge);
        Assert.Equal(b.AddMilliseconds(-200), s.NumSeeders.AsOfUtc);
        Assert.Equal(b.AddMilliseconds(-300), s.Connections.AsOfUtc);
        Assert.Equal(b.AddMilliseconds(-500), s.DownloadSpeed.AsOfUtc);
        Assert.Equal(b.AddMilliseconds(-600), s.UploadSpeed.AsOfUtc);
        Assert.Equal(b.AddMilliseconds(-800), s.TotalLength.AsOfUtc);
        Assert.Equal(30, s.NumSeeders.Value);
        Assert.Equal(100, s.Connections.Value);
        Assert.Equal(SignalHealth.Available, s.NumSeeders.Health);
        Assert.Equal(SignalHealth.Unknown, s.TrackerAnnounce.Health); // B5
        Assert.Equal(SignalHealth.Unknown, s.SwarmAge.Health);        // B7
        Assert.Equal(JsonSerializer.Serialize(Eval(s)), JsonSerializer.Serialize(Eval(s)));

        // Builder takes narrow-key values + provenance only — no engine/RPC handle.
        var ps = typeof(HealthSnapshotBuilder).GetMethod("Build")!.GetParameters();
        Assert.DoesNotContain(ps, p => p.ParameterType.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ps, p => p.ParameterType.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- R-86-09 ----------

    // R-86-09 — wired: no, view-model-only: no, unit: yes
    [Fact] public void Health_SeedRatioAmongConnected()
    {
        Assert.Equal(0.2, Snap(seeders: 20, connections: 100).SeedRatio!.Value, 9);
        Assert.Equal(0.5, Snap(seeders: 1, connections: 2).SeedRatio!.Value, 9);
        Assert.Null(Snap(seeders: 10, connections: 0).SeedRatio);
        Assert.Null(Snap(seeders: null, connections: 100).SeedRatio);
        var r = Eval(Snap(seeders: 9, connections: 100));
        Assert.Equal(0.09 / HealthEvaluator.SeedRatioFull,
            r.Factor(HealthFactorNames.Seed)!.NormalizedValue!.Value, 9);
        Assert.Contains("among connected peers", HealthFacts.SeedRatioDisclosure, StringComparison.OrdinalIgnoreCase);
    }

    // ---------- R-86-11 ----------

    // R-86-11 — wired: no, view-model-only: no, unit: yes
    [Fact] public void Health_TransferActivityFromSpeeds()
    {
        Assert.Equal(1536.0, Snap(download: 1024, upload: 512).TransferBytesPerSec!.Value, 9);
        Assert.Equal(1024.0, Snap(download: 1024, upload: null).TransferBytesPerSec!.Value, 9);
        Assert.Null(Snap(download: null, upload: null).TransferBytesPerSec);
        var r = Eval(Snap(download: 1024, upload: 512));
        Assert.Equal(1536.0 / HealthEvaluator.TransferFullBytesPerSec,
            r.Factor(HealthFactorNames.Transfer)!.NormalizedValue!.Value, 9);
    }

    // ---------- R-86-13 ----------

    // R-86-13 — wired: no, view-model-only: no, unit: yes
    [Fact] public void Health_TrackerHealthUnknownIfUnavailable()
    {
        var s = Snap();
        Assert.Equal(SignalHealth.Unknown, s.TrackerAnnounce.Health);
        var r = Eval(s);
        var tracker = r.Factor(HealthFactorNames.Tracker)!;
        Assert.True(tracker.IsUnknown);
        Assert.Null(tracker.NormalizedValue);
        Assert.Equal(0.0, tracker.Contribution);
        Assert.Contains(HealthFactorNames.Tracker, r.UnknownFactors);
        Assert.Equal(Confidence.Partial, r.Confidence); // not "healthy"
        Assert.Contains(HealthDoctor.Cases, c => c.Id == "tracker_health_unavailable");
        // B5 CANNOT: no scrape RPC surface anywhere in the background path.
        Assert.DoesNotContain(HealthMethods(),
            m => m.Name.Contains("scrape", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- R-86-14 ----------

    // R-86-14 — wired: no, view-model-only: no, unit: yes
    [Fact] public void Health_ProgressComputed()
    {
        Assert.Equal(0.5, Snap(completed: 50, total: 100).Progress!.Value, 9);
        Assert.Equal(1.0, Snap(completed: 100, total: 100).Progress!.Value, 9);
        var r = Eval(Snap(completed: 50, total: 100));
        Assert.Equal(0.5, r.Factor(HealthFactorNames.Progress)!.NormalizedValue!.Value, 9);
        var errored = Eval(Snap(completed: 50, total: 100, status: "error"));
        Assert.Equal(0.0, errored.Factor(HealthFactorNames.Progress)!.NormalizedValue!.Value, 9);
    }

    // ---------- R-86-16 ----------

    // R-86-16 — wired: no, view-model-only: no, unit: yes
    [Fact] public void Health_SwarmAgeDerivedOrUnknown()
    {
        var s = Snap();
        Assert.Equal(SignalHealth.Unknown, s.SwarmAge.Health); // B7: no added timestamp
        var r = Eval(s);
        var age = r.Factor(HealthFactorNames.SwarmAge)!;
        Assert.True(age.IsUnknown);
        Assert.Equal(0.0, age.Weight); // context only, never in the score
        Assert.Contains(HealthFactorNames.SwarmAge, r.UnknownFactors);
        Assert.Equal(Confidence.Partial, r.Confidence);
    }

    // ---------- R-86-18 ----------

    // R-86-18 — wired: no, view-model-only: no, unit: yes
    [Fact] public void Health_PieceAvailabilityOnDemandOnly()
    {
        Assert.DoesNotContain(typeof(HealthSnapshot).GetProperties().Select(p => p.Name),
            n => n.Contains("Piece", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(HealthConfig).GetProperties().Select(p => p.Name),
            n => n.Contains("Piece", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(HealthMethods(),
            m => m.Name.Contains("Piece", StringComparison.OrdinalIgnoreCase) && m.DeclaringType != typeof(PieceAvailabilityInspector));
        Assert.DoesNotContain(typeof(HealthService).GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public),
            f => f.FieldType.Name.Contains("Piece", StringComparison.OrdinalIgnoreCase));

        var inspector = new PieceAvailabilityInspector();
        var methods = typeof(PieceAvailabilityInspector).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        var inspect = Assert.Single(methods);
        Assert.Equal("Inspect", inspect.Name);
        Assert.Contains(inspect.GetParameters(), p => p.ParameterType.IsGenericType
            && p.ParameterType.GetGenericTypeDefinition() == typeof(Func<,>)); // caller-supplied bounded read
        Assert.DoesNotContain(inspect.GetParameters(), p => p.ParameterType.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase));
        Assert.True(HealthNarrowKeys.IsForbidden("bitfield"));
    }

    // ---------- R-86-26 ----------

    // R-86-26 — wired: no, view-model-only: no, unit: yes
    [Fact] public void Health_EmitsScoreConfidenceBandTogether()
    {
        var result = Eval(Snap(completed: 100, seeders: 100));
        Assert.True(result.HasMeasuredScore);
        Assert.InRange(result.Score, 0, 100);
        Assert.Equal(Confidence.Partial, result.Confidence);
        Assert.Equal(HealthEvaluator.MapBand(result.Score, Cfg()), result.Band);

        var source = new FakeSource();
        HealthScoreResult? published = null;
        using var service = new HealthService(source, Cfg(), () => T0);
        service.ResultPublished += (_, r) => published = r;
        source.Raise(Snap(completed: 100, seeders: 100));
        Assert.NotNull(published);
        Assert.Equal(published!.Score, result.Score);
        Assert.Equal(published.Confidence, result.Confidence);
        Assert.Equal(published.Band, result.Band);
    }

    // ---------- R-86-33 ----------

    // R-86-33 — wired-production (Core-side composition root): yes
    [Fact] public void Health_ProductionCompositionRootWired()
    {
        var source = new FakeSource();
        using var journal = new TorrentJournal(NewJournalPath());
        using var service = new HealthService(source, Cfg(), () => T0, journal);
        Assert.True(service.IsSubscribed);

        var seen = new List<HealthScoreResult>();
        service.ResultPublished += (_, r) => seen.Add(r);
        source.Raise(Snap(torrentId: "t-prod"));
        Assert.Equal(1, service.EvaluationCount);
        Assert.Equal(1, service.PublishedCount);
        Assert.Single(seen);
        Assert.Single(service.LatestByTorrent);
        Assert.Equal("t-prod", service.LastResult!.TorrentId);
        Assert.True(service.LatestByTorrent.ContainsKey("t-prod"));
        // Core owns no timer and no RPC; it rides the source's published snapshot.
        Assert.Empty(HealthFields().Where(f => f.FieldType.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
    }

    // ---------- R-86-34 ----------

    // R-86-34 — wired-production: yes
    [Fact] public void Health_RidesObserverCadenceNoNewLoop()
    {
        var source = new FakeSource();
        using var service = new HealthService(source, Cfg(), () => T0);
        source.Raise(Snap());
        source.Raise(Snap());
        Assert.Equal(2, service.EvaluationCount); // one evaluation per observed snapshot
        Assert.Equal(1500, TorrentObserverSizingBudget.ActivePollIntervalMs); // existing cadence (B8)
        Assert.Equal(5000, TorrentObserverSizingBudget.IdlePollIntervalMs);
        Assert.Contains("numSeeders", new ObserverPollScheduler().NarrowKeys);
        Assert.Empty(HealthFields().Where(f => f.FieldType.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
        Assert.Empty(typeof(HealthService).GetProperties()
            .Where(p => p.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
                     || p.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
    }

    // ---------- R-86-35 ----------

    // R-86-35 — wired-production: yes
    [Fact] public void Health_MasterOffInert()
    {
        var source = new FakeSource();
        using var service = new HealthService(source, Cfg(master: false), () => T0);
        var published = 0;
        service.ResultPublished += (_, _) => published++;
        source.Raise(Snap());
        Assert.Equal(1, service.EvaluationCount);
        Assert.Equal(0, service.PublishedCount);
        Assert.Equal(1, service.SuppressedCount);
        Assert.Equal(0, published);
        Assert.Null(service.LastResult);
        Assert.Empty(service.LatestByTorrent);

        service.Config = Cfg(master: true);
        source.Raise(Snap());
        Assert.Equal(1, service.PublishedCount);
        Assert.Equal(1, published);
        Assert.NotNull(service.LastResult);
    }

    // ---------- R-86-36 ----------

    // R-86-36 — wired-production: yes
    [Fact] public void Health_DisposeUnsubscribes()
    {
        var source = new FakeSource();
        var service = new HealthService(source, Cfg(), () => T0);
        Assert.True(service.IsSubscribed);
        source.Raise(Snap());
        Assert.Equal(1, service.EvaluationCount);
        service.Dispose();
        Assert.False(service.IsSubscribed);
        source.Raise(Snap());
        Assert.Equal(1, service.EvaluationCount); // no evaluation after unsubscribe
        Assert.Null(service.LastResult);
        Assert.Empty(service.LatestByTorrent);
    }

    // ---------- R-86-37 ----------

    // R-86-37 — wired-production: yes
    [Fact] public void Health_ZeroEngineWritesZeroGateCalls()
    {
        Assert.Empty(typeof(HealthEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Health"
                && typeof(ICapContributorProvider).IsAssignableFrom(t)));
        Assert.DoesNotContain(HealthMethods(), m => Regex.IsMatch(m.Name,
            @"\b(Gate|Rpc|Aria2|Apply|Send|Call|Invoke|Request|Delete|SetOption|ChangeOption|WriteOption)\b",
            RegexOptions.IgnoreCase));

        var constants = typeof(HealthEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Health")
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => f.GetRawConstantValue() as string ?? "");
        foreach (var option in new[] { "max-concurrent-downloads", "bt-max-peers",
            "max-overall-download-limit", "max-overall-upload-limit", "follow-torrent" })
            Assert.DoesNotContain(constants, c => c.Contains(option, StringComparison.OrdinalIgnoreCase));

        // No contributor registration surface of any kind.
        Assert.DoesNotContain(HealthMethods(),
            m => m.Name.Contains("Register", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- R-86-38 ----------

    // R-86-38 — wired-production: yes
    [Fact] public void Health_BackgroundZeroRpcOnDemandLabelled()
    {
        var scheduler = new ObserverPollScheduler();
        Assert.Equal(8, HealthNarrowKeys.Consumed.Length);
        foreach (var key in HealthNarrowKeys.Consumed)
        {
            Assert.Contains(key, scheduler.NarrowKeys);
            Assert.False(HealthNarrowKeys.IsForbidden(key));
        }
        Assert.True(HealthNarrowKeys.IsForbidden("bitfield"));
        Assert.True(HealthNarrowKeys.IsForbidden("getPeers"));

        foreach (var method in new[] { "Build", "Evaluate", "OnObserverSnapshot" })
        {
            var m = method == "Build" ? typeof(HealthSnapshotBuilder).GetMethod("Build")!
                : method == "Evaluate" ? typeof(HealthEvaluator).GetMethod("Evaluate")!
                : typeof(HealthService).GetMethod("OnObserverSnapshot")!;
            Assert.DoesNotContain(m.GetParameters(), p =>
                p.ParameterType.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase)
                || p.ParameterType.Name.Contains("Aria2", StringComparison.OrdinalIgnoreCase)
                || p.ParameterType.Name.Contains("Engine", StringComparison.OrdinalIgnoreCase)
                || p.ParameterType.Name.Contains("Piece", StringComparison.OrdinalIgnoreCase));
        }
        Assert.Contains("among observed peers only", PieceAvailabilityResult.DisclosureText, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not guaranteed swarm coverage", PieceAvailabilityResult.DisclosureText, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(HealthMethods(),
            m => m.Name.Contains("Piece", StringComparison.OrdinalIgnoreCase)
                && m.DeclaringType != typeof(PieceAvailabilityInspector));
    }

    // ---------- R-86-42 ----------

    // R-86-42 — view-model-only (Core on-demand data contract): yes
    [Fact] public void HealthPanel_InspectorOnDemandPieceAvailability()
    {
        var calls = 0;
        var inspector = new PieceAvailabilityInspector();
        var result = inspector.Inspect("t-orion", id =>
        {
            calls++;
            return new PieceAvailabilityResult(id,
                new Dictionary<int, int> { [1] = 2, [2] = 3 }, 5, T0, "raw probe value");
        }, T0.AddSeconds(1));

        Assert.Equal(1, calls); // only when explicitly requested
        Assert.Equal("t-orion", result.TorrentId);
        Assert.Equal(2, result.ObservedPieceCounts[1]);
        Assert.Equal(3, result.ObservedPieceCounts[2]);
        Assert.Equal(5, result.ObservedPeers);
        Assert.Equal(T0.AddSeconds(1), result.AsOfUtc);
        Assert.Contains("among observed peers only", result.Disclosure, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("not guaranteed swarm coverage", result.Disclosure, StringComparison.OrdinalIgnoreCase);

        // Never folded into the background badge number (N4).
        var badge = HealthBadgeView.From(Eval(Snap()));
        Assert.DoesNotContain(badge.Factors,
            f => f.Name.Contains("piece", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(badge.Factors,
            f => f.Name.Contains("bitfield", StringComparison.OrdinalIgnoreCase));
    }

    // ---------- R-86-55 ----------

    // R-86-55 — wired-production: yes (includes §9 bounded stress: 500 evaluations)
    [Fact] public void Health_NoNewPollingBackgroundZeroRpc()
    {
        foreach (var type in typeof(HealthEvaluator).Assembly.GetTypes()
            .Where(t => t.Namespace == "Gannet.Core.Health"))
        {
            Assert.Empty(type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance)
                .Where(f => f.FieldType.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
            Assert.Empty(type.GetProperties()
                .Where(p => p.Name.Contains("Poll", StringComparison.OrdinalIgnoreCase)
                         || p.Name.Contains("Timer", StringComparison.OrdinalIgnoreCase)));
        }
        Assert.Empty(HealthFields().Where(f =>
            f.FieldType.Name.Contains("Rpc", StringComparison.OrdinalIgnoreCase)
            || f.FieldType.Name.Contains("Aria2", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(1500, TorrentObserverSizingBudget.ActivePollIntervalMs);

        // Bounded stress: 500 evaluations, varying availability, one torrent id.
        var patterns = new[]
        {
            Snap(seeders: 20, connections: 100, completed: 50, total: 100),
            Snap(seeders: 10, connections: 100, completed: 30, total: 100),
            Snap(seeders: 5, connections: 50, completed: 70, total: 100),
            Snap(seeders: 0, connections: 100, completed: 90, total: 100),
            Snap(seeders: 30, connections: 100, completed: 10, total: 100)
        };
        var source = new FakeSource();
        using var journal = new TorrentJournal(NewJournalPath());
        using var service = new HealthService(source, Cfg(), () => T0, journal);
        for (var i = 0; i < 500; i++)
        {
            // Hold each availability state for 100 evaluations: a repeated
            // identical state must not re-emit a journal event.
            source.Raise(patterns[(i / 100) % patterns.Length]);
            if (i == 99) Assert.Equal(1, service.JournalEmissionCount); // no per-eval flood
        }

        Assert.Equal(500, service.EvaluationCount);
        Assert.Equal(500, service.PublishedCount);
        Assert.Equal(0, service.SuppressedCount);
        Assert.True(service.JournalEmissionCount <= 20,
            $"bounded change-only emissions, got {service.JournalEmissionCount}");
        Assert.Equal(service.JournalEmissionCount, journal.Count());
    }
}
