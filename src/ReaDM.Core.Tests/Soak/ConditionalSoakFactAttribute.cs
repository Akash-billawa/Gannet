using Xunit;

namespace ReaDM.Core.Tests.Soak;

/// <summary>
/// WP-M7: xUnit 2.x gate for the Final Soak. Normal/CI runs skip cleanly;
/// READM_RUN_FINAL_SOAK=1 executes the real qualification soak.
/// </summary>
public sealed class ConditionalSoakFactAttribute : FactAttribute
{
    public ConditionalSoakFactAttribute(string defaultSkipReason)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("READM_RUN_FINAL_SOAK"),
                "1", StringComparison.Ordinal))
            Skip = defaultSkipReason;
    }
}
