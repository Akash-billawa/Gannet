using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Linter;

// TASK 0.75 (R1/R3): registry + execution + dedupe. The Linter is read-only:
// it journals findings but never calls changeOption, getPeers, pause or unpause.
public sealed class LinterRegistry
{
    public IReadOnlyList<ILinterRule> Rules { get; }

    public LinterRegistry()
    {
        Rules = new ILinterRule[]
        {
            new RemoveControlFileRule(), new RpcExposureRule(), new TrackerIntervalRule(),
            new StopTimeoutMagnetRule(), new FallocLegacyFsRule(), new FallocPrivilegeRule(),
            new ImplicitSeedRatioRule(), new PathApplyIntentRule(), new ValueNormalizationRule(),
            new PauseMetadataMagnetRule(),
            new ForwardStubRule("multiple-interface-guard", "F23"),
            new ForwardStubRule("stop-timeout-healer", "F2"),
            new ForwardStubRule("global-caps-conflict", "F4/F9")
        };
    }

    public IReadOnlyList<ILinterRule> LiveRules => Rules.Where(r => !r.EvidenceFields.Contains("reason")).ToList();
    public IReadOnlyList<ILinterRule> Stubs => Rules.Where(r => r.EvidenceFields.Contains("reason")).ToList();
}

public sealed class LinterExecutor
{
    private readonly LinterRegistry _registry;
    private readonly TorrentJournal _journal;

    public LinterExecutor(LinterRegistry registry, TorrentJournal journal)
    {
        _registry = registry; _journal = journal;
    }

    public int DefaultPeriodSeconds { get; init; } = 300;

    public IReadOnlyList<LinterFinding> Run(LinterContext context)
    {
        var started = DateTimeOffset.UtcNow;
        _journal.Append(JournalEvent.Create("linter.run",
            evidence: new { started = started.ToString("O"), rule_count = _registry.Rules.Count }));
        var findings = new List<LinterFinding>();
        foreach (var rule in _registry.Rules)
        {
            var f = rule.Evaluate(context);
            if (f is null) continue;
            findings.Add(f);
            _journal.Append(JournalEvent.Create("linter.finding",
                evidence: new { rule_id = f.RuleId, severity = f.Severity.ToString(), evidence = f.EvidenceJson }));
        }
        _journal.Append(JournalEvent.Create("linter.run",
            evidence: new { finished = DateTimeOffset.UtcNow.ToString("O"),
                rule_count = _registry.Rules.Count, finding_count = findings.Count }));
        return findings;
    }
}

public sealed class AggregatedFinding
{
    public string Key { get; set; } = string.Empty;
    public LinterFinding Finding { get; set; } = default!;
    public DateTimeOffset FirstSeen { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public int Count { get; set; }
    public DateTimeOffset? DismissedUntil { get; set; }
}

public sealed class FindingAggregator
{
    private readonly Dictionary<string, AggregatedFinding> _map = new(StringComparer.Ordinal);
    private readonly TorrentJournal? _journal;
    private readonly TimeSpan _dismissalTtl;

    public FindingAggregator(TorrentJournal? journal = null, TimeSpan? dismissalTtl = null)
    {
        _journal = journal; _dismissalTtl = dismissalTtl ?? TimeSpan.FromHours(24);
    }

    public IReadOnlyList<AggregatedFinding> Merge(IEnumerable<LinterFinding> findings, DateTimeOffset now)
    {
        foreach (var f in findings)
        {
            var key = f.RuleId + "|" + f.EvidenceJson;
            if (_map.TryGetValue(key, out var a))
            {
                a.LastSeen = now; a.Count++; a.Finding = f;
            }
            else _map[key] = new AggregatedFinding { Key = key, Finding = f, FirstSeen = now, LastSeen = now, Count = 1 };
        }
        return _map.Values.OrderByDescending(a => a.Finding.Severity).ToList();
    }

    public bool Dismiss(string key, string reason, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(reason) || !_map.TryGetValue(key, out var a)) return false;
        a.DismissedUntil = now.Add(_dismissalTtl);
        _journal?.Append(JournalEvent.Create("linter.dismissed", evidence: new { rule_id = a.Finding.RuleId, reason }));
        return true;
    }

    public IReadOnlyList<AggregatedFinding> Active(DateTimeOffset now)
        => _map.Values.Where(a => a.DismissedUntil is null || a.DismissedUntil <= now).ToList();
}
