using Xunit;

namespace Gannet.Core.Tests.LiveSwarm;

// Live engine fault tests fetch public metadata and kill/restart a real aria2
// process. They are opt-in so normal/CI runs stay deterministic and offline.
public sealed class LiveFaultFactAttribute : FactAttribute
{
    public LiveFaultFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("GANNET_LIVE_FAULTS"),
                "1", StringComparison.Ordinal))
        {
            Skip = "Live fault injection is opt-in; set GANNET_LIVE_FAULTS=1 and provide aria2c.exe (GANNET_ARIA2_EXE or publish_out/aria2c.exe).";
        }
    }
}
