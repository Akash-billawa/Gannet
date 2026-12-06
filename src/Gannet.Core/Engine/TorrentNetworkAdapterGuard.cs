using System.Net;
using System.Linq;

namespace Gannet.Core.Engine;

// TASK 0.49 (Feature F8 / B4, spec page 7 — "Pages 8 & 24" / page 16/19/24):
// the engine-start guard for a bound network adapter. Pure, deterministic,
// never throws. Policy:
//
//   Unbound -> allowed, EffectiveIp = null. No --interface flag is emitted.
//   Bound and present & up & still holds the chosen IP -> allowed, EffectiveIp = that IP.
//   Bound and present & up but IP changed (e.g., VPN reconnect) -> allowed,
//       re-resolved to the adapter's current primary unicast IP of the same family,
//       audited as an explicit re-resolution.
//   Bound and missing / down / no usable unicast IP -> NOT allowed,
//       ErrorMessage = "Adapter not found".
//
// Detection order matches the spec: adapter ID exact (case-insensitive),
// then adapter name exact (case-insensitive), then "active adapter owning
// the configured IP" (the raw-IP binding legacy case).
public sealed record AdapterResolutionResult(
    bool IsBound,
    bool AllowedToStart,
    string? EffectiveIpAddress,
    string? ErrorMessage,
    string? AuditReason);

public static class TorrentNetworkAdapterGuard
{
    public const string AdapterNotFoundMessage = "Adapter not found";

    public static AdapterResolutionResult Resolve(
        string? boundAdapterId,
        string? boundAdapterName,
        string? boundIp,
        INetworkAdapterInspector? inspector = null)
    {
        var id = boundAdapterId?.Trim() ?? string.Empty;
        var name = boundAdapterName?.Trim() ?? string.Empty;
        var ip = boundIp?.Trim() ?? string.Empty;
        if (id.Length == 0 && name.Length == 0 && ip.Length == 0)
        {
            return new AdapterResolutionResult(false, true, null, null, null);
        }

        IReadOnlyList<NetworkAdapterInfo> adapters;
        try { adapters = (inspector ?? new SystemNetworkAdapterInspector()).GetAdapters(); }
        catch { adapters = Array.Empty<NetworkAdapterInfo>(); }

        NetworkAdapterInfo? match = null;
        if (id.Length > 0) match = adapters.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
        if (match is null && name.Length > 0) match = adapters.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));
        if (match is null && ip.Length > 0) match = adapters.FirstOrDefault(a => a.IsUp && a.UnicastAddresses.Any(addr => string.Equals(addr, ip, StringComparison.OrdinalIgnoreCase)));

        if (match is null)
        {
            return new AdapterResolutionResult(true, false, null, AdapterNotFoundMessage,
                $"adapter-guard-blocked: {AdapterNotFoundMessage} (bound={(id.Length > 0 ? id : ip)})");
        }

        if (!match.IsUp)
        {
            return new AdapterResolutionResult(true, false, null, AdapterNotFoundMessage,
                $"adapter-guard-blocked: {AdapterNotFoundMessage} (adapter '{match.Name}' present but not Up)");
        }

        var addresses = match.UnicastAddresses;
        if (addresses.Count == 0)
        {
            return new AdapterResolutionResult(true, false, null, AdapterNotFoundMessage,
                $"adapter-guard-blocked: {AdapterNotFoundMessage} (adapter '{match.Name}' present but has no usable unicast IP)");
        }

        // Case A: the adapter still holds the chosen IP (exact, case-insensitive).
        if (ip.Length > 0)
        {
            var held = addresses.FirstOrDefault(addr => string.Equals(addr, ip, StringComparison.OrdinalIgnoreCase));
            if (held is not null)
            {
                return new AdapterResolutionResult(true, true, held, null, null);
            }
        }
        else
        {
            // No specific IP was chosen: bind to the adapter's current primary
            // address (first IPv4 preferred, else first IPv6 / first whatever).
            var primary = PreferIpv4(addresses) ?? PreferIpv6(addresses) ?? addresses[0];
            return new AdapterResolutionResult(true, true, primary, null, null);
        }

        // Case B: adapter present & up, IP changed (e.g. VPN reconnect). Re-resolve
        // to the adapter's current primary unicast address of the same address
        // family as the previously stored one.
        bool wantIpv4;
        if (IPAddress.TryParse(ip, out var parsed))
        {
            wantIpv4 = parsed.AddressFamily is System.Net.Sockets.AddressFamily.InterNetwork;
        }
        else
        {
            wantIpv4 = true;
        }
        var reResolved = (wantIpv4
                ? addresses.FirstOrDefault(addr => IPAddress.TryParse(addr, out var p) && p.AddressFamily is System.Net.Sockets.AddressFamily.InterNetwork)
                : addresses.FirstOrDefault(addr => IPAddress.TryParse(addr, out var p) && p.AddressFamily is System.Net.Sockets.AddressFamily.InterNetworkV6))
            ?? PreferIpv4(addresses) ?? addresses[0];

        return new AdapterResolutionResult(true, true, reResolved, null,
            $"adapter-guard: re-resolved '{match.Name}' {ip} -> {reResolved}");
    }

    private static string? PreferIpv4(IReadOnlyList<string> addresses)
        => addresses.FirstOrDefault(addr => IPAddress.TryParse(addr, out var parsed)
            && parsed.AddressFamily is System.Net.Sockets.AddressFamily.InterNetwork);

    private static string? PreferIpv6(IReadOnlyList<string> addresses)
        => addresses.FirstOrDefault(addr => IPAddress.TryParse(addr, out var parsed)
            && parsed.AddressFamily is System.Net.Sockets.AddressFamily.InterNetworkV6);
}
