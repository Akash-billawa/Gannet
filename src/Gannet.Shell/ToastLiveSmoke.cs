using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using Gannet.Core.NativeToast;

namespace Gannet.Shell;

// TASK 0.99 (F29) — TEST-MODE-ONLY live toast for a REAL OS button click.
//
// Unlike AutoSmokeToastActions (which dispatches the button arguments
// in-process), this hook emits one real toast for a real row and leaves it in
// the Notification Center, with the app still running, so an external UI
// Automation click can exercise the actual WinRT Activated path. It writes the
// row id / payload path / tag so the click's effects can be verified from
// outside. Inert on normal launches (--test-mode + --smoke-toast-live-report).
public partial class MainWindow
{
    private static readonly JsonSerializerOptions ToastLiveJson = new() { WriteIndented = true };

    internal void AutoSmokeToastLive(string report, string action)
    {
        var r = new Dictionary<string, object?>();
        try
        {
            r["HOOK"] = "ToastLiveSmoke/AutoSmokeToastLive";
            r["TEST_MODE_ENABLED"] = Gannet.Core.Engine.ProfileRoot.TestModeEnabled;
            r["PROFILE_ROOT"] = Gannet.Core.Engine.ProfileRoot.Root;
            var host = _liveSettings?.NativeToast;
            if (host is null)
            {
                r["ERR"] = "native-toast-host-not-wired";
                r["RESULT"] = "fail";
                WriteToastLiveReport(report, r);
                return;
            }

            var normalized = NativeToastFacts.IsKnownAction(action)
                ? action.ToLowerInvariant()
                : NativeToastFacts.ActionFocus;
            var dir = Path.Combine(Gannet.Core.Engine.ProfileRoot.Root, "toast-live");
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, "activation-probe.log");
            WinRtToastService.ActivationProbe = s =>
            {
                try { File.AppendAllText(probe, DateTimeOffset.UtcNow.ToString("O") + " " + s + Environment.NewLine); }
                catch { }
            };
            r["PROBE"] = probe;
            var payload = Path.Combine(dir, "toast-" + normalized + "-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(payload, "Gannet toast button verification for " + normalized);

            var row = new DownloadRow
            {
                Url = "http://smoke.invalid/toast-" + normalized,
                TargetPath = payload
            };
            _manager.Rows.Add(row);

            var on = host.Config with
            {
                EnableNativeWindowsToasts = true,
                TestGroup = "Gannet-TASK-0.99-LIVE"
            };
            r["TRY_SAVE_ON"] = host.TrySave(on);
            var nonce = Guid.NewGuid().ToString("N")[..6];
            var title = "Gannet toast test " + nonce + ": " + normalized;
            var request = new NativeToastRequest(
                "live-" + Guid.NewGuid().ToString("N"),
                title,
                "Click \"" + ButtonLabel(normalized) + "\" on this notification.",
                row.CycleId,
                DateTimeOffset.UtcNow);

            r["ACTION"] = normalized;
            r["DOWNLOAD_ID"] = row.CycleId;
            r["TARGET"] = payload;
            r["AUMID"] = NativeToastFacts.Aumid;
            r["GROUP"] = NativeToastFacts.BuildGroup(host.Config);
            r["TITLE"] = title;
            r["TAG"] = NativeToastFacts.BuildTag(request);
            r["EMIT_RESULT"] = host.EmitForCompletion(request);
            // One bounded settle so the OS has ingested the toast before the
            // report is consumed. Not a polling loop.
            Thread.Sleep(1500);
            var tags = host.ReadbackTags();
            r["READBACK_TAG_COUNT"] = tags.Count;
            r["READBACK_HAS_TAG"] = tags.Contains(NativeToastFacts.BuildTag(request));
            r["STAGE"] = "emitted";
            r["RESULT"] = r["EMIT_RESULT"] is true ? "emitted" : "fail";
        }
        catch (Exception ex)
        {
            r["ERR"] = ex.GetType().Name + ": " + ex.Message;
            r["RESULT"] = "fail";
        }
        WriteToastLiveReport(report, r);
    }

    private static string ButtonLabel(string action) => action switch
    {
        NativeToastFacts.ActionOpenFile => "Open File",
        NativeToastFacts.ActionOpenFolder => "Open Folder",
        NativeToastFacts.ActionDelete => "Delete",
        _ => "Open in Gannet"
    };

    private static void WriteToastLiveReport(string report, Dictionary<string, object?> data)
    {
        try { File.WriteAllText(report, JsonSerializer.Serialize(data, ToastLiveJson)); } catch { }
    }
}
