using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Balance;
using Gannet.Core.Caps;
using Gannet.Core.Journal;
using Xunit;

namespace Gannet.Shell.Tests;

// Defect 11 & 12 contract pins for BalanceHost / BalancePanelViewModel:
// - BuildPanelViewModel checks all UnknownSignals via Any(...) instead of unknown[0]
//   and preserves the narrow-key / count signal row names.
// - BalanceHost wires TorrentJournal into BalanceService.
public sealed class BalancePanelContractTests : IDisposable
{
    private readonly string _dir;

    public BalancePanelContractTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "bal-panel-contract-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    [SkippableFact]
    public void BuildPanelViewModel_UsesAnyOverUnknownSignals_AndNeverIndexesZero()
    {
        var source = ReadRepoFile("src", "Gannet.Shell", "BalanceHost.cs");
        var start = source.IndexOf("public BalancePanelViewModel BuildPanelViewModel()", StringComparison.Ordinal);
        Assert.True(start >= 0, "BuildPanelViewModel not found in BalanceHost.cs");
        var end = source.IndexOf("public void Dispose()", start, StringComparison.Ordinal);
        Assert.True(end > start, "Dispose not found after BuildPanelViewModel");
        var body = source[start..end];

        Assert.DoesNotContain("[0]", body, StringComparison.Ordinal);
        Assert.True(
            body.Contains(".Any(", StringComparison.Ordinal) || body.Contains(".All(", StringComparison.Ordinal),
            "BuildPanelViewModel must check all entries of UnknownSignals using Any/All.");

        foreach (var name in new[] { "numSeeders", "connections", "uploadSpeed", "downloadSpeed", "activeTorrents" })
            Assert.Contains($"\"{name}\"", body, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void BuildPanelViewModel_MarksSecondAndThirdUnknownSignalsAsUnknown()
    {
        using var journal = new TorrentJournal(Path.Combine(_dir, "panel-journal.db"));
        var resolver = new CapResolver(journal);
        using var host = new BalanceHost(_dir, journal, resolver);

        // First signal (numSeeders) is present; second/third/fourth are missing -> Unknown.
        host.OnEnginePoll(new DownloadManager.BalancePollObservation(
            new Dictionary<string, string> { ["numSeeders"] = "12" },
            ActiveTorrents: 2,
            EngineRunning: true), DateTimeOffset.UtcNow);

        var vm = host.BuildPanelViewModel();
        Assert.Equal("Degraded", vm.Status);
        Assert.Equal("Available", vm.Signals.Single(s => s.Name == "numSeeders").Health);
        Assert.Equal("Unknown", vm.Signals.Single(s => s.Name == "connections").Health);
        Assert.Equal("Unknown", vm.Signals.Single(s => s.Name == "uploadSpeed").Health);
        Assert.Equal("Unknown", vm.Signals.Single(s => s.Name == "downloadSpeed").Health);
        Assert.Equal("Available", vm.Signals.Single(s => s.Name == "activeTorrents").Health);

        // When numSeeders is also missing (seeders:unknown is first), all four narrow keys report Unknown.
        host.OnEnginePoll(new DownloadManager.BalancePollObservation(
            new Dictionary<string, string>(),
            ActiveTorrents: 2,
            EngineRunning: true), DateTimeOffset.UtcNow.AddSeconds(2));

        var vmAllUnknown = host.BuildPanelViewModel();
        Assert.Equal("Degraded", vmAllUnknown.Status);
        Assert.Equal("Unknown", vmAllUnknown.Signals.Single(s => s.Name == "numSeeders").Health);
        Assert.Equal("Unknown", vmAllUnknown.Signals.Single(s => s.Name == "connections").Health);
        Assert.Equal("Unknown", vmAllUnknown.Signals.Single(s => s.Name == "uploadSpeed").Health);
        Assert.Equal("Unknown", vmAllUnknown.Signals.Single(s => s.Name == "downloadSpeed").Health);

        // Runtime BalanceHost wiring also journals balance.signal_unknown via BalanceService.
        var journaled = Assert.Single(journal.Query(kind: "balance.signal_unknown"));
        Assert.True(BalanceJournalKinds.IsBalanceKind(journaled.kind));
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
