using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Overrides;

namespace Gannet.Core.Linter;

// TASK 0.75 (R1): read-only linter domain. The Linter recommends; it never
// mutates options, pauses torrents, or touches the override store.
public enum LinterSeverity { Info = 0, Warn = 1, Block = 2 }

public sealed record LinterFinding(
    string RuleId,
    LinterSeverity Severity,
    string EvidenceJson,
    string SuggestedAction,
    string SampleAge,
    bool IsForwardStub = false);

public sealed record LinterTorrent(string Id, bool IsPrivate, bool IsActive, string? InfoHash = null);

public sealed class LinterContext
{
    public IReadOnlyDictionary<string, string> EngineOptions { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> GlobalOptions { get; init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> OverrideValues { get; init; } = new Dictionary<string, string>();
    public IReadOnlyList<LinterTorrent> Torrents { get; init; } = Array.Empty<LinterTorrent>();
    public IReadOnlyList<OverrideReceipt> Receipts { get; init; } = Array.Empty<OverrideReceipt>();
    public string? FilesystemType { get; init; }
    public bool PrivilegePresent { get; init; }
    public bool ProbeAvailable { get; init; } = true;
    public bool ConfigOptIn { get; init; }
    public bool ScannerEnabled { get; init; }
    public bool MagnetActive { get; init; }
    public bool PathApplyIntentOnActive { get; init; }
    public bool PauseMetadataFalseOnMagnetAdd { get; init; }
    public DateTimeOffset Now { get; init; } = DateTimeOffset.UtcNow;
}

public interface ILinterRule
{
    string RuleId { get; }
    LinterSeverity Severity { get; }
    string Category { get; }
    string[] EvidenceFields { get; }
    string OneTest { get; }
    LinterFinding? Evaluate(LinterContext context);
}

public abstract class LinterRuleBase : ILinterRule
{
    public abstract string RuleId { get; }
    public abstract LinterSeverity Severity { get; }
    public abstract string Category { get; }
    public abstract string[] EvidenceFields { get; }
    public abstract string OneTest { get; }
    public abstract LinterFinding? Evaluate(LinterContext context);

    protected LinterFinding Finding(string evidence, string action, LinterSeverity? severity = null, bool stub = false)
        => new(RuleId, severity ?? Severity, evidence, action, "as of " + DateTimeOffset.UtcNow.ToString("HH:mm:ss") + "Z", stub);

    // Severity defaults come from F8's classification table (P-75-05).
    public static LinterSeverity SeverityFor(string option) => OptionClassification.Classify(option) switch
    {
        OptionClass.RESTART_FRESH => LinterSeverity.Block,
        OptionClass.RESTART_RESUME => LinterSeverity.Warn,
        OptionClass.LIVE => LinterSeverity.Info,
        OptionClass.UNSUPPORTED => LinterSeverity.Block,
        _ => LinterSeverity.Info
    };
}
