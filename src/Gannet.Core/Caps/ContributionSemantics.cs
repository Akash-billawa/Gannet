namespace Gannet.Core.Caps;

// TASK 0.81 (C1 / §2.5): single source of truth for the "0" distinction.
// This is the semantic correctness core — one pin per row.
public static class ContributionSemantics
{
    public static bool IsCeiling(ContributorPriorityClass cls, long value, bool isMaxConcurrent)
        => !isMaxConcurrent && cls == ContributorPriorityClass.HARD && value > 0;

    public static bool Contributes(ContributorPriorityClass cls, long value, bool isMaxConcurrent)
        => value > 0 && !(isMaxConcurrent && value == 0);

    // A HARD 0 means "no ceiling" (unrestricted), NOT "no contribution".
    public static bool HardZeroMeansUnrestricted(bool isMaxConcurrent)
        => !isMaxConcurrent;

    public static bool RejectNegative(long value) => value < 0;
}
