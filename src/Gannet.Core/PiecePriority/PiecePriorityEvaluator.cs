using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.PiecePriority;

// §2.2 mode translation. Pure and deterministic: no clock, no RPC, no engine
// access. Percent -> bytes is an exact Gannet derivation (R-87-10/16); the
// resulting string is the exact value written to bt-prioritize-piece.
public static class PiecePriorityEvaluator
{
    // Exact percent -> bytes, no off-by-one at boundaries. Midpoint away from
    // zero; clamped to [0, fileSize] for defensive safety, never silent-clamped
    // config.
    public static long PercentToBytes(double percent, long fileSize)
    {
        if (fileSize <= 0) return 0;
        var raw = Math.Round(fileSize * (percent / 100.0), MidpointRounding.AwayFromZero);
        if (raw <= 0) return 0;
        if (raw >= fileSize) return fileSize;
        return (long)raw;
    }

    public static string FormatSize(long bytes) => bytes.ToString(System.Globalization.CultureInfo.InvariantCulture);

    // Translate a mode to the exact engine option value. fileSize null =>
    // metadata-pending: aria2's SIZE=1M default (AD-87-01), SizeDeferred=true.
    public static (long? head, long? tail, string value, bool sizeDeferred) Translate(
        PieceMode mode, PiecePriorityConfig config, long? fileSize)
    {
        if (mode == PieceMode.RarestFirst)
            return (null, null, PieceApplyResult.NoPrioritizeValue, false); // no bt-prioritize-piece

        if (fileSize is null || fileSize <= 0)
            return (null, null, "head=1M,tail=1M", true); // aria2 default SIZE=1M; recompute on metadata completion

        var h = PercentToBytes(config.HeadPercent, fileSize.Value);
        var t = PercentToBytes(config.TailPercent, fileSize.Value);
        return (h, t, $"head={FormatSize(h)},tail={FormatSize(t)}", false);
    }

    // R-87-11: a deferred "Sequential" request becomes a labelled head-heavy
    // approximation (HeadPercent raised into 10-20%), never strict ascending.
    public static PiecePriorityConfig SequentialApproximation(PiecePriorityConfig config)
    {
        var raised = Math.Min(Math.Max(config.HeadPercent, 10.0), 20.0);
        return config with { HeadPercent = raised, TailPercent = Math.Min(config.TailPercent, 2.0) };
    }
}

// The caller supplies the Gate budget; this namespace never reads process
// state or wall-clock history itself (mirrors the pure TorrentActionGatePolicy).
public interface IPieceGateBudgetSource
{
    DateTimeOffset? LastActionUtc(string torrentId);
    int ActionsToday(string torrentId);
    IReadOnlyList<DateTimeOffset> RecentFlaps(string torrentId);
    void RecordAction(string torrentId, DateTimeOffset atUtc);
}

// In-memory budget source for tests and harness injection. Production wiring
// may substitute a store-backed implementation; no new polling loop is added.
public sealed class InMemoryPieceGateBudgetSource : IPieceGateBudgetSource
{
    private readonly object _gate = new();
    private readonly Dictionary<string, DateTimeOffset> _last =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<DateTimeOffset>> _flaps =
        new(StringComparer.OrdinalIgnoreCase);

    public DateTimeOffset? LastActionUtc(string torrentId)
    {
        lock (_gate) return _last.TryGetValue(torrentId, out var v) ? v : null;
    }

    public int ActionsToday(string torrentId)
    {
        lock (_gate) return _last.TryGetValue(torrentId, out var v) ? 1 : 0;
    }

    public IReadOnlyList<DateTimeOffset> RecentFlaps(string torrentId)
    {
        lock (_gate) return _flaps.TryGetValue(torrentId, out var v)
            ? v.ToArray() : Array.Empty<DateTimeOffset>();
    }

    public void RecordFlap(string torrentId, DateTimeOffset atUtc)
    {
        lock (_gate)
        {
            if (!_flaps.TryGetValue(torrentId, out var v))
                _flaps[torrentId] = v = new List<DateTimeOffset>();
            v.Add(atUtc);
        }
    }

    public void RecordAction(string torrentId, DateTimeOffset atUtc)
    {
        lock (_gate)
        {
            _last[torrentId] = atUtc;
            if (!_flaps.TryGetValue(torrentId, out var v))
                _flaps[torrentId] = v = new List<DateTimeOffset>();
            v.Add(atUtc);
        }
    }
}
