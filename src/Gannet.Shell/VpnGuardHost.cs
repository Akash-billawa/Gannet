using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.VpnGuard;

namespace Gannet.Shell;

// TASK 0.89 (F23 / B11 / GOV-83-03 / G14): the SHIPPED app composition root for
// the VPN/network-interface guard. NO C1 contributor, NO Gate bypass, NO engine
// write from this class. Adapter monitoring is EVENT-DRIVEN via
// NetworkChange.NetworkAvailabilityChanged and NetworkChange.NetworkAddressChanged
// — no polling loop, no timer, no background bitfield/getPeers. Gate-approved
// actions are published to the shipped DownloadManager.VpnGuardHook (full engine
// restart for global options).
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
        NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
        EvaluateCurrentAdapter();
    }

    public VpnGuardService Service => _service;
    public VpnGuardConfig Config => _service.Config;
    public IPAddress? BoundLocalAddress { get; private set; }

    public static IPAddress? SelectUsableLocalAddress(NetworkAdapterInfo? adapter)
    {
        if (adapter is null || !adapter.IsUp || adapter.UnicastAddresses is null)
            return null;

        IPAddress? firstIpv6 = null;
        foreach (var raw in adapter.UnicastAddresses)
        {
            if (string.IsNullOrWhiteSpace(raw) || !IPAddress.TryParse(raw.Trim(), out var ip))
                continue;
            if (IPAddress.IsLoopback(ip))
                continue;
            if (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
                continue;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                if (IsIpv4LinkLocal(ip)) continue;
                return ip;
            }
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal) continue;
                firstIpv6 ??= ip;
            }
        }
        return firstIpv6;
    }

    public static IPAddress? ResolveBoundLocalAddress(
        IReadOnlyList<NetworkAdapterInfo>? adapters,
        string? boundAdapterGuid)
    {
        if (adapters is null || string.IsNullOrWhiteSpace(boundAdapterGuid))
            return null;
        var match = adapters.FirstOrDefault(a =>
            string.Equals(a.Id, boundAdapterGuid.Trim(), StringComparison.OrdinalIgnoreCase));
        return SelectUsableLocalAddress(match);
    }

    private static bool IsIpv4LinkLocal(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254;
    }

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
        => EvaluateCurrentAdapter();

    private void OnNetworkAddressChanged(object? sender, EventArgs e)
        => EvaluateCurrentAdapter();

    private void EvaluateCurrentAdapter()
    {
        if (_disposed) return;

        var cfg = _service.Config;
        if (!cfg.MasterEnabled || string.IsNullOrWhiteSpace(cfg.BoundAdapterGuid))
        {
            BoundLocalAddress = null;
            DownloadManager.HttpBindAddress = null;
            return;
        }

        IReadOnlyList<NetworkAdapterInfo> adapters;
        bool enumerationSucceeded;
        try
        {
            adapters = new SystemNetworkAdapterInspector().GetAdapters();
            enumerationSucceeded = true;
        }
        catch
        {
            adapters = Array.Empty<NetworkAdapterInfo>();
            enumerationSucceeded = false;
        }

        if (!enumerationSucceeded)
        {
            BoundLocalAddress = null;
            DownloadManager.HttpBindAddress = null;
            _service.OnAdapterObservation(
                new AdapterObservation(cfg.BoundAdapterGuid!, false, EnumerationSucceeded: false, GuidMatches: false),
                DateTimeOffset.UtcNow);
            return;
        }

        var match = adapters.FirstOrDefault(a =>
            string.Equals(a.Id, cfg.BoundAdapterGuid.Trim(), StringComparison.OrdinalIgnoreCase));
        BoundLocalAddress = SelectUsableLocalAddress(match);
        DownloadManager.HttpBindAddress = BoundLocalAddress;

        var observation = new AdapterObservation(
            match?.Id ?? cfg.BoundAdapterGuid!,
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
        EvaluateCurrentAdapter();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        NetworkChange.NetworkAvailabilityChanged -= OnNetworkAvailabilityChanged;
        NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
        _service.ActionPublished -= OnActionPublished;
        _service.Dispose();
        BoundLocalAddress = null;
        DownloadManager.HttpBindAddress = null;
    }
}
