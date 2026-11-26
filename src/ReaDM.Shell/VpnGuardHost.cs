using System;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using ReaDM.Core.Engine;
using ReaDM.Core.Journal;
using ReaDM.Core.VpnGuard;

namespace ReaDM.Shell;

// TASK 0.89 (F23 / B11 / GOV-83-03 / G14): the SHIPPED app composition root for
// the VPN/network-interface guard. NO C1 contributor, NO Gate bypass, NO engine
// write from this class. Adapter monitoring is EVENT-DRIVEN via
// NetworkChange.NetworkAvailabilityChanged — no polling loop, no timer, no
// background bitfield/getPeers. Gate-approved actions are published to the
// shipped DownloadManager.VpnGuardHook (full engine restart for global options).
public sealed class VpnGuardHost : IDisposable
{
    private readonly VpnGuardStore _store;
    private readonly VpnGuardService _service;
    private bool _disposed;

    public VpnGuardHost(string profileRoot, TorrentJournal journal)
    {
        _store = new VpnGuardStore(Path.Combine(profileRoot, "vpn-guard.json"), journal);
        _service = new VpnGuardService(_store.Load(), clock: () => DateTimeOffset.UtcNow, journal: journal);
        _service.ActionPublished += OnActionPublished;
        NetworkChange.NetworkAvailabilityChanged += OnNetworkAvailabilityChanged;
    }

    public VpnGuardService Service => _service;
    public VpnGuardConfig Config => _service.Config;

    // Shipped hook reference (bound in DownloadManager ctor).
    private static void OnActionPublished(object? sender, VpnActionResult result)
    {
        var action = result.Action;
        var oldPid = result.OldProcessId;
        var newPid = result.NewProcessId;
        _ = System.Threading.Tasks.Task.Run(() =>
            DownloadManager.VpnGuardHook?.Invoke(action, oldPid, newPid));
    }

    // Reuse the shipped adapter enumeration/resolution foundation (0.71/0.49).
    private void OnNetworkAvailabilityChanged(object? sender, NetworkAvailabilityEventArgs e)
    {
        if (_disposed || !_service.Config.MasterEnabled) return;
        var cfg = _service.Config;
        var adapters = new ReaDM.Core.Engine.SystemNetworkAdapterInspector().GetAdapters();
        var match = string.IsNullOrWhiteSpace(cfg.BoundAdapterGuid) ? null
            : adapters.FirstOrDefault(a => string.Equals(a.Id, cfg.BoundAdapterGuid, StringComparison.OrdinalIgnoreCase));
        var observation = new AdapterObservation(
            match?.Id ?? cfg.BoundAdapterGuid ?? "",
            match?.IsUp ?? false,
            EnumerationSucceeded: true,
            GuidMatches: match is not null);
        _service.OnAdapterObservation(observation, DateTimeOffset.UtcNow);
    }

    public VpnActionResult RequestEngineRestart(int oldPid)
        => _service.RequestAction(VpnAction.EngineRestart, TorrentAutonomyLevel.Automatic,
            oldProcessId: oldPid);

    public VpnActionResult RequestPauseAll()
        => _service.RequestAction(VpnAction.PauseAll, TorrentAutonomyLevel.Automatic);

    public VpnActionResult RequestResumeAll()
        => _service.RequestAction(VpnAction.ResumeAll, TorrentAutonomyLevel.Automatic);

    public void ApplyConfigNow(VpnGuardConfig config)
    {
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        _service.ActionPublished -= OnActionPublished;
        _service.Dispose();
    }
}
