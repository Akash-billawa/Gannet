using System;
using System.Collections.Generic;

namespace Gannet.Core.Doctor;

// TASK 0.76 (D1): Doctor domain. Every diagnosis carries evidence, confidence,
// an executable one-test id and an autonomy suggestion. The Doctor is read-only.
public sealed record Diagnosis(
    string cause,
    string evidenceJson,
    string confidence,      // High | Medium | Low
    string oneTest,
    string suggestedAction,
    string autonomySuggestion,
    double sampleAgeS,
    string? forwardRef = null,
    bool local = false);

public sealed record DoctorCard(
    string torrentId,
    IReadOnlyList<Diagnosis> diagnoses,
    string verdictSummary);

public sealed record DoctorTorrent(
    string Id,
    string State,           // Running | Stalled | Allocating | Verifying | Paused(held) | Seeding | Complete | Error
    int ErrorCode,
    bool IsPrivate,
    double? SpeedBps,
    string? AdapterClass,   // lan | wan | metered | unmetered
    bool DiskFull,
    bool EngineUnresponsive,
    int? PieceIndex,
    int RetryCount,
    bool VerifyPending,
    double? MinIntervalS,
    double? RetryAfterS,
    string? TrackerHost);

public sealed class DoctorContext
{
    public DoctorTorrent Torrent { get; init; } = new("t", "Running", 0, false, null, null, false, false, null, 0, false, null, null, null);
    public IReadOnlyList<DoctorTorrent> AllTorrents { get; init; } = Array.Empty<DoctorTorrent>();
    public IReadOnlyList<string> LinterRuleIds { get; init; } = Array.Empty<string>();
    public bool AdapterDown { get; init; }
    public int SimulStallCount { get; init; }
    public int LocalStallThreshold { get; init; } = 3;
    public double? AdapterMedianBps { get; init; }
    // TASK 0.80 (F21): read-only seeding state from the goal evaluator.
    public bool SeedGoalMet { get; init; }
    public TimeSpan? SeedingNoUploadFor { get; init; }
    public DateTimeOffset Now { get; init; } = DateTimeOffset.UtcNow;

    // TASK 0.78 (F7 / R9, DP-78-13): a mutable holder (not a DoctorContext
    // property) so the context stays init-only/read-only. Set by the Shell's
    // restart window; consulted by stall detection to suppress false "Stalled".
    public sealed class RestartWindow
    {
        public bool InProgress { get; set; }
    }
    public RestartWindow Restart { get; init; } = new();
    public void SetRestartInProgress(bool value) => Restart.InProgress = value;
}
