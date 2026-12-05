using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Gannet.Core.DvrRecorder;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// TASK 0.93 (F15) — TEST-MODE-ONLY smoke trigger for REAL-ENGINE evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the REAL-ENGINE evidence package. Every member
// here is inert in a normal run: AutoSmokeDvr is called exclusively from
// App.OnStartup when BOTH --test-mode (isolated disposable profile, fail-closed
// validated) AND --smoke-dvr-report are present. Normal launches never execute
// any code in this file. No C1 registration, no Gate call, no new muxer/probe,
// no new download path; the recorder refreshes the manifest on a bounded
// interval while recording (AD-93-02/03).
//
// The recorder is the SHIPPED composition root: SettingsService ctor -> DvrHost
// -> DvrRecorderService -> journal, then the static UI edge
// DvrHost.DvrCaptureRequested -> MainWindow.OnDvrCaptureRequested -> the shipped
// AddDownloadAsync with the existing HLS stream state (StreamType "hls", .ts/.mp4
// target, Category/Description "DVR"). The stream URL is an INJECTED test-mode
// value (a real locally-served live HLS playlist or dynamic MPD); the live
// probe, host counters, the rolling session, the shipped journal rows and the
// file-state readback are all real.
//
// REAL-ENGINE v1 extension (TEST-MODE-ONLY): the shipped hook already proved
// the static-edge wiring and the user_stop journal, but could not read back the
// real produced bytes or exercise snapshot_exhaustion. This revision adds (a)
// --smoke-dvr-stop-reason (App.xaml.cs dispatch only), (b) a bounded, read-only
// wait for the already-running row to reach a terminal state and a byte-level
// readback of the produced file, and (c) verbatim journal evidence_json capture
// so the endlist_signal=false / stream_end_signal=false fields are MEASURED,
// not asserted. No production behaviour path is changed: the row is added and
// run by the shipped AddDownloadAsync/RunRowAsync/HlsDownloader/DashMuxer path,
// and all new work here is inert unless the two test-mode gates above are met.
// The bounded wait is observation by the test harness only — it is NOT a
// refresh/re-fetch loop in the product (no playlist is ever re-requested here).
public partial class MainWindow
{
    internal async void AutoSmokeDvr(string report, string url, string variantId, string stopId, string stopReason)
    {
        var r = new Dictionary<string, object?>();
        try
        {
            r["HOOK"] = "DvrSmoke/AutoSmokeDvr";
            r["HOOK_REVISION"] = "TASK-0.93/REAL-ENGINE-v1 (test-mode-only: stop-reason + file/journal readback)";
            r["PROFILE_ROOT"] = ProfileRoot.Root;
            r["TEST_MODE_ENABLED"] = ProfileRoot.TestModeEnabled;
            r["INJECTED_SOURCE"] =
                "test-mode injected live URL via --smoke-dvr-url (real locally-served HLS or dynamic-DASH fixture); " +
                "one read-only manifest fetch, host/session/journal/file readback are real — no new muxer, probe or " +
                "download path beyond the shipped segment paths";
            r["URL"] = url;
            r["VARIANT_ARG"] = variantId;
            r["STOP_ID_ARG"] = stopId;
            r["STOP_REASON_ARG"] = stopReason;
            var normalizedStop = string.Equals(stopReason, DvrFacts.StopSnapshotExhausted, StringComparison.OrdinalIgnoreCase)
                ? DvrFacts.StopSnapshotExhausted : DvrFacts.StopUser;
            r["NORMALIZED_STOP_REASON"] = normalizedStop;

            var dvr = _liveSettings?.Dvr;
            if (dvr is null)
            {
                r["ERR"] = "dvr-host-not-wired";
                WriteDvrReport(report, r);
                return;
            }
            r["HOST_WIRED"] = true;
            r["MASTER_ENABLED"] = dvr.Config.MasterEnabled;
            r["CONFIG_VALID"] = dvr.Config.IsValid;
            r["STORE_EXISTS"] = dvr.Store.Exists;
            r["HONEST_LIMITS_VERBATIM"] = DvrFacts.HonestLimitsDisclosure;

            var journalService = _liveSettings?.Journal;
            var startedBefore = journalService?.Query(kind: "dvr.recording_started").Count ?? 0;
            r["STARTED_JOURNAL_BEFORE"] = startedBefore;

            // ---- ONE read-only fetch of the real locally-served manifest ----
            var isDash = DvrLiveProbe.IsDashUrl(url);
            string playlist = "";
            string fetchError = "";
            string playlistSha = "";
            if (DvrLiveProbe.IsHlsUrl(url) || isDash)
            {
                try
                {
                    using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
                    var bytes = await http.GetByteArrayAsync(url);
                    playlistSha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                    playlist = Encoding.UTF8.GetString(bytes);
                }
                catch (Exception ex)
                {
                    fetchError = ex.GetType().Name + ": " + ex.Message;
                }
            }
            var live = isDash
                ? DvrLiveProbe.IsLiveDash(playlist)
                : DvrLiveProbe.IsLiveSnapshot(playlist);
            r["MANIFEST_KIND"] = isDash ? "dash" : "hls";
            r["PLAYLIST_FETCHED"] = playlist.Length > 0;
            r["PLAYLIST_FETCH_ERROR"] = fetchError;
            r["PLAYLIST_TEXT_SHA256"] = playlistSha;
            r["PLAYLIST_SEGMENT_COUNT"] = playlist.Split('\n')
                .Count(l => l.TrimStart().StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase));
            r["PLAYLIST_MEDIA_SEQUENCE"] = PlaylistValue(playlist, "#EXT-X-MEDIA-SEQUENCE:");
            r["HAS_ENDLIST"] = playlist.Contains("#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase);
            r["MPD_DYNAMIC"] = isDash && live;
            r["DASH_TIMELINE_ENTRIES"] = isDash
                ? System.Text.RegularExpressions.Regex.Matches(playlist, "<S ").Count
                : 0;
            r["LIVE_SNAPSHOT"] = live;
            r["CLASSIFY_FROM_SERVICE"] = dvr.Service.Classify(url, live);
            r["ROLLING_CONFIG"] = dvr.Config.RollingEnabled;
            r["REFRESH_INTERVAL_SECONDS"] = dvr.Config.RollingRefreshSeconds;
            r["MAX_RECORDING_MINUTES"] = dvr.Config.MaxRecordingMinutes;
            // The rolling recorder refreshes the media playlist on a bounded
            // interval while recording; it is not an engine polling loop.
            r["REFRESH_LOOP"] = dvr.Config.RollingEnabled;
            r["PRODUCTION_POLLING_LOOP"] = false;

            // ---- Shipped host: one-shot user intent (no automatic capture) ----
            var startBefore = dvr.Service.StartCount;
            var request = dvr.StartCapture(url, variantId, "smoke-dvr-hook", live);
            r["REQUEST_PUBLISHED"] = request is not null;
            r["START_COUNT_DELTA"] = dvr.Service.StartCount - startBefore;
            var startedAfter = journalService?.Query(kind: "dvr.recording_started").Count ?? 0;
            r["STARTED_JOURNAL_AFTER"] = startedAfter;
            r["AUTO_CAPTURE_ABSENT"] = startedBefore == 0 && startedAfter == 1
                                       && dvr.Service.StartCount - startBefore == 1;
            if (request is null)
            {
                // Honest negative: master off / config invalid / DASH / non-live
                // HLS means no request and no download — by design.
                r["ERR"] = "capture-refused";
                r["CLASSIFY_AT_REFUSAL"] = dvr.Service.Classify(url, false);
                WriteDvrReport(report, r);
                return;
            }
            r["DOWNLOAD_ID"] = request.DownloadId;
            r["LAST_REQUEST_SOURCE"] = request.Source;
            r["REQUEST_VARIANT_ID"] = request.VariantId;

            // ---- Drive the shipped static edge -> rolling session or the
            // shipped AddDownloadAsync (non-rolling config). ----
            DvrHost.DvrCaptureRequested?.Invoke(request);
            r["REQUEST_ROLLING"] = request.Rolling;

            if (request.Rolling && dvr.IsRecording)
            {
                // TASK 0.93 ROLLING: append new segments until Stop & Save.
                r["MODE"] = "rolling";
                var firstBytesWait = 0;
                while (dvr.RecordedBytes == 0 && firstBytesWait < 200)
                {
                    await Task.Delay(100);
                    firstBytesWait++;
                }
                r["ROLLING_FIRST_BYTES_WAIT_TICKS"] = firstBytesWait;
                var bytesFirst = dvr.RecordedBytes;
                r["ROLLING_TARGET"] = dvr.RecordingTarget ?? "";
                // Bounded observation of the refresh loop: wait (at most 15 s)
                // for a new live segment to be appended.
                var growthWait = 0;
                var bytesMid = bytesFirst;
                while (growthWait < 150 && dvr.RecordedBytes <= bytesFirst)
                {
                    await Task.Delay(100);
                    growthWait++;
                    bytesMid = dvr.RecordedBytes;
                }
                r["ROLLING_GROWTH_WAIT_TICKS"] = growthWait;
                r["ROLLING_BYTES_FIRST"] = bytesFirst;
                r["ROLLING_BYTES_MID"] = bytesMid;
                r["ROLLING_GREW_WITH_REFRESH"] = bytesMid > bytesFirst;
                var stopBeforeRolling = dvr.Service.StopCount;
                var stopped = await dvr.StopRollingAsync(request.DownloadId);
                var rolled = dvr.LastRollingResult;
                r["STOP_COUNT_DELTA"] = dvr.Service.StopCount - stopBeforeRolling;
                r["STOPPED_ID"] = request.DownloadId;
                r["RESULT_STATUS"] = stopped.Status;
                r["RESULT_STOP_REASON"] = stopped.StopReason;
                r["ROLLING_STOP_REASON"] = rolled?.StopReason ?? "";
                r["ROLLING_KIND"] = rolled?.Kind ?? "";
                r["ROLLING_NOTE"] = rolled?.Note ?? "";
                r["ROLLING_SEGMENT_COUNT"] = rolled?.SegmentCount ?? 0;
                r["ROLLING_FINAL_BYTES"] = rolled?.Bytes ?? 0;
                r["ROLLING_DURATION_SECONDS"] = rolled?.Duration.TotalSeconds ?? 0;
                foreach (var kv in FileFacts(dvr.RecordingTarget ?? "")) r["ROLLED_" + kv.Key] = kv.Value;
                r["ROLLED_BYTES_AT_LEAST_FIRST"] = (rolled?.Bytes ?? 0) >= bytesFirst;
                var rollingJournal = new Dictionary<string, object?>();
                if (journalService is not null)
                    foreach (var journalKind in DvrFacts.JournalKinds)
                        rollingJournal[journalKind] = journalService.Query(kind: journalKind).Count;
                r["JOURNAL_ROWS"] = rollingJournal;
                var stopEvidence = journalService?.Query(kind: "dvr.recording_stopped")
                    .Select(e => e.evidence_json).ToList() ?? new List<string>();
                r["STOP_JOURNAL_EVIDENCE"] = stopEvidence;
                if (stopEvidence.Count > 0)
                {
                    r["EVIDENCE_STOP_REASON"] = JsonString(stopEvidence[^1], "stop_reason");
                    r["EVIDENCE_ENDLIST_SIGNAL"] = JsonBool(stopEvidence[^1], "endlist_signal");
                    r["EVIDENCE_ROLLING"] = JsonBool(stopEvidence[^1], "rolling");
                }
                r["DONE"] = 1;
                WriteDvrReport(report, r);
                return;
            }

            // Wait for the real HLS row produced by the shipped add path.
            DownloadRow? row = null;
            var waited = 0;
            while (waited < 600)
            {
                await Task.Delay(100);
                waited++;
                row = _manager.Rows.FirstOrDefault(x =>
                        string.Equals(x.Url, request.Url, StringComparison.OrdinalIgnoreCase))
                    ?? _manager.Rows.FirstOrDefault(x =>
                        x.FileNameText.StartsWith("dvr-", StringComparison.OrdinalIgnoreCase));
                if (row is not null) break;
            }
            r["WAIT_TICKS"] = waited;
            r["ROW_FOUND"] = row is not null;
            if (row is not null)
            {
                // ---- Measured readback of the shipped HLS stream state ----
                r["ROW_ID"] = row.FileNameText;
                r["ROW_URL"] = row.Url;
                r["ROW_STATE"] = row.State.ToString();
                r["ROW_STREAM_TYPE"] = row.StreamType;
                r["ROW_CATEGORY"] = row.Category;
                r["ROW_DASH_VIDEO_ID"] = row.DashVideoId;
                r["ROW_TARGET_PATH"] = row.TargetPath;
                r["TARGET_EXTENSION_READBACK"] = Path.GetExtension(row.TargetPath);
                r["TARGET_EXTENSION_OK"] = string.Equals(Path.GetExtension(row.TargetPath), ".ts",
                        StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetExtension(row.TargetPath), ".mp4", StringComparison.OrdinalIgnoreCase);
                r["STREAM_TYPE_HLS_CONFIRMED"] =
                    string.Equals(row.StreamType, "hls", StringComparison.OrdinalIgnoreCase);
            }

            // ---- Change-only stop. user_stop is a genuine mid-capture user
            // action; snapshot_exhausted is recorded only AFTER the finite
            // one-shot segment list has actually been consumed. Neither
            // fabricates an ENDLIST or a stream-end signal. ----
            var stopBefore = dvr.Service.StopCount;
            var targetId = string.IsNullOrWhiteSpace(stopId) ? request.DownloadId : stopId;
            if (normalizedStop == DvrFacts.StopUser)
            {
                RecordStop(r, dvr, journalService, targetId, DvrFacts.StopUser, stopBefore);
            }

            // ---- Bounded, read-only observation of the already-running row.
            // This does NOT re-fetch the playlist and is NOT a product loop. ----
            if (row is not null)
            {
                var finalWaited = 0;
                while (finalWaited < 900)
                {
                    await Task.Delay(100);
                    finalWaited++;
                    var current = _manager.Rows.FirstOrDefault(x => ReferenceEquals(x, row))
                                  ?? _manager.Rows.FirstOrDefault(x =>
                                      string.Equals(x.FileNameText, row.FileNameText, StringComparison.Ordinal));
                    if (current is not null && (current.State == DownloadState.Completed
                        || current.State == DownloadState.Error || current.State == DownloadState.Cancelled))
                    {
                        row = current;
                        break;
                    }
                }
                r["FINAL_WAIT_TICKS"] = finalWaited;
                r["ROW_FINAL_STATE"] = row.State.ToString();
                r["ROW_FINAL_TARGET_PATH"] = row.TargetPath;
                r["ROW_FINAL_EXTENSION"] = Path.GetExtension(row.TargetPath);
                r["ROW_FINAL_ERROR"] = row.ErrorMessage ?? "";
                foreach (var kv in FileFacts(row.TargetPath)) r["PRODUCED_" + kv.Key] = kv.Value;
            }

            if (normalizedStop == DvrFacts.StopSnapshotExhausted)
            {
                RecordStop(r, dvr, journalService, targetId, DvrFacts.StopSnapshotExhausted, stopBefore);
            }

            // ---- Shipped journal rows for every DVR kind. ----
            var journal = new Dictionary<string, object?>();
            if (journalService is not null)
            {
                foreach (var journalKind in DvrFacts.JournalKinds)
                    journal[journalKind] = journalService.Query(kind: journalKind).Count;
            }
            r["JOURNAL_ROWS"] = journal;
            r["JOURNAL_EMISSION_COUNT"] = dvr.Service.JournalEmissionCount;

            // Verbatim evidence_json of the emitted stop/exhaustion row — the
            // endlist/stream-end fields are read from the DB, never assumed.
            var stopKind = normalizedStop == DvrFacts.StopSnapshotExhausted
                ? "dvr.snapshot_exhausted" : "dvr.recording_stopped";
            var evidences = journalService is null
                ? new List<string>()
                : journalService.Query(kind: stopKind).Select(e => e.evidence_json).ToList();
            r["STOP_JOURNAL_KIND"] = stopKind;
            r["STOP_JOURNAL_EVIDENCE"] = evidences;
            if (evidences.Count > 0)
            {
                r["EVIDENCE_STOP_REASON"] = JsonString(evidences[^1], "stop_reason");
                r["EVIDENCE_ENDLIST_SIGNAL"] = JsonBool(evidences[^1], "endlist_signal");
                r["EVIDENCE_STREAM_END_SIGNAL"] = JsonBool(evidences[^1], "stream_end_signal");
                r["EVIDENCE_ONE_SHOT"] = JsonBool(evidences[^1], "one_shot");
            }
            r["NO_FABRICATED_ENDLIST_OR_STREAM_END"] =
                JsonBoolLast(evidences, "endlist_signal") == false
                && JsonBoolLast(evidences, "stream_end_signal") == false;

            r["DONE"] = 1;
        }
        catch (Exception ex)
        {
            r["ERR"] = ex.GetType().Name + ": " + ex.Message;
        }
        WriteDvrReport(report, r);
    }

    private static void RecordStop(Dictionary<string, object?> r, DvrHost dvr,
        Gannet.Core.Journal.TorrentJournal? journalService, string id, string reason, int stopBefore)
    {
        var result = dvr.StopCapture(id, reason);
        r["STOPPED_ID"] = id;
        r["STOP_COUNT_DELTA"] = dvr.Service.StopCount - stopBefore;
        r["RESULT_STATUS"] = result.Status;
        r["RESULT_STOP_REASON"] = result.StopReason;
        r["LAST_RESULT_STOP_REASON"] = dvr.Service.LastResult?.StopReason ?? "";
        r["STOP_REASON_JOURNAL_ROWS"] = journalService?.Query(
            kind: reason == DvrFacts.StopSnapshotExhausted ? "dvr.snapshot_exhausted" : "dvr.recording_stopped").Count ?? 0;
    }

    private static Dictionary<string, object?> FileFacts(string path)
    {
        var d = new Dictionary<string, object?>();
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            d["EXISTS"] = false;
            d["SIZE"] = 0L;
            return d;
        }
        try
        {
            var bytes = File.ReadAllBytes(path);
            d["EXISTS"] = true;
            d["SIZE"] = (long)bytes.Length;
            d["SHA256"] = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
            d["FIRST16_HEX"] = bytes.Length >= 16
                ? Convert.ToHexString(bytes.AsSpan(0, 16)).ToLowerInvariant() : Convert.ToHexString(bytes).ToLowerInvariant();
            d["IS_MP4_FTYP"] = bytes.Length >= 8 && bytes[4] == (byte)'f' && bytes[5] == (byte)'t'
                               && bytes[6] == (byte)'y' && bytes[7] == (byte)'p';
            d["IS_TS_SYNC"] = bytes.Length >= 377 && bytes[0] == 0x47 && bytes[188] == 0x47 && bytes[376] == 0x47;
            d["TS_SYNC_FIRST_BYTE"] = bytes.Length > 0 && bytes[0] == 0x47;
        }
        catch (Exception ex)
        {
            d["EXISTS"] = true;
            d["READ_ERROR"] = ex.GetType().Name + ": " + ex.Message;
        }
        return d;
    }

    private static string PlaylistValue(string playlist, string tag)
    {
        foreach (var line in playlist.Split('\n'))
        {
            var t = line.Trim();
            if (t.StartsWith(tag, StringComparison.OrdinalIgnoreCase))
                return t.Substring(tag.Length).Trim();
        }
        return "";
    }

    private static string? JsonString(string json, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty(name, out var v) ? v.ToString() : null;
        }
        catch { return null; }
    }

    private static bool? JsonBool(string json, string name)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty(name, out var v)) return null;
            return v.ValueKind == JsonValueKind.True ? true
                 : v.ValueKind == JsonValueKind.False ? false : (bool?)null;
        }
        catch { return null; }
    }

    private static bool? JsonBoolLast(List<string> evidences, string name)
        => evidences.Count > 0 ? JsonBool(evidences[^1], name) : null;

    private static void WriteDvrReport(string report, Dictionary<string, object?> data)
    {
        try
        {
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(report, json);
        }
        catch { }
    }
}
