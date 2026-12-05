namespace Gannet.Core.Engine;

// Decides the torrent completion transition for the two aria2 lifecycle
// notifications. Pure policy; callers verify the payload and query the engine.
//
// Semantics (authoritative spec, pages 10 and 21):
//   Event A aria2.onBtDownloadComplete — payload complete, seeding may continue.
//   Event B aria2.onDownloadComplete   — payload complete and seeding over.
//
// Payload completion and seeding are independent facts; the row must never
// look fully finished while the engine still seeds.
public enum TorrentCompletionTransition
{
    // Payload complete, seeding still active: keep the row in the Seeding state.
    StaySeeding,
    // Lifecycle over (or never started seeding): move the row to Completed.
    MarkCompleted,
    // Selected payload is not complete; surface an error rather than fake it.
    PayloadVerificationFailed
}

public static class TorrentCompletionDecision
{
    // Event A policy. `payloadVerified` must come from VerifyPayloadSelection;
    // `seeder` is the engine's tellStatus.seeder at the moment of the event
    // (true = seeding continues). `seederKnown` = false when the status could
    // not be read; in that case stay Seeding (polling reconciles later, and
    // Event B still terminates correctly).
    public static TorrentCompletionTransition OnPayloadComplete(bool payloadVerified, bool seeder, bool seederKnown)
        => OnPayloadComplete(payloadVerified, seeder, seederKnown, seedingConfigured: false);

    // TASK 0.68: aria2 can publish onBtDownloadComplete BEFORE tellStatus.seeder
    // flips to true. When the job was submitted with a seeding goal, Event A
    // is by definition the start of seeding - never mark the row Completed on
    // a lagging flag. Event B (status complete) still terminates the lifecycle.
    public static TorrentCompletionTransition OnPayloadComplete(
        bool payloadVerified, bool seeder, bool seederKnown, bool seedingConfigured)
    {
        if (!payloadVerified) return TorrentCompletionTransition.PayloadVerificationFailed;
        if (seedingConfigured) return TorrentCompletionTransition.StaySeeding;
        if (!seederKnown) return TorrentCompletionTransition.StaySeeding;
        return seeder ? TorrentCompletionTransition.StaySeeding : TorrentCompletionTransition.MarkCompleted;
    }

    // Event B policy. The payload must remain complete; if it was never
    // verified (restore raced the notification), verify before transitioning.
    public static TorrentCompletionTransition OnDownloadComplete(bool payloadVerified) =>
        payloadVerified ? TorrentCompletionTransition.MarkCompleted : TorrentCompletionTransition.PayloadVerificationFailed;
}
