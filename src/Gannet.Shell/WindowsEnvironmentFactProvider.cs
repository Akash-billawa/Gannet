using System;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Gannet.Core.Rules;
using Windows.Networking.Connectivity;

namespace Gannet.Shell;

// TASK 0.83 (F18 / SLICE 5): Windows environmental trigger fact provider.
// Reads adapter type, metered state, AC/battery power state, and foreground
// process name (never window title) with a 5 s in-memory cache. No polling
// loop or background timer — reads are driven by RulesHost's existing poll.
// Any probe failure yields Unknown / null; never fabricates a value.
public sealed class WindowsEnvironmentFactProvider : IEnvironmentFactProvider
{
    public static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromSeconds(5);

    private readonly object _cacheLock = new();
    private readonly TimeSpan _cacheDuration;
    private readonly Func<EnvironmentFactSnapshot>? _probeOverride;
    private DateTimeOffset? _cachedAtUtc;
    private EnvironmentFactSnapshot? _cached;

    public WindowsEnvironmentFactProvider(
        TimeSpan? cacheDuration = null,
        Func<EnvironmentFactSnapshot>? probeOverride = null)
    {
        _cacheDuration = cacheDuration ?? DefaultCacheDuration;
        _probeOverride = probeOverride;
    }

    public EnvironmentFactSnapshot Read(DateTimeOffset now)
    {
        lock (_cacheLock)
        {
            if (_cached is not null
                && _cachedAtUtc.HasValue
                && now >= _cachedAtUtc.Value
                && now - _cachedAtUtc.Value < _cacheDuration)
            {
                return _cached;
            }

            EnvironmentFactSnapshot fresh;
            try
            {
                fresh = _probeOverride is not null ? _probeOverride() : ProbeAll();
            }
            catch
            {
                fresh = new EnvironmentFactSnapshot(0, 0, 0, TriBool.Unknown);
            }

            _cached = fresh;
            _cachedAtUtc = now;
            return fresh;
        }
    }

    private static EnvironmentFactSnapshot ProbeAll()
        => new(
            ActiveCount: 0,
            TotalDownloadSpeed: 0,
            TotalUploadSpeed: 0,
            EngineRunning: TriBool.Unknown,
            AdapterType: ReadAdapterType(),
            Metered: ReadMetered(),
            OnBattery: ReadOnBattery(),
            ForegroundApp: ReadForegroundApp());

    private static string? ReadAdapterType()
    {
        try
        {
            var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(ni => ni.OperationalStatus == OperationalStatus.Up
                             && ni.NetworkInterfaceType != NetworkInterfaceType.Loopback
                             && ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToList();

            if (interfaces.Count == 0) return "unknown";

            var chosen = interfaces.FirstOrDefault(ni =>
            {
                try { return ni.GetIPProperties().GatewayAddresses.Count > 0; }
                catch { return false; }
            }) ?? interfaces[0];

            return MapInterfaceType(chosen.NetworkInterfaceType);
        }
        catch
        {
            return null;
        }
    }

    private static string MapInterfaceType(NetworkInterfaceType type) => type switch
    {
        NetworkInterfaceType.Wireless80211 => "wifi",
        NetworkInterfaceType.Ethernet
            or NetworkInterfaceType.Ethernet3Megabit
            or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.FastEthernetFx
            or NetworkInterfaceType.GigabitEthernet => "ethernet",
        NetworkInterfaceType.Wwanpp
            or NetworkInterfaceType.Wwanpp2 => "cellular",
        _ => "unknown"
    };

    private static TriBool ReadMetered()
    {
        try
        {
            var profile = NetworkInformation.GetInternetConnectionProfile();
            var cost = profile?.GetConnectionCost();
            if (cost is null) return TriBool.Unknown;

            return cost.NetworkCostType switch
            {
                NetworkCostType.Unrestricted => TriBool.False,
                NetworkCostType.Fixed or NetworkCostType.Variable => TriBool.True,
                _ => TriBool.Unknown
            };
        }
        catch
        {
            return TriBool.Unknown;
        }
    }

    private static TriBool ReadOnBattery()
    {
        try
        {
            if (!GetSystemPowerStatus(out var status)) return TriBool.Unknown;
            return status.ACLineStatus switch
            {
                0 => TriBool.True,
                1 => TriBool.False,
                255 => TriBool.Unknown,
                _ => TriBool.Unknown
            };
        }
        catch
        {
            return TriBool.Unknown;
        }
    }

    private static string? ReadForegroundApp()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;

            _ = GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == 0) return null;

            using var process = Process.GetProcessById((int)pid);
            var name = process.ProcessName;
            return string.IsNullOrWhiteSpace(name) ? null : name;
        }
        catch
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
}
