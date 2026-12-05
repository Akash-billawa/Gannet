using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Gannet.Core.Caps;
using Gannet.Core.Journal;
using Gannet.Core.Rules;   // TriBool / Kleene
using Gannet.Core.Watchdog;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell;

// TASK 0.84 (F25, §4 / B13 / GOV-83-03 / G14): the SHIPPED-APP composition root
// for the watchdog. Instantiated in SettingsService's constructor, registers its
// SOFT contributor into the live C1 resolver, and implements IResourceSnapshotSource
// so the Core WatchdogService rides the EXISTING Observer/refresh cadence — this
// host owns NO timer and issues NO RPC. Harness-only wiring is explicitly not a pass.
public sealed class WatchdogHost : IResourceSnapshotSource, IDisposable
{
    private readonly WatchdogStore _store;
    private readonly WatchdogContributor _contributor;
    private readonly WatchdogService _service;
    private readonly Func<long?> _workingSetSampler;
    private readonly Func<long?> _availableDiskSampler;
    private ResourceSnapshot? _lastSnapshot;
    private DateTimeOffset _lastPublishUtc = DateTimeOffset.MinValue;
    private long _lastObservedConnections;
    private bool _disposed;

    public event EventHandler<ResourceSnapshot>? SnapshotPublished;

    public WatchdogHost(
        string profileRoot,
        TorrentJournal journal,
        CapResolver resolver,
        Func<long?>? workingSetSampler = null,
        Func<long?>? availableDiskSampler = null)
    {
        _store = new WatchdogStore(System.IO.Path.Combine(profileRoot, "watchdog.json"), journal);
        var config = _store.Load();
        _contributor = new WatchdogContributor();
        _service = new WatchdogService(this, _contributor, config, () => DateTimeOffset.UtcNow, resolver);
        _workingSetSampler = workingSetSampler ?? (() => Environment.WorkingSet);
        _availableDiskSampler = availableDiskSampler ?? (() => SampleAvailableDiskBytes(profileRoot));
        // §4: registered in the shipped app's C1 resolver; gated by UseCapResolver in the apply path.
        resolver.Register(_contributor);
        Contributor = _contributor;
    }

    public WatchdogContributor Contributor { get; }
    public WatchdogService Service => _service;
    public WatchdogConfig Config => _service.Config;
    public bool IsSubscribed => _service.IsSubscribed;
    public WatchdogResult? LastResult => _service.LastResult;

    // TASK 0.84 / E-84-07: called from the REAL background engine poll completion
    // (DownloadManager.EnginePollHook after TellStatusAsync) — NOT from a UI
    // DispatcherTimer — so protection does not lapse when the window is minimised,
    // hidden, or the UI thread stalls. No new timer/RPC. Inputs are the REAL aria2
    // TellStatus `connections` values, never nominal counts. No observation => null
    // => Unknown, never a fabricated zero (R-84 'pressure uses observed not nominal').
    public void OnEnginePollObserved(IReadOnlyList<long> observedConnections, bool engineRunning, DateTimeOffset now)
    {
        if (_disposed) return;
        var hasObservation = observedConnections.Count > 0;
        var tier = hasObservation ? 1500 : 5000;
        if ((now - _lastPublishUtc).TotalMilliseconds < tier) return;
        _lastPublishUtc = now;

        var aggregate = hasObservation ? observedConnections.Sum() : (long?)null;
        var snapshot = ResourceSnapshotBuilder.Build(
            builtAtUtc: now,
            maxFactAge: ResourceSnapshotBuilder.DefaultMaxFactAge,
            aggregateConnections: aggregate,
            activeCount: hasObservation ? observedConnections.Count : (long?)null,
            activeLeecherCount: null,
            engineRunning: engineRunning ? TriBool.True : TriBool.False,
            workingSetBytes: SampleWorkingSetBytes(),
            peerReads: Array.Empty<PeerMaxPeersRead>(),
            availableDiskBytes: SampleAvailableDiskBytes());
        _lastObservedConnections = aggregate ?? 0;
        _lastSnapshot = snapshot;
        SnapshotPublished?.Invoke(this, snapshot);
    }

    private long? SampleWorkingSetBytes()
    {
        try
        {
            return _workingSetSampler();
        }
        catch
        {
            return null;
        }
    }

    private long? SampleAvailableDiskBytes()
    {
        try
        {
            return _availableDiskSampler();
        }
        catch
        {
            return null;
        }
    }

    private static long? SampleAvailableDiskBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return string.IsNullOrWhiteSpace(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return null;
        }
    }

    public WatchdogPanelViewModel BuildPanelViewModel()
    {
        var vm = new WatchdogPanelViewModel();
        var r = _service.LastResult;
        var signalRows = new List<SignalRow>();
        if (r is not null)
        {
            signalRows.Add(new SignalRow("aggregateConnections",
                "Available", $"{r.SnapshotAgeMs} ms ago", $"{r.ObservedConnections}"));
            signalRows.Add(new SignalRow("workingSetBytes",
                "Unknown", "not monitored on this build", "—"));
            var disk = _lastSnapshot?.AvailableDiskBytes;
            signalRows.Add(new SignalRow("availableDiskBytes",
                disk?.Health.ToString() ?? "Unknown",
                disk is null ? "no snapshot yet" : $"{r.SnapshotAgeMs} ms ago",
                disk?.IsAvailable == true
                    ? disk!.Value.ToString("N0", CultureInfo.InvariantCulture) + " B"
                    : "—"));
        }
        else
        {
            signalRows.Add(new SignalRow("aggregateConnections", "Unknown", "no snapshot yet", "—"));
            signalRows.Add(new SignalRow("workingSetBytes", "Unknown", "not monitored on this build", "—"));
            signalRows.Add(new SignalRow("availableDiskBytes", "Unknown", "no snapshot yet", "—"));
        }
        var coverage = r?.CoverageScope is { } cs
            ? string.Join("+", cs.EnabledLadders)
            : "connection";
        var advisory = r?.OverSubscriptionAdvisory == true
            ? $"Over-subscribed: observed {_lastObservedConnections} vs budget {Config.ConnectionBudget} (advisory only)."
            : "";
        if (r?.DiskPressure == true)
        {
            var disk = $"Profile-volume disk reserve low: {r.AvailableDiskBytes.ToString("N0", CultureInfo.InvariantCulture)} B free " +
                       $"(reserve {Config.DiskReserveBytes.ToString("N0", CultureInfo.InvariantCulture)} B; advisory only, not a brake).";
            advisory = advisory.Length == 0 ? disk : advisory + " " + disk;
        }
        vm.Update(r?.Status ?? WatchdogStatus.Idle, r?.Level ?? BrakeLevel.Normal, coverage,
            signalRows, r?.OverSubscriptionAdvisory ?? false, advisory);
        return vm;
    }

    public void SaveConfig(WatchdogConfig config) => _service.Config = config;

    // Wired master toggle for PANEL-WATCHDOG (no inert/editable affordance, D-84-01).
    public bool SetMasterEnabled(bool enabled)
    {
        var cfg = _service.Config with { MasterEnabled = enabled };
        _service.Config = cfg;
        _store.TrySave(cfg);
        if (!enabled)
        {
            _contributor.SetRegistered(false);
            _contributor.Withdraw(); // active removal, contribution value reported separately
        }
        else
        {
            _contributor.SetRegistered(cfg.IsValid);
        }
        return _contributor.IsRegistered;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SnapshotPublished = null;
        _service.Dispose();
    }
}
