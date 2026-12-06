using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Journal;
using Gannet.Core.Observer;
using Gannet.Core.Rules; // TriBool reused from F18.

namespace Gannet.Core.Health;

// TASK 0.86 (F12, §4 / B9 / DP-08, R-86-33..38): the Core-side composition
// root. It is instantiated once, SUBSCRIBES to the existing Observer snapshot
// cadence (it owns no timer and issues no RPC), drives the pure evaluator and
// publishes HealthScoreResults to the UI layer through ResultPublished.
//
// F12 is READ-ONLY DIAGNOSTICS: no C1 contributor, no Gate call, no engine
// write, no per-torrent option write, no torrent action. The shipped-app host
// binding (Shell) is a separate concern; harness construction is not claimed
// as shipped wiring.
public interface IHealthSnapshotSource
{
    event EventHandler<HealthSnapshot>? SnapshotPublished;
}

public sealed class HealthService : IDisposable
{
    private IHealthSnapshotSource? _source;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private readonly Dictionary<string, HealthScoreResult> _latest =
        new(StringComparer.Ordinal);
    private HealthConfig? _lastSeenConfig;
    private bool _disposed;

    public HealthService(
        IHealthSnapshotSource source,
        HealthConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _source = source;
        Config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
        source.SnapshotPublished += OnSourceSnapshot;
    }

    public HealthConfig Config { get; set; }
    public HealthScoreResult? LastResult { get; private set; }
    public int EvaluationCount { get; private set; }
    public int PublishedCount { get; private set; }
    public int SuppressedCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public bool IsSubscribed => _source is not null && !_disposed;

    // UI binding point. A result with Confidence=None is published so the badge
    // can render "—"; a disabled/invalid engine or config publishes nothing.
    public event EventHandler<HealthScoreResult>? ResultPublished;

    public IReadOnlyDictionary<string, HealthScoreResult> LatestByTorrent =>
        new Dictionary<string, HealthScoreResult>(_latest, StringComparer.Ordinal);

    private void OnSourceSnapshot(object? sender, HealthSnapshot snapshot)
    {
        if (_disposed) return;
        OnObserverSnapshot(snapshot, Config, _clock());
    }

    // Driven by the Observer cadence only; no internal loop/timer exists.
    public HealthScoreResult? OnObserverSnapshot(HealthSnapshot snapshot, HealthConfig config, DateTimeOffset now)
    {
        if (_disposed) return null;
        EvaluationCount++;

        var flagChanged = _lastSeenConfig is not null && !_lastSeenConfig.Equals(config);
        _lastSeenConfig = config;

        // Master off / invalid config / engine not running => NO results published.
        if (!config.MasterEnabled || !config.IsValid || snapshot.EngineRunning != TriBool.True)
        {
            SuppressedCount++;
            LastResult = null;
            _latest.Clear();
            return null;
        }

        var result = HealthEvaluator.Evaluate(snapshot, config, now);
        LastResult = result;

        var previous = _latest.TryGetValue(result.TorrentId, out var p) ? p : null;
        var kinds = new List<string>();
        if (previous is not null && result.HasMeasuredScore && previous.Score != result.Score)
            kinds.Add("health.score_changed");
        if (previous is not null && result.HasMeasuredScore && previous.Band != result.Band)
            kinds.Add("health.band_changed");
        if (result.UnknownFactors.Count > 0 &&
            (previous is null || !previous.UnknownFactors.SequenceEqual(result.UnknownFactors, StringComparer.Ordinal)))
            kinds.Add("health.factor_unknown");
        if (result.IsStale && (previous is null || !previous.IsStale))
            kinds.Add("health.stale");
        if (previous is not null && previous.UnknownFactors.Count > 0 && result.UnknownFactors.Count == 0)
            kinds.Add("health.recovered");
        if (flagChanged) kinds.Add("health.flag_changed");

        _latest[result.TorrentId] = result;

        foreach (var kind in kinds.Distinct(StringComparer.Ordinal))
        {
            _journal?.Append(HealthJournal.Create(kind, result,
                factor: result.UnknownFactors.FirstOrDefault()));
            JournalEmissionCount++;
        }

        PublishedCount++;
        ResultPublished?.Invoke(this, result);
        return result;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_source is not null) _source.SnapshotPublished -= OnSourceSnapshot;
        _source = null;
        _latest.Clear();
        LastResult = null;
    }
}

// Compile-time assertion of the narrow-key contract. The background path
// consumes exactly the eight Observer narrow keys; bitfield/getPeers/files are
// forbidden and are never requested (B3/B4/N3, 0.85 B6 precedent).
public static class HealthNarrowKeys
{
    public static readonly string[] Consumed =
    {
        "numSeeders", "connections", "seeder", "status",
        "downloadSpeed", "uploadSpeed", "completedLength", "totalLength"
    };

    public static bool IsNarrow(string key) => Consumed.Contains(key, StringComparer.OrdinalIgnoreCase);
    public static bool IsForbidden(string key) => new ObserverPollScheduler().RequestsForbiddenKey(key);
}

// §2.6 on-demand piece availability (inspector only). In v1 this is NEVER part
// of the frozen background snapshot, NEVER in the badge number and NEVER
// polled. A bounded read is supplied explicitly by the caller; the Core stores
// no probe and no background path calls Inspect.
public sealed record PieceAvailabilityResult(
    string TorrentId,
    IReadOnlyDictionary<int, int> ObservedPieceCounts,
    int ObservedPeers,
    DateTimeOffset AsOfUtc,
    string Disclosure)
{
    public static readonly string DisclosureText = HealthFacts.AvailabilityDisclosure;

    // Sparse: only pieces with at least one observed copy are stored. This keeps
    // a large torrent's result bounded even when only a few peers are connected.
    public int TotalPieces { get; init; }
    public int PiecesWithAnyCopy => ObservedPieceCounts.Count;
    public int MissingPieces => TotalPieces > 0 ? Math.Max(0, TotalPieces - ObservedPieceCounts.Count) : 0;
    public int MaxCopies => ObservedPieceCounts.Count == 0 ? 0 : ObservedPieceCounts.Values.Max();
    // Set when the on-demand read could not obtain peer data (for example, the
    // torrent is complete or no longer attached to the running engine).
    public string? ReadError { get; init; }
}

public sealed class PieceAvailabilityInspector
{
    // Pure decode of aria2.getPeers output. No RPC happens here; the caller
    // supplies an already-completed on-demand read. Bits are MSB-first within
    // each byte, matching aria2's peer bitfield encoding.
    public static PieceAvailabilityResult Compute(
        string torrentId,
        JsonElement peersArray,
        int totalPieces,
        DateTimeOffset asOf)
    {
        var counts = new Dictionary<int, int>();
        var observedPeers = 0;
        if (peersArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var peer in peersArray.EnumerateArray())
            {
                if (peer.ValueKind != JsonValueKind.Object) continue;
                if (string.IsNullOrWhiteSpace(ReadString(peer, "ip"))) continue;
                observedPeers++;
                var bitfield = ReadString(peer, "bitfield");
                if (!string.IsNullOrWhiteSpace(bitfield)) Accumulate(bitfield, totalPieces, counts);
            }
        }

        return new PieceAvailabilityResult(
            torrentId, counts, observedPeers, asOf, HealthFacts.AvailabilityDisclosure)
        {
            TotalPieces = totalPieces
        };
    }

    private static string? ReadString(JsonElement obj, string name)
        => obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    private static void Accumulate(string bitfield, int totalPieces, Dictionary<int, int> counts)
    {
        var hex = bitfield.Trim();
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];

        var piece = 0;
        for (var i = 0; i + 1 < hex.Length; i += 2)
        {
            if (!byte.TryParse(hex.AsSpan(i, 2), NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture, out var value))
            {
                piece += 8;
                continue;
            }

            for (var bit = 7; bit >= 0; bit--, piece++)
            {
                if ((value & (1 << bit)) == 0) continue;
                if (totalPieces > 0 && piece >= totalPieces) continue;
                counts[piece] = counts.TryGetValue(piece, out var existing) ? existing + 1 : 1;
            }
        }
    }

    public PieceAvailabilityResult Inspect(
        string torrentId,
        Func<string, PieceAvailabilityResult> onDemandRead,
        DateTimeOffset asOf)
    {
        ArgumentNullException.ThrowIfNull(onDemandRead);
        var result = onDemandRead(torrentId);
        return result with { AsOfUtc = asOf, Disclosure = HealthFacts.AvailabilityDisclosure };
    }
}
