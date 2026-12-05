using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Balance;
using Gannet.Core.Caps;
using Gannet.Core.Journal;
using Gannet.Core.Rules;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell;

// TASK 0.85 (F4 / Swarm Balance Controller, B10 / GOV-83-03 / G14): the SHIPPED
// app composition root. Instantiated in SettingsService's ctor, registers the
// SOFT `balance.f4` contributor into the live C1 resolver, and implements
// IBalanceSnapshotSource driven from DownloadManager.BalancePollHook — the
// SAME existing TellStatusAsync poll (Observer narrow keys only; zero new RPC,
// no getPeers, no bitfield). The UI DispatcherTimer does not drive protection.
public sealed class BalanceHost : IBalanceSnapshotSource, IDisposable
{
    private readonly BalanceStore _store;
    private readonly BalanceContributor _contributor;
    private readonly BalanceService _service;
    private bool _disposed;

    public event EventHandler<BalanceSnapshot>? SnapshotPublished;

    public BalanceHost(string profileRoot, TorrentJournal journal, CapResolver resolver)
    {
        _store = new BalanceStore(System.IO.Path.Combine(profileRoot, "balance.json"), journal);
        _contributor = new BalanceContributor();
        _service = new BalanceService(this, _contributor, _store.Load(), () => DateTimeOffset.UtcNow, resolver, journal);
        resolver.Register(_contributor);
    }

    public BalanceService Service => _service;
    public BalanceConfig Config => _service.Config;
    public BalanceContributor Contributor => _contributor;
    public BalanceResult? LastResult => _service.LastResult;

    // DP-03: master enable/disable affordance. Registered and contribution value
    // are reported SEPARATELY (0.83 R-83-04 / 0.85 §4 ambiguity must not recur).
    public bool SetMasterEnabled(bool enabled)
    {
        var cfg = _service.Config with { MasterEnabled = enabled };
        _service.Config = cfg;
        _store.TrySave(cfg);
        _contributor.SetRegistered(enabled && cfg.IsValid);
        if (!enabled) _contributor.Withdraw();
        return _contributor.IsRegistered;
    }

    // Called from the real background TellStatus poll hook with Observer NARROW keys.
    public void OnEnginePoll(DownloadManager.BalancePollObservation obs, DateTimeOffset now)
    {
        if (_disposed) return;
        long? Num(string k) => obs.Status.TryGetValue(k, out var s) && long.TryParse(s, out var v) ? v : null;

        var snapshot = BalanceSnapshotBuilder.Build(
            builtAtUtc: now,
            maxFactAge: BalanceSnapshotBuilder.DefaultMaxFactAge,
            numSeeders: Num("numSeeders"),
            connections: Num("connections"),
            uploadSpeed: Num("uploadSpeed"),
            downloadSpeed: Num("downloadSpeed"),
            activeTorrents: obs.ActiveTorrents,
            engineRunning: obs.EngineRunning ? TriBool.True : TriBool.False);
        SnapshotPublished?.Invoke(this, snapshot);
    }

    public BalancePanelViewModel BuildPanelViewModel()
    {
        var vm = new BalancePanelViewModel();
        var r = LastResult;
        static string Health(string name, IReadOnlyList<string>? unknown)
            => unknown is not null && unknown.Any(u =>
                u.Contains(name, StringComparison.OrdinalIgnoreCase)
                || (string.Equals(name, "numSeeders", StringComparison.Ordinal)
                    && u.StartsWith("seeders:", StringComparison.OrdinalIgnoreCase)))
                ? "Unknown" : "Available";

        var unknown = r?.UnknownSignals;
        var signals = new List<BalanceSignalRow>
        {
            new("numSeeders", Health("numSeeders", unknown), "narrow key", ""),
            new("connections", Health("connections", unknown), "narrow key", ""),
            new("uploadSpeed", Health("uploadSpeed", unknown), "narrow key", ""),
            new("downloadSpeed", Health("downloadSpeed", unknown), "narrow key", ""),
            new("activeTorrents", Health("activeTorrents", unknown), "existing count", r?.ObservedActiveTorrents.ToString() ?? "")
        };
        var metrics = new List<MetricRow>
        {
            new("seedRatio", r?.SeedRatio?.ToString("F3") ?? "-", r?.Score.ToString() ?? "Unknown"),
            new("uploadBalance", r?.UploadBalance?.ToString("F3") ?? "-", r?.Score.ToString() ?? "Unknown")
        };
        vm.Update(r?.Status.ToString() ?? "Idle", "seed + upload balance + active count",
            r?.Level.ToString() ?? "Normal", signals, metrics, r?.Reason ?? "");
        return vm;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SnapshotPublished = null;
        _service.Dispose();
    }
}
