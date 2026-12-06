using System;
using System.Collections.Generic;
using Gannet.Core.Engine;
using Gannet.Core.Identity;

namespace Gannet.Core.Observer;

// TASK 0.72 (Phase B): pure state-transition engine. Maps the narrow tellStatus
// key set + notifications to the 0.72 runtime states, with debounce/hysteresis,
// seeder filtering, allocation and verifying detection. No engine IO lives here.
public sealed class TorrentStateTransitionEngine
{
    public sealed record Status(long totalLength, long completedLength, long downloadSpeed,
        long uploadSpeed, int connections, int numSeeders, bool seeder, int errorCode,
        string? errorMessage, string? dir, long? verifiedLength, bool verifyIntegrityPending,
        string? status);

    public sealed record Transition(string? From, string To, string Reason);

    private readonly Dictionary<string, string> _lastState = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _samples = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _flapCount = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _flapSignal = new(StringComparer.Ordinal);

    // Returns a transition only when the new state is confirmed by an event or
    // two consecutive samples (debounce). Detached seeds (seeder==true) do not
    // count as active downloads (T9).
    public Transition? Evaluate(string reaadmId, Status s, bool notificationSeen = false,
        double? onDiskBytes = null)
    {
        var target = Classify(s, onDiskBytes);
        var current = _lastState.TryGetValue(reaadmId, out var c) ? c : null;
        if (target == current) { _samples[reaadmId] = 0; return null; }

        if (!notificationSeen)
        {
            // Debounce: require two consecutive samples confirming the new
            // state before emitting. A fresh state needs three observations
            // total (two after the first detection); a change from an existing
            // state needs two.
            var n = _samples.TryGetValue(reaadmId, out var v) ? v + 1 : 1;
            _samples[reaadmId] = n;
            var required = current is null ? 3 : 2;
            if (n < required) return null;
        }
        _samples[reaadmId] = 0;

        // Flap suppression: more than 3 flips for the same pair inside the
        // evaluation window names the offending signal instead of emitting.
        var pair = current + "->" + target;
        var flaps = _flapCount.TryGetValue(pair, out var f) ? f + 1 : 1;
        _flapCount[pair] = flaps;
        if (flaps > 3)
        {
            _flapSignal[reaadmId] = s.status ?? "poll";
            return new Transition(current, target, "flap_suppressed:" + _flapSignal[reaadmId]);
        }

        _lastState[reaadmId] = target;
        return new Transition(current, target, ReasonFor(s, target));
    }

    public string Classify(Status s, double? onDiskBytes = null)
    {
        if (string.Equals(s.status, "error", StringComparison.OrdinalIgnoreCase)) return "Error";
        if (string.Equals(s.status, "removed", StringComparison.OrdinalIgnoreCase)) return "Removed";
        if (string.Equals(s.status, "paused", StringComparison.OrdinalIgnoreCase)) return "Paused(held)";
        if (s.verifyIntegrityPending || s.verifiedLength is not null) return "Verifying";
        if (s.seeder) return "Seeding";
        if (string.Equals(s.status, "complete", StringComparison.OrdinalIgnoreCase)) return "Complete";
        if (string.Equals(s.status, "waiting", StringComparison.OrdinalIgnoreCase)) return "Queued";
        // Allocation: active + zero completed + on-disk size growing toward total.
        if (onDiskBytes is > 0 && s.completedLength == 0 && onDiskBytes < s.totalLength) return "Allocating";
        return "Running";
    }

    public static bool IsActiveDownload(Status s) => !s.seeder;

    private static string ReasonFor(Status s, string target) => target switch
    {
        "Seeding" => "seeder_true_and_payload_complete",
        "Verifying" => "verify_integrity_pending",
        "Allocating" => "completed_zero_and_disk_growing",
        "Error" => "error_code_" + s.errorCode,
        "Paused(held)" => "pause_notification",
        "Queued" => "waiting_status",
        "Complete" => "status_complete",
        _ => "poll_transition"
    };
}
