namespace Gannet.Core.Rules;

// TASK 0.83 (F18): feature flag. Default inert; when off the engine is unregistered,
// makes no contribution and issues no actions (R-83-53). Mirrors 0.82 scheduler flag.
public static class RulesFeatureFlags
{
    public static bool UseRules { get; set; } = false;
}
