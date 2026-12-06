using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using Gannet.Core.Engine;

namespace Gannet.Core.Rules;

// TASK 0.83 (F18, §2): declarative condition->action rules over an immutable fact
// snapshot. Fixed vocabularies only (no eval surface). No delete/remove/file-mutation
// action exists in the vocabulary (G1 / R-83-30 / N6).

public enum RuleFact
{
    // torrent facts (12)
    Status, IsSeeder, DownloadSpeed, UploadSpeed, ProgressPercent, Ratio,
    NumSeeders, NumConnections, ErrorCode, IsPrivate, Lane, HoldReason,
    // environment facts (4)
    ActiveCount, TotalDownloadSpeed, TotalUploadSpeed, EngineRunning,
    // environmental trigger facts (4, appended to preserve numeric serialization)
    AdapterType, Metered, OnBattery, ForegroundApp
}

public enum RuleOp { Eq, Ne, Lt, Le, Gt, Ge, In, NotIn }

// Exactly the five-action vocabulary (§2.6, R-83-29). No destructive action exists.
public enum RuleAction
{
    Pause = 0,
    Resume = 1,
    SetTorrentDownloadLimit = 2,
    SetTorrentUploadLimit = 3,
    ContributeGlobalCap = 4
}

public enum RuleScopeMode { All, Any }

// Preset/scale string for a torrent filter. A scope narrows which torrents a rule applies to.
public sealed record RuleScope(
    bool ApplyToAll = true,
    string? LaneId = null,
    bool? IsPrivate = null,
    string? StatusEquals = null)
{
    public bool Matches(string? laneId, TriBool isPrivate, string? status)
    {
        if (!ApplyToAll)
        {
            if (LaneId is not null && !string.Equals(laneId, LaneId, StringComparison.Ordinal)) return false;
            if (IsPrivate is not null && isPrivate != TriBool.Unknown && isPrivate != Kleene.FromBool(IsPrivate.Value)) return false;
            if (StatusEquals is not null && !string.Equals(status, StatusEquals, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}

public sealed record RulePredicate(RuleFact Fact, RuleOp Op, string Value)
{
    // "In"/"NotIn" expect a comma-separated value list; other ops a scalar.
    public IReadOnlyList<string> Values => Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
}

public sealed record RuleWhen(RuleScopeMode Mode, IReadOnlyList<RulePredicate> Predicates)
{
    public static RuleWhen All(params RulePredicate[] p) => new(RuleScopeMode.All, p);
    public static RuleWhen Any(params RulePredicate[] p) => new(RuleScopeMode.Any, p);
}

public sealed record RuleThen
{
    [JsonConstructor]
    public RuleThen(RuleAction Action, IReadOnlyDictionary<string, string> Parameters)
    {
        this.Action = Action;
        this.Parameters = Parameters ?? new Dictionary<string, string>();
    }

    public RuleThen(RuleAction action) : this(action, new Dictionary<string, string>()) { }

    public RuleAction Action { get; }
    public IReadOnlyDictionary<string, string> Parameters { get; }
}

public sealed record Rule(
    string Id,
    string Name,
    bool Enabled,
    int Order,
    RuleScope Scope,
    RuleWhen When,
    RuleThen Then,
    TorrentAutonomyLevel Autonomy = TorrentAutonomyLevel.AskFirst);

public sealed record Ruleset(
    int Version,
    bool MasterEnabled,
    bool DryRun,
    IReadOnlyList<Rule> Rules)
{
    public static readonly Ruleset Empty = new(1, true, false, Array.Empty<Rule>());
}

public static class RuleBounds
{
    public const int MaxRules = 64;
    public const int MaxPredicatesPerRule = 12;
    public const int MaxNameChars = 120;

    public static bool IsValidCount(int rules) => rules >= 0 && rules <= MaxRules;
    public static bool IsValidPredicates(int count) => count >= 0 && count <= MaxPredicatesPerRule;
    public static bool IsValidName(string? name) => name is not null && name.Length <= MaxNameChars;
}

public static class RuleFactVocabulary
{
    // The 20 facts (16 base + 4 environmental). Fixed; adding a fact requires the provider to exist (no new polling).
    public static readonly IReadOnlySet<RuleFact> All = new HashSet<RuleFact>(Enum.GetValues<RuleFact>());
    public static bool Contains(RuleFact fact) => All.Contains(fact);
}
