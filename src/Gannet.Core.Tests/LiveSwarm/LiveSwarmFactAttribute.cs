using Xunit;

namespace Gannet.Core.Tests.LiveSwarm;

// Public-swarm tests are opt-in: normal and CI runs must stay deterministic and
// network-free. Set GANNET_LIVE_SWARM=1 to execute the real DHT/tracker probe.
public sealed class LiveSwarmFactAttribute : FactAttribute
{
    public LiveSwarmFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("GANNET_LIVE_SWARM"),
                "1", StringComparison.Ordinal))
        {
            Skip = "Live public-swarm smoke is opt-in; set GANNET_LIVE_SWARM=1 and provide aria2c.exe (GANNET_ARIA2_EXE or publish_out/aria2c.exe).";
        }
    }
}
