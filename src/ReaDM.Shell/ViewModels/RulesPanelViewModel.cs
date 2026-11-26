using System;
using System.Collections.Generic;
using System.Linq;
using ReaDM.Core.Rules;

namespace ReaDM.Shell.ViewModels;

// TASK 0.83 (F18, §5.8): view-model for PANEL-RULES. Ordered list, enabled/conflict
// badges, dry-run toggle, per-torrent "why", and the safety banner. Affordances are
// observed by DeskPet; the pins here cover the view-model shape.
public sealed class RulesPanelViewModel
{
    private Ruleset _ruleset;
    private IReadOnlyList<RuleDecision> _decisions = Array.Empty<RuleDecision>();

    public RulesPanelViewModel(Ruleset? ruleset = null)
    { _ruleset = ruleset ?? Ruleset.Empty; }

    public bool MasterEnabled => _ruleset.MasterEnabled;
    public bool DryRun => _ruleset.DryRun;
    public int RuleCount => _ruleset.Rules.Count;

    public IReadOnlyList<RuleRow> Rows => _ruleset.Rules
        .OrderBy(r => r.Order)
        .Select(r => new RuleRow(
            r.Id, r.Name, r.Enabled, r.Order,
            ConflictBadge(r), "cap" ))
        .ToList();

    public string SafetyBanner => "Rules never delete payload files. Private-torrent rules default to Ask-first.";

    public string WhyFor(string torrentId)
    {
        var d = _decisions.FirstOrDefault(x => x.TorrentId == torrentId);
        if (d is null) return "No decision recorded.";
        var act = d.Action?.ToString() ?? "no action";
        return $"{torrentId}: {act} — {d.Reason} (rule: {d.RuleId ?? "none"})";
    }

    public void LoadDecisions(IEnumerable<RuleDecision> decisions) => _decisions = decisions.ToList();

    public void SetMaster(bool enabled) => _ruleset = _ruleset with { MasterEnabled = enabled };
    public void SetDryRun(bool dryRun) => _ruleset = _ruleset with { DryRun = dryRun };

    public IReadOnlyList<string> ValidationErrors(RulesStoreFacade store) => store.Validate(_ruleset);
    public Ruleset Current => _ruleset;

    private string ConflictBadge(Rule rule)
    {
        var opposite = _ruleset.Rules.Any(o => o.Enabled && o.Id != rule.Id
            && ((o.Then.Action == RuleAction.Pause && rule.Then.Action == RuleAction.Resume)
             || (o.Then.Action == RuleAction.Resume && rule.Then.Action == RuleAction.Pause)));
        return opposite ? "Conflict" : "";
    }
}

public sealed record RuleRow(string Id, string Name, bool Enabled, int Order, string ConflictBadge, string ActionKind);
