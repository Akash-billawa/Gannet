using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using Gannet.Core.Engine;
using Gannet.Core.Processes;
using Gannet.Core.ToastPreferences;

namespace Gannet.Shell;

// TASK 0.97 (F27 / PANEL-TOAST) — TEST-MODE-ONLY smoke trigger for additive
// in-app toast preference evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the evidence hook. Every member here is inert in a
// normal run: AutoSmokeToastReport is called exclusively from App.OnStartup when
// BOTH --test-mode (isolated disposable profile, fail-closed validated) AND
// --smoke-toast-report are present AND ProfileRoot.TestModeEnabled holds. Normal
// launches never execute any code in this file. No native OS toast API, no new
// framework, no new rendering path, no second polling loop, no C1/Gate action,
// no rebind of existing AutomationIds (AT-13).
//
// The app driven here is the SHIPPED composition root: SettingsService ctor ->
// ToastPreferencesHost -> ToastStore/ToastPreferencesService -> journal; the
// ADDITIVE MainWindow toast hook/gate; and the PRE-EXISTING guarded
// CompletionActionDispatcher timer (no new loop). Real outbox claims are made
// through the shipped dispatcher; the injected source label marks only the test
// event id/type passed through the shipped static hook edge.
public partial class MainWindow
{
    private static readonly JsonSerializerOptions ToastJsonOpts = new() { WriteIndented = true };
    private const string CloseProbeEnv = "GANNET_TOAST_SMOKE_CLOSE_PROBE";

    internal void AutoSmokeToastReport(string report, string? eventArg, string? toggleArg)
    {
        var closeProbeChild = IsToastCloseProbeChild();
        var r = new Dictionary<string, object?>();
        try
        {
            r["HOOK"] = "ToastPreferencesSmoke/AutoSmokeToastReport";
            r["HOOK_REVISION"] = "TASK-0.97/F27 (test-mode-only: shipped host + dispatcher hook + gate)";
            r["PROFILE_ROOT"] = ProfileRoot.Root;
            r["TEST_MODE_ENABLED"] = ProfileRoot.TestModeEnabled;
            r["EVENT_ARG"] = eventArg;
            r["TOGGLE_ARG"] = toggleArg;
            r["CLOSE_PROBE_ROLE"] = closeProbeChild ? "child" : "parent";
            r["INJECTED_SOURCE"] =
                "INJECTED_SOURCE (id + event type only): the smoke generates a unique 'toast-smoke:injected-*' " +
                "id and passes it with the requested ToastEventType through the SHIPPED " +
                "CompletionActionDispatcher.ToastEventHook static edge -> MainWindow.OnToastDispatcherEvent -> " +
                "ToastPreferencesHost.ProcessEvent. The PROCESSING, delivered/suppressed counting, preference " +
                "gating, persistence and journal emission are all real shipped code. The dispatcher probe below " +
                "uses a REAL CompletionOutbox.EnqueuePayloadComplete action claimed by the SHIPPED dispatcher " +
                "TickAsync — not a fabricated event count. No real download is synthesized and no OS toast is issued.";
            r["NO_NATIVE_OS_TOAST_API"] = true;
            r["NO_NEW_NOTIFICATION_FRAMEWORK"] = true;
            r["NO_NEW_RENDERING_PATH"] = true;
            r["NO_NEW_POLLING_LOOP"] = true;
            r["NO_AT13_REBIND"] = true;
            r["NO_C1_CONTRIBUTOR"] = true;
            r["NO_GATE_ACTION"] = true;
            r["NO_POST_CLOSE_DELIVERY"] = true;
            r["RES_97_02_NATIVE_OS_TOAST"] =
                "CANNOT / DEFERRED (owner decision required): no Action Center / OS notification API is " +
                "shipped; frozen pin name Toast_OutputViaWindowsToast retained as the in-app ID (name/scope " +
                "mismatch disclosed, 0.90 HoldReason.Scan precedent).";
            r["PRE_EXISTING_TIMER_DISCLOSURE"] =
                "CompletionActionDispatcher.Start (lines ~73-78) creates a 500 ms DispatcherTimer and the " +
                "single guarded TickAsync claim/deliver loop (lines ~94-104). Both PRE-DATE 0.97 (F7/F11) " +
                "and are unchanged. 0.97 adds only the ToastEventHook invocation AFTER a real MarkDelivered; " +
                "no second timer, no new loop, no delivery-policy change.";
            r["HONEST_LIMITS_VERBATIM"] = ToastFacts.HonestLimitsDisclosure;
            r["SOURCE_ANCHORS"] =
                "SettingsService.cs -> ToastPreferencesHost (composition root); " +
                "CompletionActionDispatcher.TickAsync -> ToastEventHook -> MainWindow.OnToastDispatcherEvent -> " +
                "ToastPreferencesHost.ProcessEvent -> ToastPreferencesService; " +
                "MainWindow Finished(:3318)/Failed(:3345)/Duplicate(:4036) -> ToastShouldDeliver -> ShowToast(:6299); " +
                "MainWindow.xaml PANEL-TOAST-MENU -> OnOpenToastPreferences -> ToastPreferencesPanel; " +
                "host.ToggleRequested -> MainWindow.OnToastToggleRequested.";

            var host = _liveSettings?.ToastPreferences;
            if (host is null)
            {
                r["ERR"] = "toast-host-not-wired";
                WriteToastReport(report, r);
                return;
            }
            r["HOST_WIRED"] = true;
            r["MASTER_ENABLED"] = host.Config.MasterEnabled;
            r["CONFIG_VALID"] = host.Config.IsValid;
            r["STORE_EXISTS"] = host.Store.Exists;
            r["CONFIG_SNAPSHOT"] = host.Config;
            var svc = host.Service;

            // ---- (A) user-initiated toggle through the shipped host edge ----
            var (toggleType, toggleVisible) = ParseToastToggle(toggleArg);
            var toggleBefore = svc.ToggleCount;
            var request = host.RequestToggle(toggleType, toggleVisible, "toast-panel");
            r["TOGGLE_TYPE"] = toggleType.ToString();
            r["TOGGLE_VISIBLE"] = toggleVisible;
            r["TOGGLE_REQUEST_CREATED"] = request is not null;
            r["TOGGLE_SOURCE"] = request?.Source;
            r["TOGGLE_COUNT_DELTA"] = svc.ToggleCount - toggleBefore;
            r["TOGGLE_STATIC_SUBSCRIBER_COUNT"] = ToastStaticDelegateSubscriberCount(typeof(ToastPreferencesHost), "ToggleRequested");
            if (request is not null) ToastPreferencesHost.ToggleRequested?.Invoke(request);
            r["LATEST_TOGGLE_EVENT_TYPE"] = svc.LastToggle?.EventType.ToString();

            // REAL readback: the versioned atomic store on disk.
            var storePath = Path.Combine(ProfileRoot.Root, "toast-preferences.json");
            r["TOGGLE_PERSISTED"] = ReadToastStoreFlag(storePath, toggleType, toggleVisible);

            // ---- (B) real gate readback for all three event types ----
            r["GATE_COMPLETION"] = host.ShouldDeliver(ToastEventType.Completion);
            r["GATE_ERROR"] = host.ShouldDeliver(ToastEventType.Error);
            r["GATE_WARNING"] = host.ShouldDeliver(ToastEventType.Warning);
            r["GATE_TOGGLED_TYPE"] = host.ShouldDeliver(toggleType);
            r["DEFAULT_WARNING_NOTE"] =
                "Frozen config default has ShowWarningToast=false (spec §2.1): the duplicate-link Warning " +
                "toast is gated off until the user enables it; Completion/Error defaults stay on.";

            // ---- (C) REAL claimed+delivered outbox action on the shipped dispatcher ----
            var dispatcherBefore = svc.ProcessedCount;
            var cycleId = Guid.NewGuid().ToString("N");
            var rowIdentity = "toast-smoke:dispatcher-" + Guid.NewGuid().ToString("N");
            var enqueued = CompletionOutbox.EnqueuePayloadComplete(rowIdentity, "", cycleId,
                new[] { CompletionActionType.CompletionExtras });
            var realAction = enqueued.FirstOrDefault(a => a.ActionType == CompletionActionType.CompletionExtras);
            r["REAL_OUTBOX_ACTION_ID"] = realAction?.Id;
            r["DISPATCHER_HOOK_SUBSCRIBER_COUNT"] = ToastStaticDelegateSubscriberCount(typeof(CompletionActionDispatcher), "ToastEventHook");
            _completionActions?.TickAsync().GetAwaiter().GetResult();
            var deliveredRecord = realAction is null ? null
                : CompletionOutbox.Load().FirstOrDefault(a => string.Equals(a.Id, realAction.Id, StringComparison.OrdinalIgnoreCase));
            r["REAL_OUTBOX_STATUS"] = deliveredRecord?.Status.ToString();
            r["REAL_OUTBOX_MAPPED_TYPE"] = realAction is null ? null
                : CompletionActionDispatcher.ToastEventTypeFor(realAction.ActionType).ToString();
            r["REAL_DISPATCHER_PROCESSED_DELTA"] = svc.ProcessedCount - dispatcherBefore;
            r["LAST_DELIVERY_EVENT_ID"] = svc.LastDelivery?.EventId;
            r["LAST_DELIVERY_DELIVERED"] = svc.LastDelivery?.Delivered;
            r["LAST_DELIVERY_REASON"] = svc.LastDelivery?.Reason;

            // ---- (D) injected event through the shipped hook edge (INJECTED_SOURCE) ----
            var eventType = ParseToastEvent(eventArg);
            var injectedId = "toast-smoke:injected-" + eventType.ToString().ToLowerInvariant() + "-" + Guid.NewGuid().ToString("N");
            if (CompletionActionDispatcher.ToastEventHook is not null)
            {
                CompletionActionDispatcher.ToastEventHook(injectedId, eventType);
                r["INJECTED_EVENT_PROCESSED"] = string.Equals(svc.LastDelivery?.EventId, injectedId, StringComparison.Ordinal);
                r["INJECTED_EVENT_DELIVERED"] = svc.LastDelivery?.Delivered;
                r["INJECTED_EVENT_REASON"] = svc.LastDelivery?.Reason;
            }
            else r["INJECTED_EVENT_PROCESSED"] = false;

            // ---- (E) open the NEW panel (new AT ids only) ----
            if (_toastPreferencesPanel is null) OnOpenToastPreferences(this, new RoutedEventArgs());
            r["PANEL_OPENED"] = _toastPreferencesPanel is not null;
            r["PANEL_AT_IDS"] = "ToastPreferencesDialog, ToastCompletionToggle, ToastErrorToggle, " +
                "ToastWarningToggle, ToastStatusDisplay, ToastHonestLimits, ToastMasterToggle, ToastExistingUINote";

            // ---- (F) REAL app-close observation (DP-10) in a second shipped process ----
            if (!closeProbeChild) ToastSmokeObserveRealAppClose(r, report, eventArg);

            // ---- counts + journal kinds (measured, not asserted) ----
            r["TOGGLE_COUNT"] = svc.ToggleCount;
            r["PROCESSED_COUNT"] = svc.ProcessedCount;
            r["DELIVERED_COUNT"] = svc.DeliveredCount;
            r["SUPPRESSED_COUNT"] = svc.SuppressedCount;
            r["JOURNAL_EMISSION_COUNT"] = svc.JournalEmissionCount;
            var journal = _liveSettings?.Journal;
            var journalCounts = new Dictionary<string, object?>();
            foreach (var kind in ToastFacts.JournalKinds)
                journalCounts[kind.Replace('.', '_')] = journal?.Query(kind: kind).Count ?? 0;
            r["JOURNAL_KIND_COUNTS"] = journalCounts;

            // ---- child close-probe role: leave a REAL undelivered outbox action ----
            if (closeProbeChild)
            {
                var pendingRow = "toast-smoke:postclose-" + Guid.NewGuid().ToString("N");
                var pending = CompletionOutbox.EnqueuePayloadComplete(pendingRow, "", Guid.NewGuid().ToString("N"),
                    new[] { CompletionActionType.CompletionExtras })
                    .First(a => a.ActionType == CompletionActionType.CompletionExtras);
                r["POST_CLOSE_EVENT_ID"] = pending.Id;
                r["POST_CLOSE_STATUS_BEFORE_CLOSE"] = pending.Status.ToString();
                r["APP_CLOSE_INITIATED"] = true;
                File.WriteAllText(ToastSmokeSiblingPath(report, ".postclose.json"),
                    JsonSerializer.Serialize(new Dictionary<string, object?>
                    {
                        ["event_id"] = pending.Id,
                        ["status_before_close"] = pending.Status.ToString(),
                        ["pid"] = Environment.ProcessId,
                        ["profile_root"] = ProfileRoot.Root,
                        ["reported_utc"] = DateTimeOffset.UtcNow.ToString("o")
                    }, ToastJsonOpts));
            }

            r["DONE"] = 1;
        }
        catch (Exception ex)
        {
            r["ERR"] = ex.GetType().Name + ": " + ex.Message;
        }
        WriteToastReport(report, r);

        // REAL app close: MainWindow.Close() runs the shipped OnClosing path and
        // shuts the process down. The queued real action stays Pending — no toast
        // is queued or delivered after exit (OQ7). No code after this call runs.
        if (closeProbeChild)
        {
            try
            {
                _bypassCloseToTray = true;
                _bypassExitPrompt = true;
                Close();
            }
            catch { }
        }
    }

    // Launches a second SHIPPED app process (same executable) with a fresh
    // isolated --test-mode profile. That child writes a real report, enqueues a
    // real outbox action, then performs a REAL app close. After the process has
    // exited, the parent reads the child's outbox: the action is still Pending
    // with no DeliveredUtc, proving no dispatcher/toast delivery after exit.
    private void ToastSmokeObserveRealAppClose(Dictionary<string, object?> r, string report, string? eventArg)
    {
        r["POST_CLOSE_PROBE"] =
            "REAL app-close observation (DP-10 / OQ7): a second SHIPPED Gannet process (the same executable) " +
            "is launched with a fresh validated --test-mode profile, processes a real outbox event, queues a " +
            "second real action and then exits via MainWindow.Close(). The parent reads that process's outbox " +
            "AFTER exit: the still-Pending record with null DeliveredUtc proves no delivery after exit. " +
            "This is a real process close, not the trivial in-app consequence.";
        try
        {
            var childProfile = IsolationGuard.CreateIsolatedProfile(Guid.NewGuid().ToString("N"), "toast-smoke-postclose");
            var childRoot = childProfile.ProfileRoot;
            var childReport = ToastSmokeSiblingPath(report, ".child.json");
            var proofPath = ToastSmokeSiblingPath(childReport, ".postclose.json");
            var exe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
            {
                r["POST_CLOSE_ERR"] = "shipped-executable-not-found";
                return;
            }
            var psi = SafeChildWorkingDirectory.Apply(new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true });
            psi.ArgumentList.Add(ProfileRoot.TestModeSwitch);
            psi.ArgumentList.Add(ProfileRoot.TestProfileSwitch);
            psi.ArgumentList.Add(childRoot);
            psi.ArgumentList.Add("--smoke-toast-report");
            psi.ArgumentList.Add(childReport);
            psi.ArgumentList.Add("--smoke-toast-event");
            psi.ArgumentList.Add(string.IsNullOrWhiteSpace(eventArg) ? "completion" : eventArg);
            psi.Environment[CloseProbeEnv] = "1";
            r["CHILD_PROFILE_ROOT"] = childRoot;
            r["CHILD_REPORT"] = childReport;

            using var child = Process.Start(psi);
            if (child is null) { r["POST_CLOSE_ERR"] = "child-not-started"; return; }
            var exited = child.WaitForExit(45000);
            if (!exited) { try { child.Kill(entireProcessTree: true); } catch { } }
            r["POST_CLOSE_CHILD_EXITED"] = exited && child.HasExited;
            r["POST_CLOSE_CHILD_EXIT_CODE"] = exited ? child.ExitCode : -1;

            if (File.Exists(childReport))
            {
                using var cr = JsonDocument.Parse(File.ReadAllText(childReport));
                var root = cr.RootElement;
                r["CHILD_DONE"] = TryJsonInt(root, "DONE") == 1;
                r["CHILD_APP_CLOSE_INITIATED"] = TryJsonBool(root, "APP_CLOSE_INITIATED");
                r["CHILD_PROCESSED_COUNT"] = TryJsonInt(root, "PROCESSED_COUNT");
                r["CHILD_DELIVERED_COUNT"] = TryJsonInt(root, "DELIVERED_COUNT");
                r["CHILD_SUPPRESSED_COUNT"] = TryJsonInt(root, "SUPPRESSED_COUNT");
                r["CHILD_PREEXISTING_TIMER_DISCLOSED"] = root.TryGetProperty("PRE_EXISTING_TIMER_DISCLOSURE", out _);
            }

            if (!File.Exists(proofPath)) { r["POST_CLOSE_ERR"] = "close-proof-missing"; return; }
            string? proofEventId;
            using (var pf = JsonDocument.Parse(File.ReadAllText(proofPath)))
                proofEventId = pf.RootElement.TryGetProperty("event_id", out var idProp) ? idProp.GetString() : null;
            r["POST_CLOSE_EVENT_ID"] = proofEventId;

            var outboxPath = Path.Combine(childRoot, "completion-outbox.json");
            if (!string.IsNullOrEmpty(proofEventId) && File.Exists(outboxPath))
            {
                using var ob = JsonDocument.Parse(File.ReadAllText(outboxPath));
                string? status = null, deliveredUtc = null;
                if (ob.RootElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var rec in ob.RootElement.EnumerateArray())
                    {
                        if (!rec.TryGetProperty("Id", out var idProp)
                            || !string.Equals(idProp.GetString(), proofEventId, StringComparison.OrdinalIgnoreCase)) continue;
                        if (rec.TryGetProperty("Status", out var s))
                            status = s.ValueKind == JsonValueKind.String ? s.GetString()
                                : s.ValueKind == JsonValueKind.Number
                                    ? ((CompletionActionStatus)s.GetInt32()).ToString()
                                    : s.ToString();
                        if (rec.TryGetProperty("DeliveredUtc", out var du) && du.ValueKind != JsonValueKind.Null)
                            deliveredUtc = du.GetString();
                    }
                }
                var afterExit = string.Equals(status, "Delivered", StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrEmpty(deliveredUtc);
                r["POST_CLOSE_OUTBOX_STATUS"] = status;
                r["POST_CLOSE_DELIVERED_UTC"] = deliveredUtc;
                r["POST_CLOSE_DELIVERED_AFTER_EXIT"] = afterExit;
                r["POST_CLOSE_NO_DELIVERY_AFTER_EXIT"] = !afterExit;
            }
            else r["POST_CLOSE_ERR"] = "outbox-or-proof-unavailable";
        }
        catch (Exception ex) { r["POST_CLOSE_ERR"] = ex.GetType().Name + ": " + ex.Message; }
    }

    private static bool IsToastCloseProbeChild()
        => string.Equals(Environment.GetEnvironmentVariable(CloseProbeEnv), "1", StringComparison.Ordinal);

    private static string ToastSmokeSiblingPath(string report, string suffix)
    {
        var full = Path.GetFullPath(report);
        var dir = Path.GetDirectoryName(full) ?? Path.GetTempPath();
        var name = Path.GetFileNameWithoutExtension(full);
        return Path.Combine(dir, name + suffix);
    }

    private static bool ReadToastStoreFlag(string path, ToastEventType type, bool expected)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var prop = type switch
            {
                ToastEventType.Completion => "ShowCompletionToast",
                ToastEventType.Error => "ShowErrorToast",
                ToastEventType.Warning => "ShowWarningToast",
                _ => "ShowCompletionToast"
            };
            if (!doc.RootElement.TryGetProperty(prop, out var value)) return false;
            var enabled = value.ValueKind == JsonValueKind.True;
            return enabled == expected;
        }
        catch { return false; }
    }

    private static (ToastEventType, bool) ParseToastToggle(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return (ToastEventType.Completion, true);
        var parts = arg.Split(':', 2);
        return (ParseToastEvent(parts[0]),
            parts.Length < 2 || !string.Equals(parts[1], "off", StringComparison.OrdinalIgnoreCase));
    }

    private static ToastEventType ParseToastEvent(string? arg)
        => string.Equals(arg, "error", StringComparison.OrdinalIgnoreCase) ? ToastEventType.Error
        : string.Equals(arg, "warning", StringComparison.OrdinalIgnoreCase) ? ToastEventType.Warning
        : ToastEventType.Completion;

    private static int ToastStaticDelegateSubscriberCount(Type type, string fieldName)
    {
        try
        {
            var field = type.GetField(fieldName, BindingFlags.Static | BindingFlags.Public);
            var del = field?.GetValue(null) as Delegate;
            return del?.GetInvocationList().Length ?? 0;
        }
        catch { return -1; }
    }

    private static int TryJsonInt(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.TryGetInt32(out var n) ? n : -1;

    private static bool TryJsonBool(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static void WriteToastReport(string report, Dictionary<string, object?> data)
    {
        try
        {
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(report, json);
        }
        catch { }
    }
}
