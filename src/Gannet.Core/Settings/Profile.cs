using System;
using System.Collections.Generic;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9): a configuration profile is a named set of engine option values
// that can be switched as one Gate transaction. Values are canonical strings;
// classification into apply paths is decided at switch time via F7's table.
public sealed record Profile(
    string Id,
    string Name,
    string Description,
    int SchemaVersion,
    IReadOnlyDictionary<string, string> Values,
    string Source,             // user | import | default | builtin
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? ForwardRefNotes = null,
    bool ReadOnly = false,
    string? UserModifiedValue = null);

// The composed plan produced by the cascade for a switch, with real counts.
public sealed record ProfileSwitchPlan(
    Profile From,
    Profile To,
    IReadOnlyList<string> LiveGlobal,
    IReadOnlyList<string> RestartResume,
    IReadOnlyList<string> RestartFresh,
    IReadOnlyList<string> AddOnly,
    IReadOnlyList<string> SkippedLocked,
    IReadOnlyList<string> SkippedInflight,
    IReadOnlyList<string> SkippedOverride,
    int RestartTorrentCount);

// Result of a completed switch (for journal + UI summary).
public sealed record ProfileSwitchResult(
    string FromId,
    string ToId,
    int Applied,
    int Deferred,
    int Skipped,
    int Failed,
    int PositionRestored,
    bool Allowed,
    string Reason);
