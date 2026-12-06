using System;
using System.Collections.Generic;

namespace Gannet.Core.Engine;

// Section 4 Safety Architecture / R3 (P0 Review blocker): the shared Gate that
// every automatic action passes through. Pure and deterministic - the caller
// supplies the clock and the action history; this type never reads process
// state. Upholds the hard invariant that no rule or fix ever deletes payload.
public sealed class TorrentActionGatePolicy
{
    public const int DefaultCooldownSeconds = 300;
    public const int DefaultMaxAutomaticActionsPerDay = 6;
    public const int DefaultMaxStateFlapsInWindow = 3;
    public const int FlapWindowSeconds = 600;

    public int CooldownSeconds { get; init; } = DefaultCooldownSeconds;
    public int MaxAutomaticActionsPerDay { get; init; } = DefaultMaxAutomaticActionsPerDay;
    public int MaxStateFlapsInWindow { get; init; } = DefaultMaxStateFlapsInWindow;

    // Unconditional safety invariant: no action may ever delete payload files.
    public static bool CanDeletePayloadFiles => false;

    public sealed record Decision(bool Allowed, string Reason, TorrentOperationalPosture Posture);

    public static TorrentAutonomyLevel EffectiveLevel(TorrentAutonomyLevel requested, bool isPrivateTorrent)
        => isPrivateTorrent && requested == TorrentAutonomyLevel.Automatic
            ? TorrentAutonomyLevel.AskFirst
            : requested;

    public static bool CanAttemptAutomatic(TorrentAutonomyLevel level, bool isPrivateTorrent)
        => EffectiveLevel(level, isPrivateTorrent) == TorrentAutonomyLevel.Automatic;

    public Decision Evaluate(
        TorrentAutonomyLevel requestedLevel,
        bool isPrivateTorrent,
        bool isPayloadDeletion,
        DateTimeOffset now,
        DateTimeOffset? lastAutomaticActionUtc,
        int automaticActionsToday,
        IReadOnlyList<DateTimeOffset>? recentStateFlaps,
        TorrentOperationalPosture currentPosture = TorrentOperationalPosture.NeedsAttention)
    {
        if (isPayloadDeletion)
            return new Decision(false, "payload-deletion-forbidden", TorrentOperationalPosture.NeedsAttention);

        var effective = EffectiveLevel(requestedLevel, isPrivateTorrent);
        if (effective == TorrentAutonomyLevel.Off)
            return new Decision(false, "autonomy-off", currentPosture);
        if (effective == TorrentAutonomyLevel.AdviseOnly || effective == TorrentAutonomyLevel.AskFirst)
            return new Decision(false, "ask-first-required", TorrentOperationalPosture.NeedsAttention);

        // Automatic: enforce cap, cool-down and flap guard.
        if (automaticActionsToday >= MaxAutomaticActionsPerDay)
            return new Decision(false, "daily-cap-exhausted", TorrentOperationalPosture.NeedsAttention);

        int flaps = 0;
        if (recentStateFlaps is not null)
        {
            var windowStart = now.AddSeconds(-FlapWindowSeconds);
            foreach (var ts in recentStateFlaps)
                if (ts >= windowStart && ts <= now) flaps++;
        }
        if (flaps >= MaxStateFlapsInWindow)
            return new Decision(false, "circuit-breaker-flap", TorrentOperationalPosture.NeedsAttention);

        if (lastAutomaticActionUtc is not null
            && (now - lastAutomaticActionUtc.Value).TotalSeconds < CooldownSeconds)
            return new Decision(false, "cooldown-active", TorrentOperationalPosture.Parked);

        return new Decision(true, "allowed", currentPosture);
    }
}
