using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Gannet.Core.VariantPicker;

namespace Gannet.Shell;

// TASK 0.91 (F13) — TEST-MODE-ONLY smoke trigger for REAL-ENGINE evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the REAL-ENGINE evidence package. Every member
// here is inert in a normal run: AutoSmokePicker is called exclusively from
// App.OnStartup when BOTH --test-mode (isolated disposable profile, fail-closed
// validated) AND --smoke-picker-report are present. Normal launches never
// execute any code in this file. No C1 registration, no Gate call, no engine
// write, no pipeline mutation, no new polling loop, no new muxer/probe.
//
// The picker itself is the SHIPPED composition root: SettingsService ctor ->
// VariantPickerHost -> PickerService -> journal + SelectionPublished ->
// DownloadManager.ApplyVariantSelection -> ApplyVariantSelectionToRow writes
// the existing DownloadRow.Dash*Id fields. This hook only supplies the trigger,
// the real stream URLs and the real user-affordance selection source ("picker").
// The stream content is a REAL DASH MPD / HLS master playlist served over
// loopback by the disposable harness; it is parsed by the SHIPPED read-only
// helper (VariantMetadataHelper) and the SHIPPED parsers.
public partial class MainWindow
{
    internal async void AutoSmokePicker(
        string report,
        string url,
        string? dir,
        string kind,
        string dashUrl,
        string hlsUrl,
        string audioId,
        string textId,
        string dashAudioId)
    {
        var lines = new List<string>();
        try
        {
            lines.Add("HOOK=VariantPickerSmoke/AutoSmokePicker");
            lines.Add("SCENARIO_ARG=" + kind);
            lines.Add("PROFILE_ROOT=" + ProfileRoot.Root);
            lines.Add("TEST_MODE_ENABLED=" + ProfileRoot.TestModeEnabled.ToString(CultureInfo.InvariantCulture));

            var picker = _liveSettings?.Picker;
            if (picker is null)
            {
                lines.Add("ERR=picker-host-not-wired");
                SmokeWrite(report, lines);
                return;
            }
            lines.Add("HOST_WIRED=True");

            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

            // ---- REAL DASH enumeration (read-only helper, shipped parser) ----
            VariantEnumeration dashEnum;
            try
            {
                var dtext = await http.GetStringAsync(dashUrl);
                var dman = DashManifestParser.Parse(dtext, new Uri(dashUrl));
                dashEnum = VariantMetadataHelper.EnumerateDash(dman);
                lines.Add("DASH_MANIFEST_URI=" + dashUrl);
                lines.Add("DASH_MANIFEST_SHA256=" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(dtext))));
                lines.Add("DASH_PARSE_SUCCEEDED=" + dashEnum.ParseSucceeded.ToString(CultureInfo.InvariantCulture));
                lines.Add("DASH_AUDIO_COUNT=" + dashEnum.Audio.Count.ToString(CultureInfo.InvariantCulture));
                lines.Add("DASH_TEXT_COUNT=" + dashEnum.Subtitles.Count.ToString(CultureInfo.InvariantCulture));
                lines.Add("DASH_AUDIO_TRACKS=" + string.Join(";", dashEnum.Audio.Select(t =>
                    t.Id + "|" + t.Kind + "|" + t.Language + "|" + t.Label + "|" + t.Quality + "|" + t.IsDefault)));
                lines.Add("DASH_TEXT_TRACKS=" + string.Join(";", dashEnum.Subtitles.Select(t =>
                    t.Id + "|" + t.Kind + "|" + t.Language + "|" + t.Label + "|" + t.Quality + "|" + t.IsDefault)));
                lines.Add("DASH_REASON=" + dashEnum.Reason);
            }
            catch (Exception ex)
            {
                lines.Add("ERR=dash-enum:" + ex.GetType().Name + ":" + ex.Message);
                SmokeWrite(report, lines);
                return;
            }

            // ---- REAL HLS enumeration (read-only helper, shipped parser) ----
            VariantEnumeration hlsEnum;
            try
            {
                var htext = await http.GetStringAsync(hlsUrl);
                hlsEnum = VariantMetadataHelper.EnumerateHls(htext, new Uri(hlsUrl));
                lines.Add("HLS_PLAYLIST_URI=" + hlsUrl);
                lines.Add("HLS_PLAYLIST_SHA256=" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(htext))));
                lines.Add("HLS_PARSE_SUCCEEDED=" + hlsEnum.ParseSucceeded.ToString(CultureInfo.InvariantCulture));
                lines.Add("HLS_AUDIO_COUNT=" + hlsEnum.Audio.Count.ToString(CultureInfo.InvariantCulture));
                lines.Add("HLS_AUDIO_TRACKS=" + string.Join(";", hlsEnum.Audio.Select(t =>
                    t.Id + "|" + t.Kind + "|" + t.Language + "|" + t.Label + "|" + t.Quality + "|" + t.IsDefault)));
                lines.Add("HLS_SUBTITLE_IN_PLAN=" + hlsEnum.Subtitles.Count.ToString(CultureInfo.InvariantCulture));
                lines.Add("HLS_MEDIA_LINES=" + string.Join(" ; ", htext
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Where(x => x.StartsWith("#EXT-X-MEDIA:", StringComparison.Ordinal))
                    .Select(x => x.Trim())));
                lines.Add("HLS_REASON=" + hlsEnum.Reason);
            }
            catch (Exception ex)
            {
                lines.Add("ERR=hls-enum:" + ex.GetType().Name + ":" + ex.Message);
                SmokeWrite(report, lines);
                return;
            }

            // ---- Real stream through the SHIPPED File Info flow ----
            // DP-07 re-proof: observe the SHIPPED static edge from the test-mode
            // hook so publication by RunFileInfoResult is a MEASURED runtime fact,
            // not just a source anchor. The observer is subscribed before the
            // File Info dialog produces its result and removed immediately after.
            var publishedRequests = 0;
            var publishedDetails = "";
            var rowsAtPublish = -1;
            var rowStatesAtPublish = "";
            Action<string, PickerRequest> publishObserver = (publishedId, publishedRequest) =>
            {
                publishedRequests++;
                publishedDetails = "published_id=" + publishedId
                    + ";download_id=" + publishedRequest.DownloadId
                    + ";kind=" + publishedRequest.Enumeration.Kind
                    + ";eager_blocked=" + publishedRequest.AutoEagerStartBlocked
                    + ";reason=" + publishedRequest.Enumeration.Reason;
                // Measured INSIDE RunFileInfoResult, before AddDownloadAsync:
                // any row present here is the dialog's provisional EAGER row.
                rowsAtPublish = _manager.Rows.Count;
                rowStatesAtPublish = string.Join("|", _manager.Rows.Select(r =>
                    r.StreamType + ":" + r.State + ":" + r.FileNameText));
            };
            VariantPickerHost.VariantSelectionRequested += publishObserver;
            lines.Add("FILEINFO_PUBLISHER_SOURCE_ANCHOR=MainWindow.xaml.cs:3878-3894 RunFileInfoResult -> VariantSelectionRequested.Invoke(result.Url,request) BEFORE AddDownloadAsync; :3618-3636 EagerStartHook returns null for .mpd/.m3u8 when picker enabled; :3882-3906 pickerPending -> Deferred=!startNow||pickerPending; DownloadManager.cs:121-123/146 VariantHoldReleaseHook, :4028-4039 ReleaseVariantHoldRow clears IsHeld/IsDeferred + Resume; VariantPickerHost.cs:45/62 release on default/selection");

            // Use the SHIPPED File Info dialog construction path (OpenFileInfoDialog)
            // rather than the AutoSmokeInfoDialog shortcut: only this path assigns
            // the fixed EagerStartHook. Enable the existing eager setting (test-mode
            // only, disposable profile) so the hook is actually exercised.
            _settings.StartImmediatelyWhileInfo = true;
            OpenFileInfoDialog(url, dir, null, smokeAutoStart: true);
            DownloadRow? row = null;
            var waited = 0;
            while (waited < 600)
            {
                await Task.Delay(100);
                waited++;
                row = _manager.Rows.FirstOrDefault(r => string.Equals(r.Url, url, StringComparison.OrdinalIgnoreCase))
                      ?? _manager.Rows.FirstOrDefault(r => r.StreamType == "dash" || r.StreamType == "hls");
                if (row is not null) break;
            }
            VariantPickerHost.VariantSelectionRequested -= publishObserver;
            lines.Add("WAIT_TICKS=" + waited.ToString(CultureInfo.InvariantCulture));
            lines.Add("ROW_COUNT=" + _manager.Rows.Count.ToString(CultureInfo.InvariantCulture));
            lines.Add("FILEINFO_PUBLISHED_REQUEST_COUNT=" + publishedRequests.ToString(CultureInfo.InvariantCulture));
            lines.Add("FILEINFO_PUBLISHED_REQUEST_DETAILS=" + publishedDetails);
            lines.Add("EAGER_ROW_COUNT_AT_PUBLISH=" + rowsAtPublish.ToString(CultureInfo.InvariantCulture));
            lines.Add("EAGER_ROW_STATES_AT_PUBLISH=" + rowStatesAtPublish);
            lines.Add("EAGER_ROW_SUPPRESSED_AT_PUBLISH=" +
                (rowsAtPublish == 0).ToString(CultureInfo.InvariantCulture));
            if (row is null)
            {
                lines.Add("ERR=no-stream-row");
                SmokeWrite(report, lines);
                return;
            }
            lines.Add("ROW_ID=" + row.FileNameText);
            lines.Add("ROW_URL=" + row.Url);
            lines.Add("ROW_STREAM_TYPE=" + row.StreamType);
            lines.Add("ROW_STATE_BEFORE_PICKER=" + row.State);
            lines.Add("ROW_IS_HELD_BEFORE=" + row.IsHeld.ToString(CultureInfo.InvariantCulture));
            lines.Add("ROW_IS_DEFERRED_BEFORE=" + row.IsDeferred.ToString(CultureInfo.InvariantCulture));
            lines.Add("CONFIRMED_ROW_HELD_BEFORE_SELECTION=" +
                (row.IsHeld && row.State == DownloadState.Paused).ToString(CultureInfo.InvariantCulture));

            // ---- SHIPPED picker host: request, then user-affordance selection ----
            var activeEnum = kind.Equals("hls", StringComparison.OrdinalIgnoreCase) ? hlsEnum : dashEnum;
            var emissionsBefore = picker.Service.JournalEmissionCount;
            var requestsBefore = picker.Service.RequestCount;
            var request = picker.OnDownloadStart(row.FileNameText, activeEnum);
            lines.Add("PICKER_REQUESTED=" + (request is not null).ToString(CultureInfo.InvariantCulture));
            lines.Add("REQUEST_COUNT_DELTA=" + (picker.Service.RequestCount - requestsBefore).ToString(CultureInfo.InvariantCulture));
            lines.Add("EAGER_START_BLOCKED_FLAG=" + (request?.AutoEagerStartBlocked.ToString(CultureInfo.InvariantCulture) ?? "none"));
            lines.Add("ROW_STATE_AFTER_SHOW=" + row.State);
            // Honest measurement: the real row state tells whether eager start
            // was actually suppressed. Do not claim suppression the app lacks.
            lines.Add("EAGER_START_SUPPRESSED=" +
                (row.State != DownloadState.Running && row.State != DownloadState.Probing).ToString(CultureInfo.InvariantCulture));
            // Showing the picker must not select anything automatically.
            lines.Add("SELECTION_BEFORE_RECORD=" + (picker.Service.SelectionFor(row.FileNameText)?.Source ?? "none"));

            var selection = picker.RecordSelection(row.FileNameText, audioId,
                string.IsNullOrEmpty(textId) ? null : textId, "picker");
            lines.Add("SELECTION_SOURCE=" + selection.Source);
            lines.Add("SELECTION_AUDIO_ID=" + (selection.AudioId ?? ""));
            lines.Add("SELECTION_TEXT_ID=" + (selection.TextId ?? ""));
            lines.Add("SELECTION_COUNT=" + picker.Service.SelectionCount.ToString(CultureInfo.InvariantCulture));
            lines.Add("JOURNAL_EMISSION_DELTA=" + (picker.Service.JournalEmissionCount - emissionsBefore).ToString(CultureInfo.InvariantCulture));

            // Hold release: the selection/default must clear IsHeld/IsDeferred
            // and start the previously deferred row through the shipped
            // VariantHoldReleaseHook -> ReleaseVariantHoldRow -> Resume path.
            var releaseTicks = 0;
            var fresh = _manager.Rows.FirstOrDefault(r => string.Equals(r.FileNameText, row.FileNameText, StringComparison.Ordinal)) ?? row;
            while (fresh.State is DownloadState.Paused or DownloadState.Queued && releaseTicks < 100)
            {
                await Task.Delay(100);
                releaseTicks++;
                fresh = _manager.Rows.FirstOrDefault(r => string.Equals(r.FileNameText, row.FileNameText, StringComparison.Ordinal)) ?? row;
            }
            lines.Add("RELEASE_WAIT_TICKS=" + releaseTicks.ToString(CultureInfo.InvariantCulture));
            lines.Add("ROW_STATE_AFTER_RELEASE=" + fresh.State);
            lines.Add("ROW_IS_HELD_AFTER_RELEASE=" + fresh.IsHeld.ToString(CultureInfo.InvariantCulture));
            lines.Add("ROW_IS_DEFERRED_AFTER_RELEASE=" + fresh.IsDeferred.ToString(CultureInfo.InvariantCulture));
            lines.Add("HOLD_RELEASED=" +
                (!fresh.IsHeld && !fresh.IsDeferred && fresh.State != DownloadState.Paused).ToString(CultureInfo.InvariantCulture));
            lines.Add("ROW_STARTED_AFTER_RELEASE=" +
                (fresh.State is DownloadState.Running or DownloadState.Probing or DownloadState.Completed)
                    .ToString(CultureInfo.InvariantCulture));

            // Readback of the persisted Dash*Id fields written by the shipped
            // SelectionPublished -> ApplyVariantSelection -> ApplyVariantSelectionToRow hook.
            lines.Add("ROW_DASH_AUDIO_ID_READBACK=" + (fresh.DashAudioId ?? ""));
            lines.Add("ROW_DASH_TEXT_ID_READBACK=" + (fresh.DashTextId ?? ""));

            var downloadsJson = Path.Combine(ProfileRoot.Root, "downloads.json");
            lines.Add("DOWNLOADS_JSON=" + downloadsJson);
            lines.Add("DOWNLOADS_JSON_EXISTS=" + File.Exists(downloadsJson).ToString(CultureInfo.InvariantCulture));
            if (File.Exists(downloadsJson))
            {
                var djson = File.ReadAllText(downloadsJson);
                lines.Add("PERSISTED_AUDIO_ID_FIELD_PRESENT=" + djson.Contains("\"DashAudioId\"", StringComparison.Ordinal).ToString(CultureInfo.InvariantCulture));
                lines.Add("PERSISTED_TEXT_ID_FIELD_PRESENT=" + djson.Contains("\"DashTextId\"", StringComparison.Ordinal).ToString(CultureInfo.InvariantCulture));
                lines.Add("PERSISTED_HELD_FIELD_PRESENT=" + djson.Contains("\"Held\"", StringComparison.Ordinal).ToString(CultureInfo.InvariantCulture));
                lines.Add("PERSISTED_DEFERRED_FIELD_PRESENT=" + djson.Contains("\"IsDeferred\"", StringComparison.Ordinal).ToString(CultureInfo.InvariantCulture));
            }
            var audit = Path.Combine(ProfileRoot.Root, "store-audit.log");
            if (File.Exists(audit))
            {
                var pickerAudit = File.ReadAllLines(audit)
                    .Where(l => l.Contains("picker:", StringComparison.OrdinalIgnoreCase)).ToArray();
                lines.Add("PICKER_AUDIT_LINES=" + string.Join(" ; ", pickerAudit));
                lines.Add("HOLD_RELEASE_AUDIT_LINES=" + string.Join(" ; ", pickerAudit
                    .Where(l => l.Contains("hold released", StringComparison.OrdinalIgnoreCase))));
            }

            // ---- DP-11: existing audio-only path, API-level equivalence ----
            // No new muxer/probe: this calls the SHIPPED DashDownloader.PrepareAsync
            // with audioOnly=true and a real track id from the real manifest.
            try
            {
                var plan = await DashDownloader.PrepareAsync(http, new Uri(dashUrl),
                    audioId: dashAudioId, audioOnly: true, probeBudget: TimeSpan.FromSeconds(12));
                lines.Add("AUDIO_ONLY_PLAN_INPUT_ID=" + dashAudioId);
                lines.Add("AUDIO_ONLY_PLAN_IS_AUDIO_ONLY=" + plan.IsAudioOnly.ToString(CultureInfo.InvariantCulture));
                lines.Add("AUDIO_ONLY_PLAN_AUDIO_ID=" + (plan.Audio?.Id ?? ""));
                lines.Add("AUDIO_ONLY_PLAN_ID_MATCHES=" + string.Equals(plan.Audio?.Id, dashAudioId, StringComparison.Ordinal).ToString(CultureInfo.InvariantCulture));
                lines.Add("AUDIO_ONLY_PLAN_TOTAL_BYTES=" + plan.TotalBytes.ToString(CultureInfo.InvariantCulture));
                lines.Add("AUDIO_ONLY_PLAN_QUALITY=" + (plan.Quality ?? ""));
            }
            catch (Exception ex)
            {
                lines.Add("ERR=audio-only-plan:" + ex.GetType().Name + ":" + ex.Message);
            }
            lines.Add("AUDIO_EXTRACTION_TOGGLE_WIRED=False");
            lines.Add("DONE=1");
        }
        catch (Exception ex)
        {
            lines.Add("ERR=" + ex.GetType().Name + ": " + ex.Message);
        }
        SmokeWrite(report, lines);
    }
}
