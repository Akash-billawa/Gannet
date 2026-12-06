namespace Gannet.Core.Engine;

// TASK 0.68 - two-stage torrent completion semantics from the 12 Nov 2026
// spec (Seeding section):
//   Event A  aria2.onBtDownloadComplete: payload finished, aria2 is seeding.
//            Completed-file actions fire NOW; row is labelled Seeding.
//   Event B  aria2.onDownloadComplete:   seeding over (goal reached).
//            Seeding complete audit + "When the goal is reached" action.
// Ratio: ShareRatioSeedCriteria.cc:52-62 - a torrent with NOTHING COMPLETE
// counts as done (never divide by zero, never NaN/Infinity).
public enum TorrentWhenGoalReachedAction
{
    StopAndKeepInList,
    RemoveFromListAndKeepFiles
}

public static class TorrentWhenGoalReachedActionExtensions
{
    // Maps the persisted enum without changing the settings.json contract.
    public static TorrentWhenGoalReachedAction ToGoalAction(this TorrentCompletionAction action)
        => action == TorrentCompletionAction.RemoveAndKeepFiles
            ? TorrentWhenGoalReachedAction.RemoveFromListAndKeepFiles
            : TorrentWhenGoalReachedAction.StopAndKeepInList;
}

public static class TorrentSeedingLifecycle
{
    // TASK 0.69 Seam 1: an aria2 job whose completedLength >= totalLength but
    // whose status is still "active"/seeder is STILL SEEDING - never finalize
    // the row on the size comparison alone. Only a real "complete" status
    // (or an explicit no-seed lifecycle) may close the row.
    public static bool MustRemainSeeding(string? aria2Status, bool seeder,
        long completedBytes, long totalBytes)
        => totalBytes > 0 && completedBytes >= totalBytes
           && string.Equals(aria2Status, "active", StringComparison.OrdinalIgnoreCase)
           && seeder;

    // TASK 0.69 Seam 2: the share-ratio numerator spans sessions. aria2's
    // uploadedLength resets to 0 in each fresh engine, so roll the observed
    // current-session value into the row's persisted prior total whenever a
    // session ends (pause/stop/engine swap) before the next session starts.
    public static long RollUploadedIntoPrior(long priorSessionUploadedBytes, long currentSessionUploadedBytes)
        => Math.Max(0, priorSessionUploadedBytes) + Math.Max(0, currentSessionUploadedBytes);

    public static double ComputeShareRatioAcrossSessions(
        long priorSessionUploadedBytes, long currentSessionUploadedBytes, long completedBytes)
        => ComputeShareRatio(RollUploadedIntoPrior(priorSessionUploadedBytes, currentSessionUploadedBytes), completedBytes);

    public sealed record Transition(
        bool FirePayloadCompleteNow,
        bool IsSeeding,
        bool FireSeedingCompleteNow,
        bool ShouldRemoveRowKeepFiles);

    public static double ComputeShareRatio(long totalUploadedBytes, long completedBytes)
    {
        if (completedBytes <= 0) return 0.0; // ShareRatioSeedCriteria.cc:52-62
        return (double)Math.Max(0, totalUploadedBytes) / completedBytes;
    }

    public static bool IsRatioGoalMet(long totalUploadedBytes, long completedBytes, double targetRatio)
    {
        if (completedBytes <= 0) return true; // nothing complete counts as done
        return ComputeShareRatio(totalUploadedBytes, completedBytes) + 1e-9 >= targetRatio;
    }

    // Pure state machine. `aria2ReportedComplete` is Event B (status complete).
    // `seedingWasConfigured` prevents the removal action on a Don't-seed job,
    // where both events collapse into one.
    public static Transition EvaluateTransition(
        bool wasPayloadComplete,
        bool isCurrentlyActiveInAria2,
        bool isAria2SeederFlag,
        long completedBytes,
        long totalBytes,
        bool aria2ReportedComplete,
        TorrentWhenGoalReachedAction goalAction,
        bool seedingWasConfigured = true)
    {
        var payloadNow = !wasPayloadComplete
            && ((isCurrentlyActiveInAria2 && isAria2SeederFlag
                 && totalBytes > 0 && completedBytes >= totalBytes)
                || aria2ReportedComplete);
        var seeding = !aria2ReportedComplete && isCurrentlyActiveInAria2 && isAria2SeederFlag;
        return new Transition(
            FirePayloadCompleteNow: payloadNow,
            IsSeeding: seeding,
            FireSeedingCompleteNow: aria2ReportedComplete,
            ShouldRemoveRowKeepFiles: aria2ReportedComplete && seedingWasConfigured
                && goalAction == TorrentWhenGoalReachedAction.RemoveFromListAndKeepFiles);
    }
}
