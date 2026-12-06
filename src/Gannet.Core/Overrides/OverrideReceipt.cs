using System;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R2): typed receipt consumed by the UI. "active" is never shown
// before the getOption read-back completes.
public sealed record OverrideReceipt(
    string Option,
    string Intended,
    string? ReadBack,
    string Status,       // applied | applied_normalized | drift_detected | deferred | refused | engine_error
    string Message,
    DateTimeOffset At,
    long ReadBackMs = 0)
{
    public static OverrideReceipt Deferred(string option, string intended, string nextEffect, DateTimeOffset at)
        => new(option, intended, null, "deferred", "takes effect " + nextEffect, at);
    public static OverrideReceipt Refused(string option, string intended, string reason, DateTimeOffset at)
        => new(option, intended, null, "refused", "refused: " + reason, at);
}
