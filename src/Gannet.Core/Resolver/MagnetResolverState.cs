using System;
using System.Collections.Generic;

namespace Gannet.Core.Resolver;

// TASK 0.73 (R1): states of the Smart Magnet Resolver. TimedOut is recorded as
// a transition reason but the operator-facing badge is Parked (never Error).
public enum MagnetResolverState
{
    Accepted = 0,
    Resolving = 1,
    Cached = 2,
    Scanned = 3,
    Released = 4,
    Rejected = 5,
    Parked = 6,
    NeedsAttention = 7
}

public static class MagnetResolverStateExtensions
{
    private static readonly Dictionary<MagnetResolverState, HashSet<MagnetResolverState>> Allowed = new()
    {
        [MagnetResolverState.Accepted] = new() { MagnetResolverState.Resolving, MagnetResolverState.Rejected, MagnetResolverState.Parked },
        [MagnetResolverState.Resolving] = new() { MagnetResolverState.Cached, MagnetResolverState.Parked, MagnetResolverState.Rejected, MagnetResolverState.NeedsAttention },
        [MagnetResolverState.Cached] = new() { MagnetResolverState.Scanned, MagnetResolverState.Parked },
        [MagnetResolverState.Scanned] = new() { MagnetResolverState.Released, MagnetResolverState.Parked },
        [MagnetResolverState.Parked] = new() { MagnetResolverState.Accepted },       // Retry
        [MagnetResolverState.NeedsAttention] = new() { MagnetResolverState.Accepted, MagnetResolverState.Released },
        [MagnetResolverState.Rejected] = new(),                                       // terminal
        [MagnetResolverState.Released] = new()                                        // terminal
    };

    public static bool CanTransition(MagnetResolverState from, MagnetResolverState to)
        => Allowed.TryGetValue(from, out var set) && set.Contains(to);

    public static string Badge(this MagnetResolverState state) => state switch
    {
        MagnetResolverState.Parked => "Parked",
        _ => state.ToString()
    };
}

// Stable identity of a magnet resolution attempt, persisted in magnet_attempts.
public sealed class MagnetAttempt
{
    public string reaadm_id { get; set; } = string.Empty;
    public string infohash { get; set; } = string.Empty;
    public string magnet_redacted { get; set; } = string.Empty;   // infohash only, never raw URI
    public string state { get; set; } = nameof(MagnetResolverState.Accepted);
    public string hold_reason { get; set; } = string.Empty;
    public DateTimeOffset first_seen { get; set; }
    public DateTimeOffset last_attempt { get; set; }
    public DateTimeOffset? deadline_ts { get; set; }
    public double timeout_s { get; set; } = 600;
    public string follow_mode { get; set; } = "mem";
    public string? source { get; set; }
    public string? error_code { get; set; }
    public DateTimeOffset? last_automatic_action_utc { get; set; }
    public int automatic_actions_today { get; set; }

    public MagnetResolverState State
    {
        get => Enum.TryParse<MagnetResolverState>(state, out var s) ? s : MagnetResolverState.Accepted;
        set => state = value.ToString();
    }
}
