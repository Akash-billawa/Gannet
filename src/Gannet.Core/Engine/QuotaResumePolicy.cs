using System.Globalization;

namespace Gannet.Core.Engine;

/// <summary>Why a download row is currently paused.</summary>
public enum PauseReason
{
    /// <summary>Running normally, or already finished.</summary>
    None,
    /// <summary>The quota meter stopped it; the scheduler owns this row.</summary>
    Quota,
    /// <summary>The user paused it by hand; the scheduler must not touch it.</summary>
    Manual,
    /// <summary>Paused awaiting a browser confirmation click.</summary>
    Held
}

/// <summary>
/// Decides which paused rows a quota window roll may resume. Only rows the
/// quota itself stopped are resumed: a manual pause and a held row stay paused
/// for good, and a row that is no longer part of an active queue is never
/// resumed.
/// </summary>
public static class QuotaResumePolicy
{
    /// <summary>
    /// True when the row may be resumed because a fresh quota window opened.
    /// Requires the row to still be tracked and present in the live row list,
    /// still paused, not manually paused and not held.
    /// </summary>
    public static bool ShouldResumeOnWindowRoll(bool isTracked, bool isPresent,
        bool isPaused, bool manualPause, bool isHeld, bool quotaReached)
    {
        if (!isTracked || !isPresent || !isPaused) return false;
        if (manualPause || isHeld) return false;
        return !quotaReached;
    }

    /// <summary>
    /// Classifies a paused row so the caller can log why it was left alone.
    /// </summary>
    public static PauseReason Classify(bool manualPause, bool isHeld, bool quotaPaused)
        => manualPause ? PauseReason.Manual
            : isHeld ? PauseReason.Held
            : quotaPaused ? PauseReason.Quota
            : PauseReason.None;

    /// <summary>The quota day/hour stamp a row was paused under.</summary>
    public static string WindowKey(DateTime localNow) =>
        localNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
