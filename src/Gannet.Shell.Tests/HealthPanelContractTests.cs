using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Health;
using Gannet.Core.Journal;
using Xunit;

namespace Gannet.Shell.Tests;

// Defect 13 & 14 contract pins for HealthHost:
// - SetMasterEnabled persists the updated HealthConfig via HealthStore.TrySave
//   while preserving "next snapshot suppresses publication" in HealthService.
// - SetMasterEnabled appends one health.flag_changed journal event with
//   evidence { enabled = <bool> } using the constructor-injected TorrentJournal,
//   without journaling from the poll path.
public sealed class HealthPanelContractTests : IDisposable
{
    private readonly string _dir;

    public HealthPanelContractTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "hl-panel-contract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [SkippableFact]
    public void SetMasterEnabled_SourcePins_CallsTrySave_AndAppendsFlagChanged()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "HealthHost.cs");
        var start = source.IndexOf("public bool SetMasterEnabled(", StringComparison.Ordinal);
        Assert.True(start >= 0, "SetMasterEnabled not found in HealthHost.cs");
        var end = source.IndexOf("public bool IsSubscribed", start, StringComparison.Ordinal);
        Assert.True(end > start, "IsSubscribed not found after SetMasterEnabled");
        var body = source[start..end];

        Assert.Contains("_store.TrySave", body, StringComparison.Ordinal);
        Assert.Contains("health.flag_changed", body, StringComparison.Ordinal);
        Assert.Contains("JournalEvent.Create", body, StringComparison.Ordinal);
        Assert.Contains("MasterEnabled", body, StringComparison.Ordinal);

        var pollStart = source.IndexOf("public void OnEnginePoll(", StringComparison.Ordinal);
        var disposeStart = source.IndexOf("public void Dispose()", pollStart, StringComparison.Ordinal);
        Assert.True(pollStart >= 0 && disposeStart > pollStart, "OnEnginePoll/Dispose not found");
        var pollBody = source[pollStart..disposeStart];
        Assert.DoesNotContain("health.flag_changed", pollBody, StringComparison.Ordinal);
        Assert.DoesNotContain("_journal", pollBody, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void SetMasterEnabled_PersistsToHealthStore_AndSuppressesNextSnapshot()
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, "health-journal.db"));
        using var host = new HealthHost(_dir, journal);
        var published = new List<HealthScoreResult>();
        host.ResultPublished += (_, r) => published.Add(r);

        Assert.True(host.Config.MasterEnabled);

        var disabledResult = host.SetMasterEnabled(false);
        Assert.False(disabledResult);
        Assert.False(host.Config.MasterEnabled);

        var storePath = Path.Combine(_dir, "health.json");
        Assert.True(File.Exists(storePath), "health.json must be written by HealthStore.TrySave");

        var reloaded = new HealthStore(storePath).Load();
        Assert.False(reloaded.MasterEnabled);
        Assert.True(reloaded.IsValid);

        // Next snapshot suppresses publication and clears LatestByTorrent.
        var obs = new DownloadManager.HealthPollObservation(
            "gid-1",
            new Dictionary<string, string>
            {
                ["numSeeders"] = "12",
                ["connections"] = "30",
                ["downloadSpeed"] = "4096",
                ["uploadSpeed"] = "1024",
                ["completedLength"] = "500",
                ["totalLength"] = "1000",
                ["status"] = "active",
                ["seeder"] = "false"
            },
            EngineRunning: true);

        host.OnEnginePoll(new[] { obs }, DateTimeOffset.UtcNow);
        Assert.Empty(published);
        Assert.Equal(1, host.Service.SuppressedCount);
        Assert.Empty(host.Service.LatestByTorrent);

        // Re-enabling persists MasterEnabled=true and allows subsequent snapshots to publish
        // while keeping frozen tracker/swarm_age Unknown disclosures.
        var enabledResult = host.SetMasterEnabled(true);
        Assert.True(enabledResult);
        Assert.True(new HealthStore(storePath).Load().MasterEnabled);

        host.OnEnginePoll(new[] { obs }, DateTimeOffset.UtcNow.AddSeconds(2));
        var result = Assert.Single(published);
        Assert.True(result.Factor(HealthFactorNames.Tracker)?.IsUnknown);
        Assert.True(result.Factor(HealthFactorNames.SwarmAge)?.IsUnknown);
    }

    [SkippableFact]
    public void SetMasterEnabled_DisableAndEnable_AppendsFlagChangedWithEnabledEvidence()
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, "flag-journal.db"));
        using var host = new HealthHost(_dir, journal);

        host.SetMasterEnabled(false);

        var afterDisable = journal.Query(kind: "health.flag_changed")
            .Where(e => HasEnabledFlag(e.evidence_json, expected: false))
            .ToList();
        Assert.Single(afterDisable);

        var countBeforePoll = journal.Count();
        host.OnEnginePoll(new[]
        {
            new DownloadManager.HealthPollObservation(
                "gid-2",
                new Dictionary<string, string> { ["status"] = "active" },
                EngineRunning: true)
        }, DateTimeOffset.UtcNow);
        Assert.Equal(countBeforePoll, journal.Count());

        host.SetMasterEnabled(true);

        var afterEnable = journal.Query(kind: "health.flag_changed")
            .Where(e => HasEnabledFlag(e.evidence_json, expected: true))
            .ToList();
        Assert.Single(afterEnable);
    }

    private static bool HasEnabledFlag(string evidenceJson, bool expected)
    {
        using var doc = JsonDocument.Parse(evidenceJson);
        return doc.RootElement.TryGetProperty("enabled", out var prop)
               && prop.ValueKind == (expected ? JsonValueKind.True : JsonValueKind.False);
    }

    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        if (parts.Length > 0 && parts[0] == "docs")
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }
}
