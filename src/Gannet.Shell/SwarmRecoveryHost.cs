using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.SwarmRecovery;

namespace Gannet.Shell;

// TASK 0.88 (F2 / B10 / GOV-83-03 / G14): the SHIPPED app composition root for
// Gate-routed swarm recovery. Instantiated in SettingsService's ctor and driven
// by the SAME existing TellStatusAsync poll (HealthPollHook data forwarded via
// SwarmPollHook) — no new RPC, no timer, no background bitfield/getPeers.
// NO C1 contributor, NO Gate bypass, NO engine write from this class: it
// publishes Gate-approved recovery requests to the shipped DownloadManager hook.
public sealed class SwarmRecoveryHost : IDisposable
{
    private readonly SwarmRecoveryStore _store;
    private readonly SwarmRecoveryService _service;
    private readonly Dictionary<string, RecoveryProgressState> _progress =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _advisedPexLsd =
        new(StringComparer.OrdinalIgnoreCase);
    private bool _disposed;

    public event EventHandler<SwarmRecoveryResult>? RecoveryPublished
    {
        add => _service.RecoveryPublished += value;
        remove => _service.RecoveryPublished -= value;
    }

    public SwarmRecoveryHost(string profileRoot, TorrentJournal journal)
    {
        _store = new SwarmRecoveryStore(Path.Combine(profileRoot, "swarm-recovery.json"), journal);
        _service = new SwarmRecoveryService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow, journal: journal);
    }

    public SwarmRecoveryService Service => _service;
    public SwarmRecoveryConfig Config => _service.Config;

    public bool SetMasterEnabled(bool enabled)
    {
        _service.ApplyConfigNow(_service.Config with { MasterEnabled = enabled });
        _store.TrySave(_service.Config);
        return _service.Config.MasterEnabled;
    }

    public void SetSubstituteTrackers(IReadOnlyList<string> trackers)
    {
        _service.ApplyConfigNow(_service.Config with { SubstituteTrackerList = trackers });
        _store.TrySave(_service.Config);
    }

    // Driven from the existing narrow-key poll. Privacy is supplied by the
    // shipped row lookup: absent metadata => Unknown => fail-safe private.
    public void OnEnginePoll(
        IReadOnlyList<DownloadManager.HealthPollObservation> observations, DateTimeOffset now)
    {
        if (_disposed) return;
        foreach (var obs in observations)
        {
            long? Num(string k) => obs.Status.TryGetValue(k, out var s) && long.TryParse(s, out var v) ? v : null;
            string? Str(string k) => obs.Status.TryGetValue(k, out var s) ? s : null;

            var snapshot = new StallSnapshot(
                obs.Gid, Str("status"), Num("completedLength"), Num("downloadSpeed"),
                Num("connections"), Num("numSeeders"),
                IsComplete: Str("status") is "complete" or "seeding",
                EngineRunning: obs.EngineRunning, now);

            _progress.TryGetValue(obs.Gid, out var state);
            state ??= RecoveryProgressState.Empty;

            var (isPrivate, hasMetadata) = DownloadManager.SwarmPrivacyHook?.Invoke(obs.Gid) ?? (false, false);
            var privacy = !hasMetadata ? TorrentPrivacy.Unknown
                : isPrivate ? TorrentPrivacy.Private : TorrentPrivacy.Public;

            var evaluation = _service.OnObserverSnapshot(snapshot, state, privacy, _service.Config, now);
            if (evaluation.IsStalled)
            {
                if (_advisedPexLsd.Add(obs.Gid))
                    _service.AdvisePexLsd(obs.Gid, now);
            }
            else
            {
                _advisedPexLsd.Remove(obs.Gid);
            }

            // Advance injected progress state (no RPC, no new loop).
            var completed = snapshot.CompletedLength;
            var advancing = completed is not null && state.LastCompletedLength is not null
                && completed > state.LastCompletedLength;
            var low = snapshot.DownloadSpeed is not null
                && snapshot.DownloadSpeed.Value < _service.Config.StallSpeedThresholdBps;
            _progress[obs.Gid] = new RecoveryProgressState(
                completed,
                advancing ? now : state.LastProgressUtc ?? now,
                low ? state.FirstLowSpeedUtc ?? now : null,
                advancing ? 0 : state.RecoveryAttempts,
                state.LastRecoveryUtc);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _progress.Clear();
        _advisedPexLsd.Clear();
        _service.Dispose();
    }
}
