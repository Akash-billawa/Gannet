namespace Gannet.Core.Caps;

// TASK 0.81 (C1): F9 coexistence flag. Default true; false is backwards-compat only.
public static class ResolverFeatureFlags
{
    public static bool UseCapResolver { get; set; } = true;
}
