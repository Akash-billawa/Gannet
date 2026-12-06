using System;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.Linter;

namespace Gannet.Shell;

// TASK 0.75 (R3): read-only Linter host. Builds a snapshot context from the
// active profile and journals run/finding events. No auto-fix, no engine calls.
public sealed class LinterService : IDisposable
{
    private readonly TorrentJournal _journal;

    public LinterService()
    {
        _journal = new TorrentJournal(Path.Combine(ProfileRoot.JournalRoot, "observer-journal.db"));
        Registry = new LinterRegistry();
        Executor = new LinterExecutor(Registry, _journal);
        Aggregator = new FindingAggregator(_journal);
    }

    public LinterRegistry Registry { get; }
    public LinterExecutor Executor { get; }
    public FindingAggregator Aggregator { get; }

    public System.Collections.Generic.IReadOnlyList<LinterFinding> Run()
    {
        var context = new LinterContext
        {
            EngineOptions = new System.Collections.Generic.Dictionary<string, string>
            {
                ["bt-stop-timeout"] = "0",
                ["seed-ratio"] = "1.0",
                ["remove-control-file"] = "false",
                ["rpc-listen-all"] = "false",
                ["rpc-secret"] = "[REDACTED]",
                ["file-allocation"] = "none"
            },
            MagnetActive = true,
            ScannerEnabled = true,
            Now = DateTimeOffset.UtcNow
        };
        var findings = Executor.Run(context);
        Aggregator.Merge(findings, DateTimeOffset.UtcNow);
        return findings;
    }

    public void Dispose() => _journal.Dispose();
}
