namespace Gannet.Core.Engine;

// Delivery-policy decisions for consequential completion actions. One place,
// consulted by the dispatcher and by tests. The policy per action is:
//
//   CompletionDialog       at-least-once. A fresh dialog is the desired end
//                          state; re-showing after a crash is harmless and
//                          rare. Retry is safe.
//   CompletionExtras       at-least-once. Handlers (sound, server timestamp,
//                          AV scan) are per-cycle idempotent/harmless when
//                          re-run. Retry is safe.
//   GrabberOfflineRewrite  at-least-once. The rewrite is deterministic from
//                          the same inputs, so re-running is idempotent.
//                          Retry is safe.
//   AfterDownloadOpen      AT-MOST-ONCE. An external command or OS open action
//                          whose outcome is unknowable after a crash; it must
//                          not be re-executed once attempted. On uncertain
//                          prior outcome it is suppressed and the delivery
//                          record is closed.
//   QuotaRegister          AT-MOST-ONCE. Re-registering payload bytes would
//                          double-credit the quota window; a crash before the
//                          delivery ack must NOT re-count the bytes.
//   ShutdownOnCompletion   AT-MOST-ONCE. Re-arming a shutdown countdown whose
//                          result is uncertain is unsafe; suppressed after the
//                          first attempt.
//
// No action may be executed outside the dispatcher, and at-most-once actions
// are never retried: an uncertain prior attempt closes the record as
// delivered with the skip noted, rather than re-running the side effect.
public static class CompletionActionPolicy
{
    public static bool IsAtMostOnce(CompletionActionType actionType) => actionType switch
    {
        CompletionActionType.AfterDownloadOpen => true,
        CompletionActionType.QuotaRegister => true,
        CompletionActionType.ShutdownOnCompletion => true,
        _ => false
    };

    public static bool IsSafeToRetry(CompletionActionType actionType) => !IsAtMostOnce(actionType);

    public static string Describe(CompletionActionType actionType) => actionType switch
    {
        CompletionActionType.CompletionDialog =>
            "at-least-once; re-show after crash is harmless; retry safe",
        CompletionActionType.CompletionExtras =>
            "at-least-once; handlers idempotent per cycle; retry safe",
        CompletionActionType.GrabberOfflineRewrite =>
            "at-least-once; deterministic rewrite; retry safe",
        CompletionActionType.AfterDownloadOpen =>
            "at-most-once; uncertain prior outcome suppresses re-execution",
        CompletionActionType.QuotaRegister =>
            "at-most-once; bytes never re-credited after uncertain outcome",
        CompletionActionType.ShutdownOnCompletion =>
            "at-most-once; shutdown countdown never re-armed after uncertain outcome",
        _ => "unknown action type; never executed"
    };
}
