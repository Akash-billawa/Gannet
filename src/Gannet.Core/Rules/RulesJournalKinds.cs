using System;
using System.Linq;

namespace Gannet.Core.Rules;

// TASK 0.83 (F18): centrally registered rules journal event kinds so the redaction
// scan, Timeline, and diagnostics can enumerate them without string duplication.
public static class RulesJournalKinds
{
    public static readonly string[] All =
    {
        "rules.evaluation",
        "rules.triggered",
        "rules.cleared",
        "rules.decision",
        "rules.flag_changed",
        "rules.gate_decision",
        "rules.gate_blocked",
        "rules.action_applied",
        "rules.dryrun_decision",
        "rules.invalid_store"
    };

    public static bool IsRulesKind(string kind) => All.Contains(kind, StringComparer.Ordinal);
}
