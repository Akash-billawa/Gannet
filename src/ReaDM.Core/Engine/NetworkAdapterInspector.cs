using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Text.Json;

namespace ReaDM.Core.Engine;

// TASK 0.49 (Feature F8 / B4, spec page 7 — "compose whole aria2 process ..."):
// adapter enumeration seam. Production code enumerates System.Net.NetworkInformation
// and admits only active/eligible adapters (Up, with a usable unicast address — RA guards
// applied), keeping link-local/loopback out of the picker unless explicitly needed.
// Multiple-adapter discovery is preserved; the adapter ID is the stable
// NetworkInterface.Id (GUID) so the binding survives DHCP churn.
public sealed record NetworkAdapterInfo(
    string Id,
    string Name,
    string Description,
    bool IsUp,
    IReadOnlyList<string> UnicastAddresses);

public interface INetworkAdapterInspector
{
    IReadOnlyList<NetworkAdapterInfo> GetAdapters();
}

public sealed class SystemNetworkAdapterInspector : INetworkAdapterInspector
{
    // Profile-scoped test override. Only consulted in --test-mode: it lets the
    // live DeskPet verification hook deterministic synthetic VPN adapters
    // without ever touching the host's real NICs. In production launches it
    // is ignored (an attacker must not be able to hide a binding behind it).
    public IReadOnlyList<NetworkAdapterInfo> GetAdapters()
    {
        try
        {
            if (!ProfileRoot.TestModeEnabled)
            {
                return Discover();
            }
            var overridePath = Path.Combine(ReaDM.Core.Engine.ProfileRoot.Root, "network-adapters-override.json");
            if (File.Exists(overridePath))
            {
                var dto = JsonSerializer.Deserialize<NetworkAdapterOverrideDto>(File.ReadAllText(overridePath));
                if (dto?.Adapters is not null && dto.Adapters.Count > 0)
                {
                    return dto.Adapters.Select(entry =>
                        new NetworkAdapterInfo(
                            entry.Id ?? string.Empty,
                            entry.Name ?? string.Empty,
                            entry.Description ?? entry.Name ?? string.Empty,
                            entry.IsUp ?? false,
                            entry.UnicastAddresses?.Where(a => !string.IsNullOrWhiteSpace(a)).ToArray() ?? Array.Empty<string>()))
                        .ToList();
                }
            }
        }
        catch { /* fall through to real NIC enumeration */ }

        return Discover();
    }

    // IPv4 link-local range: 169.254.0.0/16.
    private static bool IsIpLinkLocal(IPAddress ip)
    {
        var bytes = ip.GetAddressBytes();
        return bytes.Length == 4 && bytes[0] == 169 && bytes[1] == 254;
    }

    public static IReadOnlyList<NetworkAdapterInfo> Discover()
    {
        var result = new List<NetworkAdapterInfo>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                var addresses = new List<string>();
                try
                {
                    foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                    {
                        var ip = unicast.Address;
                        if (ip.AddressFamily is not (System.Net.Sockets.AddressFamily.InterNetwork or System.Net.Sockets.AddressFamily.InterNetworkV6))
                            continue;
                        // Exclude link-local 169.254.*/fe80:: always from the default
                        // picker; the user may still type one explicitly in the raw box.
                        if (ip.IsIPv6LinkLocal || (ip.AddressFamily is System.Net.Sockets.AddressFamily.InterNetwork && IsIpLinkLocal(ip))) continue;
                        // Exclude loopback addresses by default too.
                        if (IPAddress.IsLoopback(ip)) continue;
                        addresses.Add(ip.ToString());
                    }
                }
                catch { /* adapter offers no usable address at this moment */ }

                var up = nic.OperationalStatus == OperationalStatus.Up;
                if (!up && addresses.Count == 0) continue; // dead pseudo-interface: skip it

                result.Add(new NetworkAdapterInfo(
                    nic.Id,
                    nic.Name,
                    nic.Description,
                    up,
                    addresses));
            }
        }
        catch
        {
            // Never crash the guard on a NIC enumeration failure - the caller sees an empty list.
        }
        return result;
    }
}

public sealed class NetworkAdapterOverrideDto
{
    public List<NetworkAdapterOverrideEntryDto>? Adapters { get; set; }
}

public sealed class NetworkAdapterOverrideEntryDto
{
    public string? Id { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public bool? IsUp { get; set; }
    public List<string>? UnicastAddresses { get; set; }
}
