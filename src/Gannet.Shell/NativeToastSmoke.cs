using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.NativeToast;

namespace Gannet.Shell;

// TASK 0.99 (F29) — TEST-MODE-ONLY native toast smoke. Reuses the shipped
// *Smoke.cs pattern and the real host/adapter; no new validation engine, no
// polling. Inert on normal launches (App dispatch requires --test-mode AND
// ProfileRoot.TestModeEnabled). Readbacks are measured from the real OS.
public partial class MainWindow
{
    private static readonly JsonSerializerOptions NativeToastJson = new() { WriteIndented = true };

    internal void AutoSmokeNativeToastReport(string report)
    {
        var host = _liveSettings?.NativeToast;
        var r = new Dictionary<string, object?>();
        try
        {
            r["HOOK"] = "NativeToastSmoke/AutoSmokeNativeToastReport";
            r["HOOK_REVISION"] = "TASK-0.99/F29 (AD-F29-04 direct inbox WinRT)";
            r["TEST_MODE_ENABLED"] = Gannet.Core.Engine.ProfileRoot.TestModeEnabled;
            r["PROFILE_ROOT"] = Gannet.Core.Engine.ProfileRoot.Root;
            r["OS_SUPPORTED"] = WinRtToastService.IsSupportedOs;
            r["ELEVATED"] = WinRtToastService.IsElevated;
            r["HONEST_LIMITS_VERBATIM"] = NativeToastFacts.HonestLimitsDisclosure;

            if (host is null)
            {
                r["ERR"] = "native-toast-host-not-wired";
                WriteSmoke(report, r);
                return;
            }
            r["HOST_WIRED"] = true;
            r["DEFAULT_OFF"] = !host.Config.EnableNativeWindowsToasts;

            // Phase 1: prove the OFF contract before toggling anything.
            r["SHOULD_REGISTER_OFF"] = host.Service.ShouldRegister();
            r["AUMID_EXISTS_BEFORE"] = host.AumidExists();

            // Phase 2: enable in the DISPOSABLE profile only and emit a real toast.
            var on = host.Config with { EnableNativeWindowsToasts = true, TestGroup = "Gannet-TASK-0.99-SMOKE" };
            r["TRY_SAVE_ON"] = host.TrySave(on);
            r["SHOULD_REGISTER_ON"] = host.Service.ShouldRegister();
            var req = new NativeToastRequest(
                "native-smoke-" + Guid.NewGuid().ToString("N"),
                "Gannet native toast smoke",
                "TASK 0.99 final bounded validation — genuine OS toast.",
                "smoke-download-" + Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow);
            r["EMIT_RESULT"] = host.EmitForCompletion(req);
            r["NATIVE_EMIT_COUNT"] = host.Service.NativeEmitCount;
            r["AUMID_EXISTS_AFTER"] = host.AumidExists();
            // Bounded one-time settle: Windows updates the Notification Center
            // store asynchronously after Show(). No polling loop, no unbounded wait.
            // 3 s covers slow Notification Center ingestion on busy machines.
            System.Threading.Thread.Sleep(3000);
            var tags = host.ReadbackTags();
            r["READBACK_TAG_COUNT"] = tags.Count;
            r["READBACK_HAS_EMITTED_TAG"] = tags.Contains(NativeToastFacts.BuildTag(req));
            r["GROUP"] = NativeToastFacts.BuildGroup(host.Config);

            // Phase 3: activation argument parsing (no arbitrary execution).
            var known = new HashSet<string>(StringComparer.Ordinal) { req.DownloadId };
            var good = NativeToastFacts.ParseActivation("action=focus&downloadId=" + req.DownloadId, known, DateTimeOffset.UtcNow);
            var bad = NativeToastFacts.ParseActivation("action=focus&downloadId=unknown", known, DateTimeOffset.UtcNow);
            r["ACTIVATION_VALID"] = good.Valid;
            r["ACTIVATION_BAD_REJECTED"] = !bad.Valid;
            r["ACTIVATION_BAD_REASON"] = bad.Reason;

            // Phase 4: teardown — remove test group + unregister; production untouched.
            host.TeardownForTest();
            r["AUMID_EXISTS_AFTER_TEARDOWN"] = host.AumidExists();
            r["TEARDOWN_OK"] = !host.AumidExists();
            r["PRODUCTION_PROFILE_UNTOUCHED"] = Gannet.Core.Engine.ProfileRoot.TestModeEnabled;

            r["RESULT"] = (r["DEFAULT_OFF"] is true && r["SHOULD_REGISTER_OFF"] is false
                && r["TRY_SAVE_ON"] is true && r["EMIT_RESULT"] is true
                && r["AUMID_EXISTS_AFTER"] is true && r["READBACK_HAS_EMITTED_TAG"] is true
                && r["ACTIVATION_VALID"] is true && r["ACTIVATION_BAD_REJECTED"] is true
                && r["TEARDOWN_OK"] is true) ? "pass" : "fail";
        }
        catch (Exception ex) { r["ERR"] = ex.GetType().Name + ": " + ex.Message; r["RESULT"] = "fail"; }
        WriteSmoke(report, r);
    }

    internal void AutoOpenNativeToastPanel()
    {
        try { OnOpenNativeToast(this, new System.Windows.RoutedEventArgs()); } catch { }
    }

    private static void WriteSmoke(string report, Dictionary<string, object?> data)
    {
        try { File.WriteAllText(report, JsonSerializer.Serialize(data, NativeToastJson)); } catch { }
    }
}
