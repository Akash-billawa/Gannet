using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Health;

// TASK 0.86 (F12, §2): configuration, frozen vocabularies and the published
// result model for read-only Health Score diagnostics. Mirrors the 0.84 F25 /
// 0.85 F4 model style. F12 registers NO C1 contributor, calls NO Gate and
// writes NO engine option — this namespace is diagnostics only.

// §2.4 signal health. Three-valued: absence of evidence is Unknown, never zero
// and never a clean bill of health. Stale is Unknown-equivalent for scoring.
public enum SignalHealth
{
    Available = 0,
    Unknown = 1,
    Stale = 2
}

public enum HealthBand
{
    Good = 0,
    Fair = 1,
    Poor = 2,
    Critical = 3
}

public enum Confidence
{
    Full = 0,
    Partial = 1,
    None = 2
}

// §2.2 configuration. Weights sum to 1.00; band thresholds are strictly
// ordered. Invalid values are NEVER clamped: the evaluator/service go inert
// and a Doctor case is raised (§2.1 / R-86-21 / R-86-23).
public sealed record HealthConfig(
    int Version = 1,
    bool MasterEnabled = true,
    double SeedWeight = 0.30,
    double TransferWeight = 0.20,
    double TrackerWeight = 0.20,
    double ProgressWeight = 0.15,
    double ConnectionWeight = 0.15,
    int GoodThreshold = 70,
    int FairThreshold = 40,
    int PoorThreshold = 15,
    int StaleAfterMs = 10000)
{
    public static HealthConfig Default => new();
    public static readonly HealthConfig Defaults = new();

    public double WeightSum => SeedWeight + TransferWeight + TrackerWeight + ProgressWeight + ConnectionWeight;

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (SeedWeight < 0 || SeedWeight > 1 || TransferWeight < 0 || TransferWeight > 1
            || TrackerWeight < 0 || TrackerWeight > 1 || ProgressWeight < 0 || ProgressWeight > 1
            || ConnectionWeight < 0 || ConnectionWeight > 1)
            errors.Add("weight_out_of_range");
        // STRICT sum-to-one. 1e-9 absorbs binary representation noise only;
        // a genuinely different sum (0.99 / 1.01) is rejected, never clamped.
        if (Math.Abs(WeightSum - 1.0) > 1e-9) errors.Add("weights_not_sum_one");
        if (PoorThreshold < 0 || GoodThreshold > 100) errors.Add("threshold_out_of_range");
        // Strict ordering: Critical < Poor < Fair < Good. Boundaries are
        // unambiguous (score == threshold belongs to that named band).
        if (!(PoorThreshold < FairThreshold && FairThreshold < GoodThreshold))
            errors.Add("thresholds_not_strict");
        if (StaleAfterMs < 0) errors.Add("stale_after<0");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

// Stable factor keys. These are the names carried in HealthFactor.Name and in
// the coverage scope; they are not aria2 field names.
public static class HealthFactorNames
{
    public const string Seed = "seed";
    public const string Transfer = "transfer";
    public const string Tracker = "tracker";
    public const string Progress = "progress";
    public const string Connection = "connection";
    public const string SwarmAge = "swarm_age";

    public static readonly string[] Weighted =
        { Seed, Transfer, Tracker, Progress, Connection };

    public static readonly string[] All =
        { Seed, Transfer, Tracker, Progress, Connection, SwarmAge };
}

// Coverage scope travels WITH the result (0.84 D-84-02 / 0.85 precedent):
// which factors are in the v1 background badge, which are required, and which
// are not Available. v1 always reports tracker + swarm_age as unknown.
public sealed record CoverageScope(
    IReadOnlyList<string> EnabledFactors,
    IReadOnlyList<string> RequiredFactors,
    IReadOnlyList<string> UnknownFactors)
{
    public bool Covers(string factor) => EnabledFactors.Any(
        x => string.Equals(x, factor, StringComparison.OrdinalIgnoreCase));
    public bool Requires(string factor) => RequiredFactors.Any(
        x => string.Equals(x, factor, StringComparison.OrdinalIgnoreCase));
}

// One factor of the breakdown. NormalizedValue == null means Unknown — it is
// never 0. Contribution is weight * normalized for an available factor and 0
// for an unknown one (unknowns are excluded from the weighted numerator).
public sealed record HealthFactor(
    string Name,
    double Weight,
    double? NormalizedValue,
    double Contribution)
{
    public bool IsAvailable => NormalizedValue is not null;
    public bool IsUnknown => NormalizedValue is null;
}

// §2.1 published result. Score is always present as data, but a result with
// Confidence == None (or stale) is NOT a measured number: DisplayScore is null
// and the badge renders "—" (§2.3 / §2.4 / R-86-10 / R-86-25).
public sealed record HealthScoreResult(
    string TorrentId,
    int Score,
    HealthBand Band,
    Confidence Confidence,
    IReadOnlyList<HealthFactor> Factors,
    DateTimeOffset AsOf,
    int StaleAfterMs,
    string Reason,
    int AgeMs,
    bool IsStale,
    IReadOnlyList<string> UnknownFactors,
    CoverageScope CoverageScope)
{
    // "Partial" is expected in v1 (tracker + swarm age Unknown) and IS a
    // measured score over the available factors. Only Confidence=None (or a
    // stale core) suppresses the number. Reason is diagnostic text, not a
    // measurement veto.
    public bool HasMeasuredScore => Confidence != Confidence.None && !IsStale;
    public int? DisplayScore => HasMeasuredScore ? Score : null;
    public string BandDisplay => HasMeasuredScore ? Band.ToString() : "—";

    public bool HasFactor(string name) => Factors.Any(
        f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    public HealthFactor? Factor(string name) => Factors.FirstOrDefault(
        f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
}

// §1.4 measurement discipline. Every figure is labelled; a Gannet derivation is
// never presented as an aria2 fact, and an unknown factor is never "all clear".
public static class HealthFacts
{
    public const string SeedRatioDisclosure =
        "numSeeders is among connected peers, not swarm truth; seed ratio is a Gannet computation over those narrow keys.";
    public const string ScoreDisclosure =
        "Health score is a Gannet estimate derived from Observer narrow keys, not an aria2 fact.";
    public const string AvailabilityDisclosure =
        "Piece availability, when shown on demand, is among observed peers only and is not guaranteed swarm coverage.";
    public const string ReadbackDisclosure =
        "Engine-actual values are shown only as read-back, labelled values.";
    public const string PrecisionDisclosure =
        "Starting weights are disclosed; the score is an estimate, not a ground truth, and no false precision is implied.";
    public const string NoWriteBackDisclosure =
        "The score is never persisted or written back to aria2 as engine truth; F12 takes no torrent action.";
    public const string HonestLimitsDisclosure =
        "v1 background badge = seed ratio + transfer activity + connection health + progress. " +
        "Tracker health and swarm age are Unknown; piece availability is on-demand only. " +
        "No scrape RPC, no background bitfield/getPeers, no new polling loop.";
}

// View-model data contract consumed by the Shell badge / inspector. The Core
// slice owns the labels and mapping; the Shell binds them to PANEL-HEALTH.
public sealed record HealthBadgeView(
    string Label,
    string? ScoreText,
    string BandState,
    string AgeText,
    IReadOnlyList<HealthFactor> Factors,
    string Tooltip)
{
    public const string LabelText = "Health (Gannet estimate)";
    public const string UnknownText = "—";

    public static string BandStateFor(HealthBand band) => band switch
    {
        HealthBand.Good => "good",
        HealthBand.Fair => "fair",
        HealthBand.Poor => "poor",
        _ => "critical"
    };

    public static HealthBadgeView From(HealthScoreResult result) => new(
        LabelText,
        result.DisplayScore?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? UnknownText,
        result.HasMeasuredScore ? BandStateFor(result.Band) : UnknownText,
        result.IsStale ? "stale" : $"{result.AgeMs} ms ago",
        result.Factors,
        HealthFacts.ScoreDisclosure + " " + HealthFacts.HonestLimitsDisclosure);
}
