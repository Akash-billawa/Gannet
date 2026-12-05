using System;
using System.Collections.Generic;

namespace Gannet.Core.SoakHarness;

// TASK 0.98 (F28) — validation integration that aggregates and discharges the
// accumulated deferred-soak obligations RES-82-01..RES-97-01 against the real
// shipped app. Bounded, event-driven, disposable profiles only. No new polling
// in production, no fabricated state, RES-97-02 excluded (owner decision).
public enum ResDisposition { Discharged = 0, Partial = 1, Deferred = 2 }

public sealed record SoakConfig(
    int Version = 1,
    bool MasterEnabled = true,
    int MaxDurationMinutes = 30,
    float WorkloadMultiplier = 1.0f,
    string DisposableProfilePath = "%TEMP%\\Gannet\\SoakProfile")
{
    public static SoakConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (MaxDurationMinutes <= 0) errors.Add("duration<=0");
        if (WorkloadMultiplier <= 0) errors.Add("multiplier<=0");
        if (string.IsNullOrWhiteSpace(DisposableProfilePath)) errors.Add("path_empty");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

public sealed record SoakEventRecord(
    string EventId, string Kind, DateTimeOffset AtUtc);

public sealed record ResMatrixRow(
    string ResId, ResDisposition Disposition, string Reason, DateTimeOffset AtUtc);

public sealed record SoakCompletion(
    string RunId, int EventsProcessed, string StopReason, int MatrixRows, DateTimeOffset AtUtc);

// TASK 0.98 v1.1 / AD-98-01: a distinct, named, feature-exercising evidence
// anchor for one RES obligation. One of these per tracked obligation; the row
// disposition and reason are derived from THIS anchor's readback, never a
// blanket string. AnchorName names the real shipped path; Readback is the
// measured proof that path ran; Passed is true only when the readback was
// genuine and satisfied the anchor's own check.
public sealed record SoakSegmentResult(
    string ResId,
    string AnchorName,
    string Readback,
    bool Passed,
    DateTimeOffset AtUtc);

public static class SoakFacts
{
    public const string StopDuration = "duration_reached";
    public const string StopWorkload = "workload_completed";
    public const string ResExcluded = "RES-97-02";

    public const string HonestLimitsDisclosure =
        "0.98 IS the final system soak — it aggregates and discharges the deferred-soak obligations " +
        "RES-82-01 through RES-97-01 from tasks 0.82–0.97. Execution is strictly bounded by MaxDurationMinutes " +
        "or workload completion; there are NO unbounded 24h runs. Real shipped binaries and disposable " +
        "--test-mode --test-profile profiles only — the production profile is never touched. The soak is " +
        "harness-controlled/event-driven; no new polling is added to production code. Existing AutomationIds " +
        "are unchanged (AT-13) — no rebind of pinned UI. No fabricated engine, " +
        "stream or torrent state — real components and real pipelines, with INJECTED_SOURCE used only as a " +
        "source label (never a tier). RES-97-02 (native OS toast) is explicitly EXCLUDED for owner decision. " +
        "Per-RES disposition is DISCHARGED / PARTIAL / DEFERRED with an explicit reason. As of v1.1 per AD-98-01, " +
        "DISCHARGED requires a distinct named feature-exercising evidence anchor for that obligation; a shared " +
        "generic loop alone is PARTIAL (aggregate_soak_only). No self-acceptance — " +
        "every verdict remains reviewer classification, owner acceptance pending.";

    public static readonly string[] JournalKinds =
    {
        "soak.started", "soak.completed", "soak.duration_reached", "soak.workload_completed",
        "soak.matrix_generated", "soak.config_changed", "soak.flag_changed",
        "soak.recovered", "soak.invalid_store"
    };

    // The 16 deferred soak obligations discharged by this final soak.
    public static readonly string[] AllResIds =
    {
        "RES-82-01", "RES-83-01", "RES-84-01", "RES-85-01", "RES-86-01", "RES-87-01",
        "RES-88-01", "RES-89-01", "RES-90-01", "RES-91-01", "RES-92-01", "RES-93-01",
        "RES-94-01", "RES-95-01", "RES-96-01", "RES-97-01"
    };
}
