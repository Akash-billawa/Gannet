using System;
using System.Collections.Generic;

namespace Gannet.Core.Rules;

// TASK 0.83 (F18, §8): Doctor cases. Each names its test, confidence basis and
// autonomy default; never auto-fixes payload. Pure data for the Shell Doctor panel.
public sealed record RuleDoctorCase(string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

public static class RuleDoctor
{
    public static readonly IReadOnlyList<RuleDoctorCase> Cases = new[]
    {
        new RuleDoctorCase("invalid_store", "Load/validate ruleset JSON", "parse + schema validation result", "AskFirst", "Invalid ruleset on start leaves rules inert."),
        new RuleDoctorCase("stale_facts", "Snapshot age vs maxFactAge", "snapshot BuiltAtUtc vs now", "AskFirst", "Stale snapshot suppresses all actions."),
        new RuleDoctorCase("persistent_unknown", "Unknown fact on an enabled rule", "count of unknown_fact reasons over window", "AskFirst", "Repeated unknown facts mean incomplete data; rules do not fire."),
        new RuleDoctorCase("gate_blocked_storm", "Repeated gate_blocked for one torrent", "edge-triggered count per cooldown", "AdviseOnly", "A held condition past cooldown signals a mis-scoped rule."),
        new RuleDoctorCase("ruleset_disabled", "MasterEnabled false with rules present", "ruleset flag + rule count", "AskFirst", "Rules stored but disabled — user may expect automation."),
        new RuleDoctorCase("resolver_inert", "UseCapResolver=false", "ResolverFeatureFlags.UseCapResolver", "AdviseOnly", "Cap-contribution rules are inert while C1 is off."),
        new RuleDoctorCase("version_newer", "Ruleset version > supported", "version field", "AskFirst", "Newer store version not understood; rules inert.")
    };

    public const int CurrentVersion = 1;
}
