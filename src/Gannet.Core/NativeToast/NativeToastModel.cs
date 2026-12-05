using System;
using System.Collections.Generic;

namespace Gannet.Core.NativeToast;

// TASK 0.99 (F29) — pure, WPF/WinRT-free model for OPT-IN native Windows toast
// notifications. All OS interaction lives in the Shell adapter (AD-F29-04,
// direct inbox WinRT). Default is OFF: zero AUMID/COM registration, zero HKCU
// writes, and byte-identical in-app ShowToast behavior.
public sealed record NativeToastConfig(
    int Version = 1,
    bool EnableNativeWindowsToasts = false,
    string TestGroup = "Gannet-TASK-0.99")
{
    public static NativeToastConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (string.IsNullOrWhiteSpace(TestGroup)) errors.Add("group_empty");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

public sealed record NativeToastRequest(
    string EventId, string Title, string Message, string DownloadId, DateTimeOffset AtUtc);

public sealed record NativeToastActivation(
    string Action, string DownloadId, bool Valid, string Reason, DateTimeOffset AtUtc);

public sealed record NativeToastDelivery(
    string EventId, bool NativeAttempted, bool NativeEmitted, string Reason, DateTimeOffset AtUtc);

public static class NativeToastFacts
{
    // The unpackaged toast identity. A Start Menu shortcut carrying this value
    // (and SetCurrentProcessExplicitAppUserModelID) is required for Windows 11
    // to render toasts for the Win32 shell.
    public const string Aumid = "Gannet.DesktopApp";
    public const string GroupPrefix = "Gannet.F29.";
    public const string ActionFocus = "focus";
    public const string ActionOpenFile = "openfile";
    public const string ActionOpenFolder = "openfolder";
    public const string ActionDelete = "delete";

    // The complete action vocabulary a toast button may send back. Anything
    // else is rejected before the UI sees it.
    public static readonly string[] Actions =
    {
        ActionFocus, ActionOpenFile, ActionOpenFolder, ActionDelete
    };

    public static bool IsKnownAction(string? action)
        => action is not null
            && (action.Equals(ActionFocus, StringComparison.OrdinalIgnoreCase)
                || action.Equals(ActionOpenFile, StringComparison.OrdinalIgnoreCase)
                || action.Equals(ActionOpenFolder, StringComparison.OrdinalIgnoreCase)
                || action.Equals(ActionDelete, StringComparison.OrdinalIgnoreCase));
    public const string ReasonOff = "native_toasts_disabled";
    public const string ReasonElevated = "elevated_process";
    public const string ReasonUnsupported = "unsupported_os";
    public const string ReasonRegistrationFailed = "registration_failed";
    public const string ReasonEmitted = "native_toast_emitted";
    public const string ReasonUnknownDownload = "unknown_download_id";
    public const string ReasonInvalidArgs = "invalid_activation_args";

    public const string HonestLimitsDisclosure =
        "Native Windows toast notifications are OPT-IN and OFF by default (F29). When off, no native OS " +
        "API is touched: zero AUMID/COM registration and zero HKCU writes, and the in-app ShowToast path " +
        "is byte-identical. When on, Gannet uses the direct inbox WinRT toast API (AD-F29-04) to register " +
        "an AUMID and emit real OS toasts ALONGSIDE the in-app toast (AD-F29-02) — never instead of it. " +
        "Real OS delivery is proven by ToastNotificationManager.History.GetHistory(aumid) and an HKCU " +
        "AUMID readback, not by a mock. Windows may suppress the visual banner (Focus Assist / Quiet " +
        "Hours / enterprise policy) — history readback proves Notification Center ingestion, not on-screen " +
        "visibility. Elevated/admin processes, Windows below 10 1809, and registration failure degrade to " +
        "in-app ShowToast and are journaled. Cold-start click activation requires a COM activator; where " +
        "not registered, foreground activation only is supported and disclosed. Toast buttons offer Open in " +
        "Gannet, Open File, Open Folder and Delete; each is foreground activation, is validated against the " +
        "downloads this run emitted, and is rejected if the download id is unknown. Test-mode runs use an " +
        "isolated Group/Tag and unregister on teardown so production registration is never polluted. " +
        "No fabricated toasts, no new polling loop, no C1/caps/Gate contribution, no AT-13 rebind. " +
        "Existing AutomationIds are unchanged (AT-13); no rebind of pinned UI. " +
        "No self-acceptance — every verdict remains reviewer classification, owner acceptance pending.";

    public static readonly string[] JournalKinds =
    {
        "native_toast.config_changed", "native_toast.registration_changed", "native_toast.emitted",
        "native_toast.activation", "native_toast.degraded", "native_toast.teardown",
        "native_toast.invalid_store"
    };

    // Structured activation args: action=focus&downloadId=<id>. Never paths/commands.
    public static NativeToastActivation ParseActivation(string? args, ISet<string> knownDownloadIds, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(args))
            return new NativeToastActivation("", "", false, ReasonInvalidArgs, now);
        var action = ""; string? downloadId = null;
        foreach (var part in args.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length != 2) continue;
            if (kv[0] == "action") action = kv[1];
            else if (kv[0] == "downloadId") downloadId = kv[1];
        }
        if (!IsKnownAction(action) || string.IsNullOrWhiteSpace(downloadId))
            return new NativeToastActivation(action, downloadId ?? "", false, ReasonInvalidArgs, now);
        if (!knownDownloadIds.Contains(downloadId))
            return new NativeToastActivation(action, downloadId, false, ReasonUnknownDownload, now);
        return new NativeToastActivation(action, downloadId, true, "valid", now);
    }

    public static string BuildTag(NativeToastRequest r) => r.EventId;
    public static string BuildGroup(NativeToastConfig c) => GroupPrefix + c.TestGroup;
}
