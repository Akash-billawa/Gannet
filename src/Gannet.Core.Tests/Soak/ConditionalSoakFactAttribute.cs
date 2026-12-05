using Xunit;

namespace Gannet.Core.Tests.Soak;

/// <summary>
/// WP-M7: xUnit 2.x gate for the Final Soak. Normal/CI runs skip cleanly;
/// GANNET_RUN_FINAL_SOAK=1 executes the real qualification soak.
/// </summary>
public sealed class ConditionalSoakFactAttribute : FactAttribute
{
    public ConditionalSoakFactAttribute(string defaultSkipReason)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("GANNET_RUN_FINAL_SOAK"),
                "1", StringComparison.Ordinal))
            Skip = defaultSkipReason;
    }
}
