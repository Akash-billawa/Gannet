using System;
using System.Collections.Generic;

namespace Gannet.Core.ToastPreferences;

// TASK 0.97 (F27) — ADDITIVE in-app toast preference layer over the shipped
// ShowToast + CompletionOutbox/CompletionActionDispatcher path. NOT native
// Windows toasts (CANNOT — RES-97-02). No new framework/loop (AD-97-01).
public enum ToastEventType { Completion = 0, Error = 1, Warning = 2 }

public sealed record ToastNotificationConfig(
    int Version = 1,
    bool MasterEnabled = true,
    bool ShowCompletionToast = true,
    bool ShowErrorToast = true,
    bool ShowWarningToast = false)
{
    public static ToastNotificationConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

public sealed record ToastPreferenceRequest(
    string RequestId, ToastEventType EventType, bool Visible, string Source, DateTimeOffset AtUtc);

public sealed record ToastDeliveryRecord(
    string EventId, ToastEventType EventType, bool Delivered, string Reason, DateTimeOffset AtUtc);

public static class ToastFacts
{
    public const string ReasonEnabled = "enabled_by_preference";
    public const string ReasonDisabled = "disabled_by_preference";
    public const string ReasonMasterOff = "master_off";
    public const string ReasonNoDelivery = "no_delivery";

    // v1.1 amendment per AD-F29-03 / CR-F29-03 (2026-11-23): the four load-bearing
    // assertions below are now explicitly scoped to the in-app path and to the
    // default state where the F29 native-toast opt-in is OFF. Every frozen F27
    // pin substring is preserved verbatim; only scoping and the F29 cross-reference
    // are added. The owner authorized F29 (RES-97-02) in owner-acceptance.md.
    public const string HonestLimitsDisclosure =
        "No native Windows toast framework is shipped in the default in-app path. 0.97 adds preferences " +
        "over the existing in-app toast/outbox path only. On that in-app path — and in the default state " +
        "where the F29 opt-in native setting is off — notifications appear inside Gannet, not in the " +
        "Windows Action Center, and are never delivered after Gannet closes. Per-event-type toggles gate " +
        "whether the existing in-app ShowToast is invoked; no new notification framework, no native OS " +
        "notification API, no new rendering path, no second polling loop (the shipped completion " +
        "dispatcher timer is reused), and no fabricated toasts are introduced by this in-app layer. " +
        "Toasts reflect only real completion/outbox events. Default behavior and existing AutomationIds " +
        "are unchanged (AT-13). Native OS toast was a documented CANNOT in v1 (RES-97-02); the owner " +
        "subsequently authorized F29, an opt-in native OS path that is off by default and separate from " +
        "this in-app disclosure — see docs/specs/TASK-0.99-SPEC.md.";

    public static readonly string[] JournalKinds =
    {
        "toast.display_toggled", "toast.event_processed", "toast.delivered",
        "toast.config_changed", "toast.flag_changed", "toast.recovered", "toast.invalid_store"
    };

    public static bool EnabledFor(ToastNotificationConfig config, ToastEventType type)
        => type switch
        {
            ToastEventType.Completion => config.ShowCompletionToast,
            ToastEventType.Error => config.ShowErrorToast,
            ToastEventType.Warning => config.ShowWarningToast,
            _ => false
        };
}
