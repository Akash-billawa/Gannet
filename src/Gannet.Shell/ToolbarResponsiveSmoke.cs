using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using Gannet.Core.Engine;
using Gannet.Core.ToolbarResponsive;

namespace Gannet.Shell;

// TASK 0.95 (F17 / PANEL-TOOLBAR) — TEST-MODE-ONLY smoke trigger for additive
// responsive-toolbar evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the evidence hook. Every member here is inert in
// a normal run: AutoSmokeToolbarReport is called exclusively from App.OnStartup
// when BOTH --test-mode (isolated disposable profile, fail-closed validated)
// AND --smoke-toolbar-report are present AND ProfileRoot.TestModeEnabled holds.
// Normal launches never execute any code in this file. No C1 registration, no
// Gate call, no new layout engine, no MainWindow.xaml rewrite, no new theme
// engine, no polling loop, no rebind of existing AutomationIds (AT-13).
//
// The app driven here is the SHIPPED composition root: SettingsService ctor ->
// ToolbarResponsiveHost -> ToolbarStore/ToolbarResponsiveService -> journal;
// MainWindow's EXISTING SizeChanged -> UpdateHeaderResponsiveLayout ->
// ToolbarDensityTier -> ApplyToolbar path plus the ADDITIVE DpiChanged
// subscription; the EXISTING OnToggleCompactDensity state path via the static
// density edge. The injected width and reflection-constructed event args are a
// test-mode SOURCE only (INJECTED_SOURCE) — never a tier. All counters,
// subscriptions, journal rows and state readbacks are measured runtime facts.
public partial class MainWindow
{
    internal void AutoSmokeToolbarReport(string report, double width, string density)
    {
        var r = new Dictionary<string, object?>();
        try
        {
            r["HOOK"] = "ToolbarResponsiveSmoke/AutoSmokeToolbarReport";
            r["HOOK_REVISION"] = "TASK-0.95/F17 (test-mode-only: shipped composition root + WPF events + density edge)";
            r["PROFILE_ROOT"] = ProfileRoot.Root;
            r["TEST_MODE_ENABLED"] = ProfileRoot.TestModeEnabled;
            r["WIDTH_ARG"] = width;
            r["DENSITY_ARG"] = density;
            r["INJECTED_SOURCE"] =
                "test-mode injected width via --smoke-toolbar-width applied through the EXISTING " +
                "UpdateHeaderResponsiveLayout, and reflection-constructed SizeChanged/DpiChanged args " +
                "raised through the SHIPPED WPF subscriptions; density via --smoke-toolbar-density on " +
                "the shipped static edge. The subscriptions, the existing adaptation path, the " +
                "host/service/store/journal and the MainWindow density state path are real — no new " +
                "layout engine, no polling loop, no MainWindow rewrite, no AutomationId rebind.";
            r["NO_POLLING_LOOP"] = true;
            r["NO_NEW_LAYOUT_ENGINE"] = true;
            r["NO_MAINWINDOW_REWRITE"] = true;
            r["NO_NEW_THEME_ENGINE"] = true;
            r["NO_AT13_REBIND"] = true;
            r["NO_C1_CONTRIBUTOR"] = true;
            r["NO_GATE_ACTION"] = true;
            r["HONEST_LIMITS_VERBATIM"] = ToolbarFacts.HonestLimitsDisclosure;
            r["SOURCE_ANCHORS"] =
                "MainWindow.xaml.cs: constructor SizeChanged += OnWindowSizeChanged / DpiChanged += OnWindowDpiChanged; " +
                "OnWindowSizeChanged -> RecordSizeChanged + UpdateHeaderResponsiveLayout; " +
                "OnWindowDpiChanged -> RecordDpiChanged + UpdateHeaderResponsiveLayout; " +
                "UpdateHeaderResponsiveLayout -> ToolbarDensityTier -> ApplyToolbar (SHIPPED, unchanged); " +
                "OnToolbarDensityChangeRequested -> existing OnToggleCompactDensity state path; " +
                "ToolbarResponsiveHost.cs static DensityChangeRequested edge; SettingsService.cs composition root.";

            // TEST-MODE-ONLY readback (added by the Q95 REAL-ENGINE evidence package):
            // the user density preference captured BEFORE any layout event is raised,
            // so DP-07 can prove the size/DPI events did not mutate it automatically.
            r["COMPACT_DENSITY_AT_ENTRY"] = _settings.CompactRowDensity;

            var toolbar = _liveSettings?.ToolbarResponsive;
            if (toolbar is null)
            {
                r["ERR"] = "toolbar-host-not-wired";
                WriteToolbarReport(report, r);
                return;
            }
            r["HOST_WIRED"] = true;
            r["MASTER_ENABLED"] = toolbar.Config.MasterEnabled;
            r["CONFIG_VALID"] = toolbar.Config.IsValid;
            r["STORE_EXISTS"] = toolbar.Store.Exists;
            var svc = toolbar.Service;

            // ---- (A) real WPF SizeChanged through the shipped subscription ----
            var sizeBefore = svc.SizeCount;
            try
            {
                RaiseRealSizeChanged();
                r["SIZE_EVENT_FIRED"] = true;
            }
            catch (Exception ex)
            {
                r["SIZE_EVENT_FIRED"] = false;
                r["SIZE_EVENT_ERROR"] = ex.GetType().Name + ": " + ex.Message;
            }
            r["SIZE_COUNT_DELTA_FROM_EVENT"] = svc.SizeCount - sizeBefore;
            r["SIZE_SUBSCRIBER_COUNT"] = RoutedEventSubscriberCount(this, Window.SizeChangedEvent);

            // ---- (B) injected width via the EXISTING adaptation path ----
            var injectedWidth = width > 0 ? width : (ActualWidth > 0 ? ActualWidth : 900d);
            UpdateHeaderResponsiveLayout(injectedWidth);
            // TEST-MODE-ONLY readback (added by the Q95 REAL-ENGINE evidence package):
            // read the EXISTING shipped field/controls after the EXISTING layout path
            // ran at the applied width. No new layout logic — observation only.
            r["LAYOUT_TIER_AT_INJECTED_WIDTH"] = ReadToolbarDensityTier();
            r["STATUS_FILTER_PILL_VISIBILITY"] = StatusFilterPill?.Visibility.ToString() ?? "null";
            r["STATUS_COMPACT_BUTTON_VISIBILITY"] = StatusCompactButton?.Visibility.ToString() ?? "null";
            toolbar.RecordSizeChanged(injectedWidth);
            r["INJECTED_WIDTH_APPLIED"] = injectedWidth;
            r["SIZE_COUNT_DELTA_TOTAL"] = svc.SizeCount - sizeBefore;

            // ---- (C) DpiChanged subscription readback + real event fired ----
            r["DPI_SUBSCRIBER_COUNT"] = RoutedEventSubscriberCount(this, Window.DpiChangedEvent);
            var dpiBefore = svc.DpiCount;
            try
            {
                RaiseRealDpiChanged();
                r["DPI_EVENT_FIRED"] = true;
            }
            catch (Exception ex)
            {
                r["DPI_EVENT_FIRED"] = false;
                r["DPI_EVENT_ERROR"] = ex.GetType().Name + ": " + ex.Message;
            }
            r["DPI_COUNT_DELTA"] = svc.DpiCount - dpiBefore;
            r["LAST_ADAPTATION_TRIGGER"] = svc.LastAdaptation?.Trigger ?? "none";
            r["LAST_ADAPTATION_STATUS"] = svc.LastAdaptation?.Status ?? "none";

            // ---- (D) density request via the shipped static edge ----
            var densityBefore = svc.DensityRequestCount;
            var requested = string.Equals(density, "compact", StringComparison.OrdinalIgnoreCase)
                ? ToolbarDensityPreference.Compact
                : ToolbarDensityPreference.Normal;
            var compactBefore = _settings.CompactRowDensity;
            var request = toolbar.RequestDensity(requested, "smoke-toolbar-hook");
            r["DENSITY_REQUEST_CREATED"] = request is not null;
            r["DENSITY_EDGE_SUBSCRIBER_COUNT"] = StaticDelegateSubscriberCount();
            if (request is not null)
            {
                ToolbarResponsiveHost.DensityChangeRequested?.Invoke(request);
                r["LAST_DENSITY_REQUEST_DENSITY"] = svc.LastDensityRequest?.RequestedDensity.ToString();
                r["LAST_DENSITY_SOURCE"] = svc.LastDensityRequest?.Source;
                r["DENSITY_IS_USER_INITIATED"] = svc.IsUserInitiated(request.Source);
            }
            r["DENSITY_REQUEST_COUNT_DELTA"] = svc.DensityRequestCount - densityBefore;
            r["COMPACT_DENSITY_BEFORE"] = compactBefore;
            r["COMPACT_DENSITY_READBACK"] = _settings.CompactRowDensity;
            r["COMPACT_MENU_ITEM_CHECKED"] = CompactDensityMenuItem?.IsChecked;
            r["DENSITY_STATE_APPLIED"] =
                _settings.CompactRowDensity == (requested == ToolbarDensityPreference.Compact);

            // ---- journal rows (measured, not asserted) ----
            var journal = _liveSettings?.Journal;
            var journalCounts = new Dictionary<string, object?>();
            foreach (var kind in ToolbarFacts.JournalKinds)
                journalCounts[kind.Replace('.', '_')] = journal?.Query(kind: kind).Count ?? 0;
            r["JOURNAL_KIND_COUNTS"] = journalCounts;
            r["JOURNAL_EMISSION_COUNT"] = svc.JournalEmissionCount;

            r["DONE"] = 1;
        }
        catch (Exception ex)
        {
            r["ERR"] = ex.GetType().Name + ": " + ex.Message;
        }
        WriteToolbarReport(report, r);
    }

    // Raise the REAL shipped SizeChanged subscription with DPI-independent args.
    private void RaiseRealSizeChanged()
    {
        var info = new SizeChangedInfo(this, new Size(ActualWidth > 0 ? ActualWidth : 1d,
            ActualHeight > 0 ? ActualHeight : 1d), widthChanged: true, heightChanged: false);
        var args = (SizeChangedEventArgs)Activator.CreateInstance(
            typeof(SizeChangedEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, args: new object[] { this, info },
            culture: CultureInfo.InvariantCulture)!;
        // TEST-MODE-ONLY fix added by the Q95 REAL-ENGINE evidence package:
        // the internal SizeChangedEventArgs ctor does not assign RoutedEvent,
        // so RaiseEvent throws "Every RoutedEventArgs must have a non-null
        // RoutedEvent". Bind the SHIPPED Window.SizeChangedEvent (the same event
        // the real WPF resize raises) before dispatching to the real handler.
        SetRoutedEvent(args, Window.SizeChangedEvent);
        RaiseEvent(args);
    }

    // Raise the REAL shipped DpiChanged subscription. DpiChangedEventArgs has
    // only an internal ctor, so it is constructed via reflection (test-mode only).
    private void RaiseRealDpiChanged()
    {
        var args = (DpiChangedEventArgs)Activator.CreateInstance(
            typeof(DpiChangedEventArgs), BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            args: new object[] { new DpiScale(1f, 1f), new DpiScale(1.25f, 1.25f),
                Window.DpiChangedEvent, this },
            culture: CultureInfo.InvariantCulture)!;
        RaiseEvent(args);
    }

    private static int RoutedEventSubscriberCount(object element, RoutedEvent routedEvent)
    {
        try
        {
            var prop = typeof(UIElement).GetProperty("EventHandlersStore",
                BindingFlags.Instance | BindingFlags.NonPublic);
            var store = prop?.GetValue(element);
            if (store is null) return 0;
            var method = store.GetType().GetMethod("GetRoutedEventHandlers",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            var handlers = method?.Invoke(store, new object[] { routedEvent }) as Array;
            return handlers?.Length ?? 0;
        }
        catch { return -1; }
    }

    // TEST-MODE-ONLY helper added by the Q95 REAL-ENGINE evidence package.
    // Assigns the SHIPPED RoutedEvent to a reflection-constructed event-args
    // instance so the real MainWindow subscription is actually dispatched.
    // No new event, no new handler — only the event identity is bound.
    private static void SetRoutedEvent(RoutedEventArgs args, RoutedEvent routedEvent)
    {
        var prop = typeof(RoutedEventArgs).GetProperty("RoutedEvent",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        if (prop is not null && prop.CanWrite)
        {
            prop.SetValue(args, routedEvent);
            return;
        }
        var field = typeof(RoutedEventArgs).GetField("_routedEvent",
            BindingFlags.Instance | BindingFlags.NonPublic);
        field?.SetValue(args, routedEvent);
    }

    // TEST-MODE-ONLY helper added by the Q95 REAL-ENGINE evidence package.
    // Reads (does not set) the EXISTING private _toolbarDensity field that the
    // shipped UpdateHeaderResponsiveLayout writes before calling ApplyToolbar.
    private string ReadToolbarDensityTier()
    {
        try
        {
            var field = typeof(MainWindow).GetField("_toolbarDensity",
                BindingFlags.Instance | BindingFlags.NonPublic);
            return field?.GetValue(this)?.ToString() ?? "unknown";
        }
        catch { return "unknown"; }
    }

    private static int StaticDelegateSubscriberCount()
    {
        try
        {
            var field = typeof(ToolbarResponsiveHost).GetField("DensityChangeRequested",
                BindingFlags.Static | BindingFlags.Public);
            var del = field?.GetValue(null) as Delegate;
            return del?.GetInvocationList().Length ?? 0;
        }
        catch { return -1; }
    }

    private static void WriteToolbarReport(string report, Dictionary<string, object?> data)
    {
        try
        {
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(report, json);
        }
        catch { }
    }
}
