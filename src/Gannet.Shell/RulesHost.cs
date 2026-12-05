using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Gannet.Core.Rules;

namespace Gannet.Shell;

// TASK 0.83 (F18): production evaluation driver for the shipped Rules Engine.
// Driven by DownloadManager.RulesPollHook (existing TellStatusAsync narrow-key
// poll — no new RPC, no UI timer). Uses a 5 s trailing settle gate and runs
// Evaluate -> Apply -> PublishContribution on a single serialized background
// worker. Inert when RulesFeatureFlags.UseRules is false.
public sealed class RulesHost : IDisposable
{
    public static readonly TimeSpan DefaultSettleWindow = TimeSpan.FromSeconds(5);

    private sealed record PollWorkItem(RuleSnapshot Snapshot, DateTimeOffset Now);
    private sealed record ObservedTorrent(DownloadManager.RulesPollObservation Observation, DateTimeOffset ObservedAt);
    private sealed record FlushWaiter(long TargetSeq, TaskCompletionSource Completion);

    private readonly RulesService _rules;
    private readonly TimeSpan _settleWindow;
    private readonly IEnvironmentFactProvider _envProvider;
    private readonly object _stateLock = new();
    private readonly Dictionary<string, ObservedTorrent> _latestByGid = new(StringComparer.Ordinal);
    private readonly Channel<PollWorkItem> _channel = Channel.CreateUnbounded<PollWorkItem>(
        new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });
    private readonly List<FlushWaiter> _flushWaiters = new();

    private Task? _workerTask;
    private DateTimeOffset? _settleStartUtc;
    private long _enqueuedSeq;
    private long _completedSeq;
    private RuleSnapshot? _latestSnapshot;
    private ImmutableArray<RuleDecision> _latestDecisions = ImmutableArray<RuleDecision>.Empty;
    private bool _disposed;

    public event EventHandler<IReadOnlyList<RuleDecision>>? DecisionsPublished;

    public RulesHost(
        RulesService rules,
        TimeSpan? settleWindow = null,
        IEnvironmentFactProvider? envProvider = null)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _settleWindow = settleWindow ?? DefaultSettleWindow;
        _envProvider = envProvider ?? new WindowsEnvironmentFactProvider();
    }

    public IReadOnlyList<RuleDecision> LatestDecisions
    {
        get { lock (_stateLock) return _latestDecisions; }
    }

    public RuleSnapshot? LatestSnapshot
    {
        get { lock (_stateLock) return _latestSnapshot; }
    }

    // Driven from DownloadManager.RulesPollHook (existing TellStatusAsync poll).
    // Inert when RulesFeatureFlags.UseRules is false.
    public void OnEnginePoll(
        IReadOnlyList<DownloadManager.RulesPollObservation> observations,
        DateTimeOffset now)
    {
        if (_disposed || !RulesFeatureFlags.UseRules) return;
        if (observations is null || observations.Count == 0) return;

        RuleSnapshot snapshot;

        lock (_stateLock)
        {
            if (_disposed || !RulesFeatureFlags.UseRules) return;

            foreach (var obs in observations)
            {
                if (obs is null || string.IsNullOrWhiteSpace(obs.Gid)) continue;
                _latestByGid[obs.Gid] = new ObservedTorrent(obs, now);
            }

            if (_latestByGid.Count == 0) return;

            var expired = _latestByGid
                .Where(kvp => now - kvp.Value.ObservedAt > RuleSnapshotBuilder.DefaultMaxFactAge)
                .Select(kvp => kvp.Key)
                .ToList();
            foreach (var key in expired) _latestByGid.Remove(key);

            if (_latestByGid.Count == 0) return;

            snapshot = BuildSnapshotFromEntries(_latestByGid.Values, now, envProvider: _envProvider);
            _latestSnapshot = snapshot;

            if (_settleStartUtc is null)
            {
                _settleStartUtc = now;
            }

            if (now - _settleStartUtc.Value < _settleWindow)
            {
                return;
            }

            _settleStartUtc = null;
            if (_workerTask is null)
            {
                _workerTask = Task.Run(ProcessQueueAsync);
            }

            if (_channel.Writer.TryWrite(new PollWorkItem(snapshot, now)))
            {
                _enqueuedSeq++;
            }
        }
    }

    public static RuleSnapshot BuildSnapshot(
        IReadOnlyList<DownloadManager.RulesPollObservation> observations,
        DateTimeOffset now,
        Func<string, TorrentHoldReason?>? holdReasonProvider = null,
        IEnvironmentFactProvider? envProvider = null)
    {
        var entries = (observations ?? Array.Empty<DownloadManager.RulesPollObservation>())
            .Where(o => o is not null && !string.IsNullOrWhiteSpace(o.Gid))
            .Select(o => new ObservedTorrent(o, now));
        return BuildSnapshotFromEntries(entries, now, holdReasonProvider, envProvider);
    }

    private static RuleSnapshot BuildSnapshotFromEntries(
        IEnumerable<ObservedTorrent> entries,
        DateTimeOffset now,
        Func<string, TorrentHoldReason?>? holdReasonProvider = null,
        IEnvironmentFactProvider? envProvider = null)
    {
        var torrents = ImmutableArray.CreateBuilder<TorrentFactSnapshot>();
        long totalDownloadSpeed = 0;
        long totalUploadSpeed = 0;
        int activeCount = 0;
        bool anyEngineKnown = false;
        bool anyEngineRunning = false;

        foreach (var entry in entries)
        {
            var obs = entry.Observation;
            var asOf = entry.ObservedAt;
            var status = obs.Status;

            string? rawStatus = status.TryGetValue("status", out var st) && !string.IsNullOrWhiteSpace(st)
                ? st
                : null;

            TriBool isSeeder = status.TryGetValue("seeder", out var seederStr)
                               && bool.TryParse(seederStr, out var seederVal)
                ? Kleene.FromBool(seederVal)
                : TriBool.Unknown;

            var (dlKnown, dlSpeed) = ParseNonNegativeLong(status, "downloadSpeed");
            var (ulKnown, ulSpeed) = ParseNonNegativeLong(status, "uploadSpeed");
            if (dlKnown == TriBool.True) totalDownloadSpeed += dlSpeed;
            if (ulKnown == TriBool.True) totalUploadSpeed += ulSpeed;

            var (completedKnown, completedLength) = ParseNonNegativeLong(status, "completedLength");
            var (totalKnown, totalLength) = ParseNonNegativeLong(status, "totalLength");
            TriBool progressKnown = TriBool.Unknown;
            double progressPercent = 0.0;
            if (completedKnown == TriBool.True && totalKnown == TriBool.True && totalLength > 0)
            {
                progressKnown = TriBool.True;
                progressPercent = Math.Clamp(completedLength * 100.0 / totalLength, 0.0, 100.0);
            }

            // Gannet derivation: local ratio = uploadLength / completedLength when both
            // parse and completedLength > 0; absent or non-positive => Unknown.
            var (uploadKnown, uploadLength) = ParseNonNegativeLong(status, "uploadLength");
            TriBool ratioKnown = TriBool.Unknown;
            double ratio = 0.0;
            if (uploadKnown == TriBool.True && completedKnown == TriBool.True && completedLength > 0)
            {
                ratioKnown = TriBool.True;
                ratio = (double)uploadLength / completedLength;
            }

            var (nsKnown, numSeeders) = ParseNonNegativeInt(status, "numSeeders");
            var (ncKnown, numConnections) = ParseNonNegativeInt(status, "connections");

            TriBool errorCodeKnown = TriBool.Unknown;
            int errorCode = 0;
            if (RuleSnapshotBuilder.ErrorCodeAvailability(rawStatus) == TriBool.True
                && status.TryGetValue("errorCode", out var errStr)
                && int.TryParse(errStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedErr))
            {
                errorCodeKnown = TriBool.True;
                errorCode = parsedErr;
            }

            // Absent metadata => Unknown privacy (never fabricate False/public).
            TriBool isPrivate = RuleSnapshotBuilder.PrivacyFromInfoDict(
                obs.HasMetadata, obs.HasMetadata, obs.IsPrivate);

            string? laneId = string.IsNullOrWhiteSpace(obs.LaneId) ? null : obs.LaneId;

            TriBool holdReasonKnown = TriBool.Unknown;
            TorrentHoldReason holdReason = default;
            // The live row observation is authoritative. The optional provider is
            // only a fallback for callers that cannot observe the hold directly.
            if (obs.HoldReason is { } observedHoldReason)
            {
                holdReasonKnown = RuleSnapshotBuilder.TryMapHoldReason(observedHoldReason, out holdReason);
            }
            else if (holdReasonProvider is not null)
            {
                var candidate = holdReasonProvider(obs.Gid);
                if (candidate.HasValue)
                {
                    holdReasonKnown = RuleSnapshotBuilder.TryMapHoldReason(candidate.Value, out holdReason);
                }
            }

            if (obs.ActiveCount > activeCount) activeCount = obs.ActiveCount;
            anyEngineKnown = true;
            if (obs.EngineRunning) anyEngineRunning = true;

            torrents.Add(new TorrentFactSnapshot(
                TorrentId: obs.Gid,
                Status: rawStatus,
                DerivedLifecycle: null,
                IsSeeder: isSeeder,
                DownloadSpeedKnown: dlKnown,
                DownloadSpeed: dlSpeed,
                UploadSpeedKnown: ulKnown,
                UploadSpeed: ulSpeed,
                ProgressKnown: progressKnown,
                ProgressPercent: progressPercent,
                RatioKnown: ratioKnown,
                Ratio: ratio,
                NumSeedersKnown: nsKnown,
                NumSeeders: numSeeders,
                NumConnectionsKnown: ncKnown,
                NumConnections: numConnections,
                ErrorCodeKnown: errorCodeKnown,
                ErrorCode: errorCode,
                IsPrivate: isPrivate,
                LaneId: laneId,
                HoldReasonKnown: holdReasonKnown,
                HoldReason: holdReason,
                CoreAsOf: asOf,
                RatioAsOf: asOf,
                PrivacyAsOf: asOf,
                LaneAsOf: asOf,
                HoldReasonAsOf: asOf));
        }

        var engineState = anyEngineKnown ? Kleene.FromBool(anyEngineRunning) : TriBool.Unknown;
        EnvironmentFactSnapshot? probedEnv = null;
        if (envProvider is not null)
        {
            try { probedEnv = envProvider.Read(now); }
            catch { probedEnv = null; }
        }
        var env = probedEnv is not null
            ? probedEnv with
            {
                ActiveCount = activeCount,
                TotalDownloadSpeed = totalDownloadSpeed,
                TotalUploadSpeed = totalUploadSpeed,
                EngineRunning = engineState
            }
            : new EnvironmentFactSnapshot(activeCount, totalDownloadSpeed, totalUploadSpeed, engineState);
        return new RuleSnapshot(torrents.ToImmutable(), env, now, RuleSnapshotBuilder.DefaultMaxFactAge);
    }

    private static (TriBool Known, long Value) ParseNonNegativeLong(IReadOnlyDictionary<string, string> status, string key)
    {
        if (status.TryGetValue(key, out var raw)
            && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val)
            && val >= 0)
        {
            return (TriBool.True, val);
        }
        return (TriBool.Unknown, 0);
    }

    private static (TriBool Known, int Value) ParseNonNegativeInt(IReadOnlyDictionary<string, string> status, string key)
    {
        if (status.TryGetValue(key, out var raw)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var val)
            && val >= 0)
        {
            return (TriBool.True, val);
        }
        return (TriBool.Unknown, 0);
    }

    public Task FlushAsync(CancellationToken ct = default)
    {
        lock (_stateLock)
        {
            if (_disposed || _completedSeq >= _enqueuedSeq) return Task.CompletedTask;
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var waiter = new FlushWaiter(_enqueuedSeq, tcs);
            _flushWaiters.Add(waiter);
            if (ct.CanBeCanceled)
            {
                ct.Register(() =>
                {
                    lock (_stateLock) { _flushWaiters.Remove(waiter); }
                    tcs.TrySetCanceled(ct);
                });
            }
            return tcs.Task;
        }
    }

    private async Task ProcessQueueAsync()
    {
        try
        {
            await foreach (var item in _channel.Reader.ReadAllAsync().ConfigureAwait(false))
            {
                IReadOnlyList<RuleDecision>? published = null;
                try
                {
                    if (!_disposed && RulesFeatureFlags.UseRules)
                    {
                        var evaluation = _rules.Evaluate(item.Snapshot, item.Now);
                        _rules.Apply(evaluation, item.Now);
                        _rules.PublishContribution(evaluation.CapContributions, item.Now, "rules");

                        lock (_stateLock)
                        {
                            _latestDecisions = evaluation.Decisions;
                        }
                        published = evaluation.Decisions;
                    }
                }
                catch
                {
                    // Serialized rules worker must never fault the host.
                }
                finally
                {
                    CompleteNextSeq();
                }

                if (published is not null)
                {
                    try { DecisionsPublished?.Invoke(this, published); }
                    catch { /* subscriber failure must never fault the worker */ }
                }
            }
        }
        catch
        {
            // Channel completion / shutdown.
        }
    }

    private void CompleteNextSeq()
    {
        List<TaskCompletionSource>? toComplete = null;
        lock (_stateLock)
        {
            _completedSeq++;
            for (int i = _flushWaiters.Count - 1; i >= 0; i--)
            {
                if (_flushWaiters[i].TargetSeq <= _completedSeq)
                {
                    toComplete ??= new List<TaskCompletionSource>();
                    toComplete.Add(_flushWaiters[i].Completion);
                    _flushWaiters.RemoveAt(i);
                }
            }
        }
        if (toComplete is not null)
        {
            foreach (var tcs in toComplete) tcs.TrySetResult();
        }
    }

    public void Dispose()
    {
        Task? worker;
        List<TaskCompletionSource> waiters;
        lock (_stateLock)
        {
            if (_disposed) return;
            _disposed = true;
            _latestByGid.Clear();
            _settleStartUtc = null;
            worker = _workerTask;
            waiters = _flushWaiters.Select(w => w.Completion).ToList();
            _flushWaiters.Clear();
        }

        DecisionsPublished = null;
        _channel.Writer.TryComplete();
        foreach (var w in waiters) w.TrySetResult();

        if (worker is not null)
        {
            try { worker.Wait(TimeSpan.FromSeconds(2)); }
            catch { /* ignore shutdown wait timeout */ }
        }
    }
}
