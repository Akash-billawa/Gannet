using System;

namespace Gannet.Core.Seeding;

// TASK 0.80 (F21): per-torrent seed goal. Seed goals are explicit, never
// implicit (T8) — every add writes seed-ratio and seed-time from this model.
public enum SeedGoalMode { Ratio, Time, RatioOrTime, Unlimited, UntilIStop }
public enum SeedGoalSource { User, PrivateTrackerPreset, Default }

public sealed record SeedGoal(
    SeedGoalMode Mode,
    double? RatioValue = null,
    int? TimeMinutes = null,
    SeedGoalSource Source = SeedGoalSource.User,
    DateTimeOffset? CreatedAt = null);

// Persisted row keyed by reaadm_id. Locked goals are never changed by a
// profile switch (F8 precedence; Locked > Set(user) > Rule > Profile > Default).
public sealed record SeedGoalRow(
    string ReaadmId,
    string InfohashShort,
    SeedGoal Goal,
    bool Locked,
    bool UnlimitedWarningAcknowledged,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? PayloadCompleteAt = null); // DP-80-18: seed-time timer start; survives restart
