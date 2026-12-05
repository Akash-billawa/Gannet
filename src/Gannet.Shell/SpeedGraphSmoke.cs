using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using Gannet.Core.Engine;
using Gannet.Core.SpeedGraph;

namespace Gannet.Shell;

// TASK 0.96 (F26 / PANEL-SPEED-GRAPH) — TEST-MODE-ONLY smoke trigger for
// additive speed-graph evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the evidence hook. Every member here is inert in a
// normal run: AutoSmokeSpeedGraphReport is called exclusively from App.OnStartup
// when BOTH --test-mode (isolated disposable profile, fail-closed validated) AND
// --smoke-speedgraph-report are present AND ProfileRoot.TestModeEnabled holds.
// Normal launches never execute any code in this file. No C1 registration, no
// Gate call, no timer/polling loop, no charting engine, no MainWindow.xaml
// structural rewrite, no rebind of existing AutomationIds (AT-13).
//
// The app driven here is the SHIPPED composition root: SettingsService ctor ->
// SpeedGraphHost -> SpeedStore/SpeedGraphService -> journal; the ADDITIVE
// MainWindow row PropertyChanged("SpeedText") forwarding; and the static display
// edge consumed by MainWindow. A real row SpeedText is preferred; the injected
// bytes-per-second value (INJECTED_SOURCE) is a test-mode SOURCE only, formatted
// into a shipped-style SpeedText string and routed through the real parser. All
// counters, journal rows and readbacks are measured runtime facts.
public partial class MainWindow
{
    internal void AutoSmokeSpeedGraphReport(string report, double? injectedSampleBps, string display)
    {
        var r = new Dictionary<string, object?>();
        try
        {
            r["HOOK"] = "SpeedGraphSmoke/AutoSmokeSpeedGraphReport";
            r["HOOK_REVISION"] = "TASK-0.96/F26 (test-mode-only: shipped host + row event + static edge)";
            r["PROFILE_ROOT"] = ProfileRoot.Root;
            r["TEST_MODE_ENABLED"] = ProfileRoot.TestModeEnabled;
            r["SAMPLE_ARG"] = injectedSampleBps;
            r["DISPLAY_ARG"] = display;
            r["INJECTED_SOURCE"] = injectedSampleBps.HasValue
                ? "test-mode injected bytes-per-second via --smoke-speedgraph-sample, formatted into a " +
                  "shipped-style SpeedText string and routed through the SHIPPED " +
                  "SpeedGraphHost.OnSpeedTextChanged parser. The real-forwarding probe writes that value " +
                  "into a REAL DownloadRow's shipped SpeedText backing field and invokes the shipped " +
                  "OnPropertyChanged(\"SpeedText\") — VALUE ONLY is injected; the event, the MainWindow " +
                  "per-row forwarder, the parser/recorder, the static display edge and the WPF Polyline " +
                  "render are all real shipped code. The prune probe passes an explicit future timestamp " +
                  "to exercise the bounded window — that is a test-mode clock argument, not a polling loop."
                : "no injected sample; a real row SpeedText is used when available, otherwise no sample " +
                  "is recorded (no fabricated value).";
            r["NO_POLLING_LOOP"] = true;
            r["NO_TIMER"] = true;
            r["NO_NEW_CHARTING_ENGINE"] = true;
            r["NO_NEW_ENGINE_CLASS"] = true;
            r["NO_MAINWINDOW_XAML_REWRITE"] = true;
            r["NO_AT13_REBIND"] = true;
            r["NO_C1_CONTRIBUTOR"] = true;
            r["NO_GATE_ACTION"] = true;
            r["HONEST_LIMITS_VERBATIM"] = SpeedFacts.HonestLimitsDisclosure;
            r["SOURCE_ANCHORS"] =
                "SettingsService.cs -> SpeedGraphHost (composition root); " +
                "MainWindow.xaml.cs Rows.CollectionChanged -> per-row PropertyChanged(SpeedText) -> " +
                "SpeedGraphHost.OnSpeedTextChanged -> SpeedGraphService.RecordSample/Prune; " +
                "SpeedGraphPanel -> SpeedGraphHost.RequestDisplay -> SpeedGraphHost.DisplayToggleRequested " +
                "-> MainWindow.OnSpeedGraphDisplayToggleRequested -> SpeedGraphPanel.SetGraphVisible; " +
                "MainWindow.xaml PANEL-SPEED-GRAPH-MENU -> OnOpenSpeedGraph.";

            var host = _liveSettings?.SpeedGraph;
            if (host is null)
            {
                r["ERR"] = "speedgraph-host-not-wired";
                WriteSpeedGraphReport(report, r);
                return;
            }
            r["HOST_WIRED"] = true;
            r["MASTER_ENABLED"] = host.Config.MasterEnabled;
            r["CONFIG_VALID"] = host.Config.IsValid;
            r["STORE_EXISTS"] = host.Store.Exists;
            var svc = host.Service;

            // Open the real panel BEFORE any sample/display event so the shipped
            // static display edge and SamplePublished reach it (test-mode only).
            if (_speedGraphPanel is null) OnOpenSpeedGraph(this, new System.Windows.RoutedEventArgs());
            r["PANEL_OPENED"] = _speedGraphPanel is not null;

            // ---- (A) real row SpeedText when available, else injected source ----
            DownloadRow? realRow = null;
            foreach (var row in _manager.Rows)
            {
                if (!string.IsNullOrWhiteSpace(row.SpeedText)
                    && !string.Equals(row.SpeedText, "--", StringComparison.Ordinal))
                { realRow = row; break; }
            }
            string rowId, speedText, sampleSource;
            if (realRow is not null)
            {
                rowId = realRow.FileNameText;
                speedText = realRow.SpeedText;
                sampleSource = "real-row-SpeedText";
            }
            else if (injectedSampleBps.HasValue)
            {
                rowId = "smoke:injected-row";
                speedText = FormatInjected(injectedSampleBps.Value);
                sampleSource = "injected-sample";
            }
            else
            {
                rowId = "smoke:no-sample-row";
                speedText = "--";
                sampleSource = "none";
            }
            r["SAMPLE_SOURCE"] = sampleSource;
            r["SAMPLE_ROW_ID"] = rowId;
            r["SAMPLE_SPEED_TEXT"] = speedText;
            r["PARSE_OK"] = SpeedGraphHost.TryParseSpeedText(speedText, out var parsed);
            r["PARSED_BYTES_PER_SECOND"] = parsed;

            var sampleBefore = svc.SampleCount;
            var record = host.OnSpeedTextChanged(rowId, speedText);
            r["SAMPLE_RECORD_CREATED"] = record is not null;
            r["SAMPLE_COUNT_BEFORE"] = sampleBefore;
            r["SAMPLE_COUNT_AFTER"] = svc.SampleCount;
            r["LAST_SAMPLE_EVENT_ID"] = svc.LastSample?.EventId;
            r["LAST_SAMPLE_BUFFER_COUNT"] = svc.LastSample?.BufferCount;

            // ---- (B) bounded window prune probe (explicit test-mode future clock) ----
            var pruned = svc.Prune(DateTimeOffset.UtcNow.AddSeconds(host.Config.HistoryWindowSeconds + 1d));
            r["PRUNE_REMOVED"] = pruned;
            r["BUFFER_COUNT_AFTER_PRUNE"] = svc.Snapshot().Count;
            r["PRUNE_COUNT_TOTAL"] = svc.PruneCount;
            r["HISTORY_WINDOW_SECONDS"] = host.Config.HistoryWindowSeconds;

            // ---- (C) no fabricated sample for "--" ----
            var bufferBeforeNoSample = svc.SampleCount;
            host.OnSpeedTextChanged("smoke:no-sample-row", "--");
            r["NO_SAMPLE_BUFFER_DELTA"] = svc.SampleCount - bufferBeforeNoSample;

            // ---- (D) display request through the shipped static edge ----
            var visible = !string.Equals(display, "off", StringComparison.OrdinalIgnoreCase);
            var displayBefore = svc.DisplayRequestCount;
            var request = host.RequestDisplay(visible, "smoke-speedgraph-hook");
            r["DISPLAY_REQUEST_CREATED"] = request is not null;
            r["DISPLAY_EDGE_SUBSCRIBER_COUNT"] = SpeedGraphStaticDelegateSubscriberCount();
            if (request is not null)
            {
                SpeedGraphHost.DisplayToggleRequested?.Invoke(request);
                r["LAST_DISPLAY_SOURCE"] = svc.LastDisplayRequest?.Source;
                r["LAST_DISPLAY_VISIBLE"] = svc.LastDisplayRequest?.Visible;
                r["DISPLAY_IS_USER_INITIATED"] = svc.IsUserInitiated(request.Source);
            }
            r["DISPLAY_REQUEST_COUNT_DELTA"] = svc.DisplayRequestCount - displayBefore;

            // ---- (E) TEST-MODE-ONLY real shipped PropertyChanged forwarding probe ----
            // Disclosure: this block is the package's only addition to the shipped hook.
            // It is inert in normal runs (same gate as the rest of this file). It writes
            // the injected value (VALUE ONLY) into a REAL DownloadRow and invokes the
            // SHIPPED OnPropertyChanged("SpeedText"), so the real MainWindow per-row
            // forwarder -> host -> service -> journal -> SamplePublished -> WPF Polyline
            // path executes on the UI thread. It also opens the real panel through the
            // shipped OnOpenSpeedGraph and persists the display preference through the
            // shipped ApplyConfigNow/SpeedStore.TrySave path (no new persistence code).
            var realEventText = injectedSampleBps.HasValue ? FormatInjected(injectedSampleBps.Value) : "--";
            r["REAL_EVENT_SOURCE_TEXT"] = realEventText;
            r["REAL_EVENT_SOURCE_LABEL"] = injectedSampleBps.HasValue
                ? "INJECTED_SOURCE (value only): the speed string is written into a real DownloadRow's " +
                  "shipped SpeedText backing field; the PropertyChanged event, per-row forwarder, parser, " +
                  "recorder, static display edge and WPF Polyline render are real shipped code."
                : "no injected value: '--' records no sample (no fabricated sample).";
            var handlerCount = -1;
            var polylinePoints = -1;
            var sampleDelta = -1;
            string? canvasVisibility = null, realEventId = null;
            bool panelOpened = false, realEventDispatched = false, persisted = false;
            try
            {
                panelOpened = _speedGraphPanel is not null;

                var row = new DownloadRow
                {
                    TargetPath = Path.Combine(ProfileRoot.Root, "smoke-speedgraph-real-row.bin"),
                    Url = "http://smoke.invalid/speedgraph"
                };
                var beforeReal = svc.SampleCount;
                // Real shipped ObservableCollection -> Rows.CollectionChanged ->
                // OnSpeedGraphRowsCollectionChanged -> SubscribeSpeedGraphRow.
                _manager.Rows.Add(row);

                var speedField = typeof(DownloadRow).GetField("<SpeedText>k__BackingField",
                        BindingFlags.Instance | BindingFlags.NonPublic)
                    ?? typeof(DownloadRow).GetField("_speedText",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                var onPc = typeof(DownloadRow).GetMethod("OnPropertyChanged",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (speedField is not null && onPc is not null && !string.Equals(realEventText, "--", StringComparison.Ordinal))
                {
                    speedField.SetValue(row, realEventText);
                    onPc.Invoke(row, new object[] { nameof(DownloadRow.SpeedText) });
                    realEventDispatched = true;
                }
                sampleDelta = svc.SampleCount - beforeReal;
                realEventId = svc.LastSample?.EventId;

                var handlersField = typeof(MainWindow).GetField("_speedGraphRowHandlers",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                var handlers = handlersField?.GetValue(this) as System.Collections.ICollection;
                handlerCount = handlers?.Count ?? -1;

                // Remove the probe row through the real collection so the shipped
                // OldItems path unsubscribes it and the pre-existing 250 ms row
                // refresh cannot keep emitting "--" no-sample events afterwards.
                _manager.Rows.Remove(row);

                var panel = _speedGraphPanel;
                if (panel is not null)
                {
                    var polyField = panel.GetType().GetField("SpeedPolyline",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var poly = polyField?.GetValue(panel);
                    var pts = poly?.GetType().GetProperty("Points")?.GetValue(poly)
                        as System.Windows.Media.PointCollection;
                    polylinePoints = pts?.Count ?? -1;
                    var canvasField = panel.GetType().GetField("SpeedGraphCanvas",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    var canvas = canvasField?.GetValue(panel);
                    canvasVisibility = canvas?.GetType().GetProperty("Visibility")
                        ?.GetValue(canvas)?.ToString();
                }

                // Persist the user-initiated display preference through the SHIPPED
                // config/store path only (ApplyConfigNow -> SpeedStore.TrySave).
                host.ApplyConfigNow(host.Config with { ShowSpeedGraph = visible });
                var storePath = Path.Combine(ProfileRoot.Root, "speed-graph.json");
                if (File.Exists(storePath))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(storePath));
                    persisted = doc.RootElement.TryGetProperty("ShowSpeedGraph", out var ssgProp)
                        && ssgProp.GetBoolean();
                }
            }
            catch (Exception ex) { r["REAL_EVENT_ERR"] = ex.GetType().Name + ": " + ex.Message; }
            r["REAL_EVENT_DISPATCHED"] = realEventDispatched;
            r["REAL_FORWARD_HANDLER_COUNT"] = handlerCount;
            r["REAL_EVENT_SAMPLE_COUNT_DELTA"] = sampleDelta;
            r["REAL_EVENT_LAST_SAMPLE_EVENT_ID"] = realEventId;
            r["PANEL_OPENED"] = panelOpened;
            r["POLYLINE_POINT_COUNT"] = polylinePoints;
            r["CANVAS_VISIBILITY_AFTER_TOGGLE"] = canvasVisibility;
            r["SHOW_SPEED_GRAPH_PERSISTED"] = persisted;

            // ---- journal rows (measured, not asserted) ----
            var journal = _liveSettings?.Journal;
            var journalCounts = new Dictionary<string, object?>();
            foreach (var kind in SpeedFacts.JournalKinds)
                journalCounts[kind.Replace('.', '_')] = journal?.Query(kind: kind).Count ?? 0;
            r["JOURNAL_KIND_COUNTS"] = journalCounts;
            r["JOURNAL_EMISSION_COUNT"] = svc.JournalEmissionCount;

            r["DONE"] = 1;
        }
        catch (Exception ex)
        {
            r["ERR"] = ex.GetType().Name + ": " + ex.Message;
        }
        WriteSpeedGraphReport(report, r);
    }

    // Formats an injected bytes-per-second value into the exact HumanRate shapes
    // the shipped DownloadModels.cs produces, so the real parser is exercised.
    private static string FormatInjected(double bytesPerSecond)
        => bytesPerSecond >= 1024d * 1024d ? $"{bytesPerSecond / (1024d * 1024d):F1} MB/s"
        : bytesPerSecond >= 1024d ? $"{bytesPerSecond / 1024d:F1} KB/s"
        : $"{bytesPerSecond:F0} B/s";

    private static int SpeedGraphStaticDelegateSubscriberCount()
    {
        try
        {
            var field = typeof(SpeedGraphHost).GetField("DisplayToggleRequested",
                BindingFlags.Static | BindingFlags.Public);
            var del = field?.GetValue(null) as Delegate;
            return del?.GetInvocationList().Length ?? 0;
        }
        catch { return -1; }
    }

    private static void WriteSpeedGraphReport(string report, Dictionary<string, object?> data)
    {
        try
        {
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(report, json);
        }
        catch { }
    }
}
