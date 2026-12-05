using System;
using Gannet.Core.Caps;

namespace Gannet.Core.Settings;

// TASK 0.81 (C1 / R3): exposes the active profile's global caps as a MEDIUM
// contributor without changing F9's apply path.
public sealed class ProfileService
{
    private readonly ProfileStore _store;
    public ProfileService(ProfileStore store) { _store = store; }

    public CapContributor? GetActiveCaps(DateTimeOffset now)
    {
        var id = _store.ActiveId();
        var profile = _store.Get(id);
        if (profile is null) return null;
        long Read(string key)
        {
            if (!profile.Values.TryGetValue(key, out var raw)) return 0;
            if (long.TryParse(raw, out var v)) return v;
            // Numeric suffixes used by built-ins (1M / 512K) map to bytes.
            if (raw.EndsWith("M", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(raw[..^1], out var m)) return (long)(m * 1024 * 1024);
            if (raw.EndsWith("K", StringComparison.OrdinalIgnoreCase)
                && double.TryParse(raw[..^1], out var k)) return (long)(k * 1024);
            return 0;
        }
        return new CapContributor("profile-" + id, ContributorPriorityClass.MEDIUM,
            Read("max-overall-download-limit"), Read("max-overall-upload-limit"),
            (int)Read("max-concurrent-downloads"), now, null, "active profile caps");
    }
}
