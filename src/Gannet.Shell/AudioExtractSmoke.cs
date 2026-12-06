using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Gannet.Core.AudioExtract;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// TASK 0.92 (F14) — TEST-MODE-ONLY smoke trigger for REAL-ENGINE evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the REAL-ENGINE evidence package. Every member
// here is inert in a normal run: AutoSmokeAudio is called exclusively from
// App.OnStartup when BOTH --test-mode (isolated disposable profile, fail-closed
// validated) AND --smoke-audio-report are present. Normal launches never
// execute any code in this file. No C1 registration, no Gate call, no new
// muxer/probe, no new download path, no polling engine loop, no DRM logic.
//
// The quick action is the SHIPPED composition root: SettingsService ctor ->
// AudioExtractHost -> AudioExtractService -> journal, then the static UI edge
// AudioExtractHost.AudioExtractRequested -> MainWindow.OnAudioExtractRequested
// -> the shipped AddDownloadAsync with the existing audio-only state
// (StreamType "music", DashVideoId "audio", Category "Music", target extension
// AudioFacts.ExtensionFor(format)). The stream URL is an INJECTED test-mode
// value (a real locally-served DASH/HLS fixture); the host counters, the real
// row, the shipped journal rows and the file-state readback are all real.
public partial class MainWindow
{
    internal async void AutoSmokeAudio(string report, string url, string format, string kind)
    {
        var r = new Dictionary<string, object?>();
        try
        {
            r["HOOK"] = "AudioExtractSmoke/AutoSmokeAudio";
            r["PROFILE_ROOT"] = ProfileRoot.Root;
            r["TEST_MODE_ENABLED"] = ProfileRoot.TestModeEnabled;
            r["INJECTED_SOURCE"] =
                "test-mode injected stream URL via --smoke-audio-url (real locally-served DASH/HLS fixture); " +
                "host/AddDownloadAsync/row/journal readback are real — no new muxer, probe or download path";
            r["URL"] = url;
            r["KIND"] = kind;
            r["FORMAT_ARG"] = format;

            var audio = _liveSettings?.AudioExtract;
            if (audio is null)
            {
                r["ERR"] = "audio-host-not-wired";
                WriteAudioReport(report, r);
                return;
            }
            r["HOST_WIRED"] = true;

            var fmt = format.Equals("mp3", StringComparison.OrdinalIgnoreCase)
                ? AudioFormat.MP3
                : AudioFormat.M4A;
            r["FORMAT"] = fmt.ToString();
            r["TARGET_EXTENSION"] = AudioFacts.ExtensionFor(fmt);
            r["FFMPEG_AVAILABLE"] = DashMuxer.CanExtractAudio();
            r["FORMAT_AVAILABLE"] = audio.Service.IsFormatAvailable(fmt);
            r["MASTER_ENABLED"] = audio.Config.MasterEnabled;
            r["CONFIG_VALID"] = audio.Config.IsValid;

            // ---- Shipped host: user-invoked intent + format attribution ----
            var invBefore = audio.Service.InvocationCount;
            var selBefore = audio.Service.SelectionCount;
            var request = audio.Invoke(url, fmt, "smoke-audio-hook");
            r["REQUEST_PUBLISHED"] = request is not null;
            if (request is null)
            {
                // Honest negative: master off / invalid config / format unavailable
                // means no request and no download — by design.
                r["ERR"] = "invoke-returned-null";
                r["INVOCATION_COUNT"] = audio.Service.InvocationCount;
                WriteAudioReport(report, r);
                return;
            }
            r["DOWNLOAD_ID"] = request.DownloadId;
            r["LAST_REQUEST_SOURCE"] = request.Source;

            var selection = audio.RecordSelection(request.DownloadId, request.Url, fmt, "smoke-audio-hook");
            r["SELECTION_STATUS"] = selection.Status;
            r["SELECTION_TARGET_EXTENSION"] = selection.TargetExtension;
            r["LAST_SELECTION_SOURCE"] = audio.Service.LastSelection?.Source ?? "";
            r["INVOCATION_COUNT"] = audio.Service.InvocationCount;
            r["SELECTION_COUNT"] = audio.Service.SelectionCount;
            r["INVOCATION_COUNT_DELTA"] = audio.Service.InvocationCount - invBefore;
            r["SELECTION_COUNT_DELTA"] = audio.Service.SelectionCount - selBefore;

            // ---- Drive the shipped static edge -> shipped AddDownloadAsync ----
            AudioExtractHost.AudioExtractRequested?.Invoke(request);

            // Wait for the real row produced by the shipped audio-only add path.
            DownloadRow? row = null;
            var waited = 0;
            while (waited < 600)
            {
                await Task.Delay(100);
                waited++;
                row = _manager.Rows.FirstOrDefault(x =>
                        string.Equals(x.Url, request.Url, StringComparison.OrdinalIgnoreCase))
                    ?? _manager.Rows.FirstOrDefault(x =>
                        x.FileNameText.StartsWith("audio-extract-", StringComparison.OrdinalIgnoreCase));
                if (row is not null) break;
            }
            r["WAIT_TICKS"] = waited;
            r["ROW_FOUND"] = row is not null;
            if (row is null)
            {
                r["ERR"] = "no-audio-row";
                WriteAudioReport(report, r);
                return;
            }

            // ---- Measured readback of the shipped audio-only state ----
            r["ROW_ID"] = row.FileNameText;
            r["ROW_URL"] = row.Url;
            r["ROW_STATE"] = row.State.ToString();
            r["ROW_STREAM_TYPE"] = row.StreamType;
            r["ROW_CATEGORY"] = row.Category;
            r["ROW_DASH_VIDEO_ID"] = row.DashVideoId;
            r["ROW_DASH_AUDIO_ID"] = row.DashAudioId;
            r["ROW_TARGET_PATH"] = row.TargetPath;
            r["TARGET_EXTENSION_READBACK"] = Path.GetExtension(row.TargetPath);
            r["TARGET_EXTENSION_MATCHES"] = string.Equals(
                Path.GetExtension(row.TargetPath), AudioFacts.ExtensionFor(fmt), StringComparison.OrdinalIgnoreCase);
            r["AUDIO_ONLY_STATE_CONFIRMED"] =
                string.Equals(row.DashVideoId, "audio", StringComparison.OrdinalIgnoreCase)
                && r["TARGET_EXTENSION_MATCHES"] is true;

            // Shipped journal rows for every audio kind.
            var journal = new Dictionary<string, object?>();
            var journalService = _liveSettings?.Journal;
            foreach (var journalKind in AudioFacts.JournalKinds)
                journal[journalKind] = journalService?.Query(kind: journalKind).Count ?? 0;
            r["JOURNAL_ROWS"] = journal;

            r["DONE"] = 1;
        }
        catch (Exception ex)
        {
            r["ERR"] = ex.GetType().Name + ": " + ex.Message;
        }
        WriteAudioReport(report, r);
    }

    private static void WriteAudioReport(string report, Dictionary<string, object?> data)
    {
        try
        {
            var json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(report, json);
        }
        catch { }
    }
}
