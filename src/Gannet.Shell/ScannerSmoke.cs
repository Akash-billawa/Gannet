using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Gannet.Core.Scanner;

namespace Gannet.Shell;

// TASK 0.90 (F24) — TEST-MODE-ONLY smoke trigger for REAL-ENGINE evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the REAL-ENGINE evidence package. Every member
// here is inert in a normal run: AutoSmokeScanner is called exclusively from
// App.OnStartup when BOTH --test-mode (isolated disposable profile, fail-closed)
// AND --smoke-scanner-report are present. Normal launches never execute any
// code in this file. No C1 registration, no Gate bypass, no new polling loop,
// no payload deletion. The scan is run by the SHIPPED composition root
// (SettingsService ctor -> ScannerHost -> ScannerService.Gate -> ScanRequested ->
// DownloadManager.ScannerHook -> real ProcessStartInfo.ArgumentList process;
// Gate-approved ActionPublished -> DownloadManager.ScannerFileHook -> real
// File.Move quarantine/restore), so every DP is a real-engine proof, not a
// harness-composed trace. The scanner COMMAND SOURCE is an INJECTED test-mode
// value (a controlled real process that exits 0 or 2 with real stdout); the
// process, exit code, Gate decision and file MOVE are all real.
public partial class MainWindow
{
    internal async void AutoSmokeScanner(
        string report,
        string url,
        string? dir,
        string scenario,
        string scannerExe,
        string quarantineDir)
    {
        var lines = new List<string>();
        try
        {
            lines.Add("HOOK=ScannerSmoke/AutoSmokeScanner");
            lines.Add("SCENARIO_ARG=" + scenario);

            var scanner = _liveSettings?.Scanner;
            if (scanner is null)
            {
                lines.Add("ERR=scanner-host-not-wired");
                SmokeWrite(report, lines);
                return;
            }
            lines.Add("HOST_WIRED=True");

            var reportDir = Path.GetDirectoryName(report) ?? Path.GetTempPath();
            var marker = Path.Combine(reportDir, "scanner-process.marker");
            var legacyMarker = Path.Combine(reportDir, "legacy-av.marker");
            var isClean = string.Equals(scenario, "clean", StringComparison.OrdinalIgnoreCase);
            var isInject = string.Equals(scenario, "inject", StringComparison.OrdinalIgnoreCase);
            var exitCode = isClean || isInject ? 0 : 2;
            var threat = isClean || isInject ? "" : "EICAR-Test-Signature";

            // INJECTED SOURCE (not a tier): a controlled real process launched by
            // the SHIPPED scanner hook with ProcessStartInfo.ArgumentList. It
            // writes a marker when it really starts and exits with a real code.
            string template = isInject
                ? scannerExe + " --scanner-exit 0 --scanner-marker " + marker + " & calc.exe {path}"
                : scannerExe + " --scanner-exit " + exitCode.ToString(CultureInfo.InvariantCulture)
                  + (isClean ? "" : " --scanner-threat " + threat)
                  + " --scanner-marker " + marker + " {path}";
            var cfg = new ScannerConfig(
                MasterEnabled: true,
                ScanOnCompletion: true,
                ScannerType: ScannerType.Custom,
                CustomCommandTemplate: template,
                QuarantineDirectory: quarantineDir,
                AutoQuarantine: !isClean && !isInject,
                MaxQuarantinePerDay: ScannerConfig.GateDailyCap,
                QuarantineCooldownMs: ScannerConfig.GateCooldownMs);
            // Configure BEFORE the torrent is added so the ONE natural completion
            // is the scan under test (no default-config scan first).
            scanner.ApplyConfigNow(cfg);
            DownloadManager.ScannerQuarantineDirectory = quarantineDir;
            lines.Add("INJECTED_SOURCE=test-mode custom scanner command (controlled real process: exit 0 clean / exit 2 threat); Gate/process/exit/file MOVE are real");
            lines.Add("CUSTOM_TEMPLATE=" + template);
            lines.Add("CONFIG_VALID=" + scanner.Config.IsValid.ToString(CultureInfo.InvariantCulture));
            lines.Add("AUTO_QUARANTINE=" + scanner.Config.AutoQuarantine.ToString(CultureInfo.InvariantCulture));
            lines.Add("QUARANTINE_DIR=" + quarantineDir);

            // AD-90-03: recorded per-torrent opt-in, then Gate with Automatic
            // autonomy. Recorded before completion so the natural completion sees
            // an approved torrent. The payload file name is fixed by the harness.
            if (cfg.AutoQuarantine)
            {
                scanner.RecordOptIn("payload.bin");
                lines.Add("OPTIN_RECORDED=True");
                lines.Add("OPTIN_IS_APPROVED=" + scanner.Service.IsApproved("payload.bin").ToString(CultureInfo.InvariantCulture));
            }
            else lines.Add("OPTIN_RECORDED=False");

            // AD-90-05: legacy AV path is enabled; when F24 MasterEnabled=true the
            // shipped RunAvScan returns early (supersession). Prove no legacy run.
            _settings.AvEnabled = true;
            _settings.AvCommand = "cmd.exe";
            _settings.AvParameters = "/c echo legacy > \"" + legacyMarker + "\"";
            _smokeAvRan = false;
            lines.Add("LEGACY_AV_ENABLED=True");

            // Add the REAL torrent through the SHIPPED File-Info dialog path.
            AutoSmokeInfoDialog(url, dir, null);
            DownloadRow? row = null;
            var waited = 0;
            string firstSnapshot = "", lastSnapshot = "";
            while (waited < 600)
            {
                await Task.Delay(100);
                waited++;
                var snap = string.Join("|", _manager.Rows.Select(r =>
                    r.StreamType + ":" + (r.Aria2Gid ?? "") + ":" + r.State + ":" + r.FileNameText));
                if (firstSnapshot.Length == 0 && snap.Length > 0) firstSnapshot = snap;
                lastSnapshot = snap;
                // Find the real torrent row by payload name first (a completed
                // row may have had its gid retired), then by stream type.
                row = _manager.Rows.FirstOrDefault(r => r.FileNameText == "payload.bin" && r.StreamType == "torrent")
                    ?? _manager.Rows.FirstOrDefault(r => r.StreamType == "torrent");
                if (row is not null) break;
            }
            lines.Add("WAIT_TICKS=" + waited.ToString(CultureInfo.InvariantCulture));
            lines.Add("ROW_COUNT=" + _manager.Rows.Count.ToString(CultureInfo.InvariantCulture));
            lines.Add("ROW_SNAPSHOT_FIRST=" + firstSnapshot);
            lines.Add("ROW_SNAPSHOT_LAST=" + lastSnapshot);
            if (row is null)
            {
                lines.Add("ERR=no-torrent-row");
                SmokeWrite(report, lines);
                return;
            }

            lines.Add("STATE_INITIAL=" + row.State);
            lines.Add("GID_INITIAL=" + row.Aria2Gid);
            lines.Add("FILESIZE=" + row.TotalSize.ToString(CultureInfo.InvariantCulture));
            lines.Add("TORRENT_ID=" + row.FileNameText);
            var sourcePath = row.TargetPath;
            lines.Add("PAYLOAD_PATH=" + sourcePath);
            lines.Add("PAYLOAD_EXISTS_BEFORE=" + File.Exists(sourcePath).ToString(CultureInfo.InvariantCulture));
            string payloadShaBefore = "";
            if (File.Exists(sourcePath))
            {
                lines.Add("PAYLOAD_BYTES_BEFORE=" + new FileInfo(sourcePath).Length.ToString(CultureInfo.InvariantCulture));
                try { payloadShaBefore = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sourcePath))); } catch { }
            }
            lines.Add("PAYLOAD_SHA256_BEFORE=" + payloadShaBefore);

            // Natural completion edge (RowFinished -> ScannerCompletionHook ->
            // ScannerHost.OnRowFinished -> ScannerService.OnCompletion).
            var ticks = 0;
            while (row.State != DownloadState.Completed && ticks < 900)
            {
                await Task.Delay(100);
                ticks++;
            }
            lines.Add("COMPLETION_TICKS=" + ticks.ToString(CultureInfo.InvariantCulture));
            lines.Add("STATE_AT_COMPLETION=" + row.State);
            lines.Add("LEGACY_AV_RAN=" + _smokeAvRan.ToString(CultureInfo.InvariantCulture));
            lines.Add("COMPLETION_COUNT=" + scanner.Service.CompletionCount.ToString(CultureInfo.InvariantCulture));

            if (isInject)
            {
                // Malformed template must be rejected by ValidateCommand BEFORE
                // ScanRequested, so no process starts and no observation exists.
                await Task.Delay(2500);
                // Re-read after the settle window: the row state can flip to
                // Completed a few ms before the service increments the counter.
                lines.Add("COMPLETION_COUNT=" + scanner.Service.CompletionCount.ToString(CultureInfo.InvariantCulture));
                lines.Add("SCAN_OBSERVATION=" + (scanner.Service.LastObservation?.Result.ToString() ?? "none"));
                lines.Add("PROCESS_MARKER_EXISTS=" + File.Exists(marker).ToString(CultureInfo.InvariantCulture));
                lines.Add("LEGACY_PROCESS_MARKER_EXISTS=" + File.Exists(legacyMarker).ToString(CultureInfo.InvariantCulture));
                lines.Add("NO_SCANNER_PROCESS_STARTED=" + (!File.Exists(marker)).ToString(CultureInfo.InvariantCulture));
            }
            else
            {
                // Wait for the REAL scan process result fed back by the host.
                for (var i = 0; i < 400 && scanner.Service.LastObservation is null; i++)
                    await Task.Delay(100);
                var obs = scanner.Service.LastObservation;
                lines.Add("SCAN_RESULT=" + (obs?.Result.ToString() ?? "none"));
                lines.Add("SCAN_EXIT_CODE=" + (obs?.ExitCode.ToString(CultureInfo.InvariantCulture) ?? "none"));
                lines.Add("SCAN_THREAT_COUNT=" + (obs?.ThreatNames.Count.ToString(CultureInfo.InvariantCulture) ?? "none"));
                lines.Add("SCAN_THREAT_NAMES=" + string.Join(";", obs?.ThreatNames ?? Array.Empty<string>()));
                lines.Add("SCAN_MARKER_EXISTS=" + File.Exists(marker).ToString(CultureInfo.InvariantCulture));
                // Re-read after the scan settles: the row state can flip to
                // Completed a few ms before the service increments this counter.
                lines.Add("COMPLETION_COUNT=" + scanner.Service.CompletionCount.ToString(CultureInfo.InvariantCulture));

                if (cfg.AutoQuarantine)
                {
                    for (var i = 0; i < 400 && scanner.Service.LastActionResult is null; i++)
                        await Task.Delay(100);
                    var act = scanner.Service.LastActionResult;
                    lines.Add("ACTION=" + (act?.Action.ToString() ?? "none"));
                    lines.Add("ACTION_APPLIED=" + (act?.Applied.ToString(CultureInfo.InvariantCulture) ?? "none"));
                    lines.Add("GATE_REASON=" + (act?.GateReason ?? "none"));
                    lines.Add("RECORDED_OPT_IN=" + (act?.RecordedOptIn.ToString(CultureInfo.InvariantCulture) ?? "none"));
                    lines.Add("ACTION_REQUEST_COUNT=" + scanner.Service.ActionRequestCount.ToString(CultureInfo.InvariantCulture));
                    lines.Add("APPLIED_COUNT=" + scanner.Service.AppliedCount.ToString(CultureInfo.InvariantCulture));
                    lines.Add("BLOCKED_COUNT=" + scanner.Service.BlockedCount.ToString(CultureInfo.InvariantCulture));

                    // ActionPublished runs the real File.Move on Task.Run; wait
                    // for the MOVE to land before reading file state.
                    string? moved = null;
                    for (var i = 0; i < 400 && moved is null; i++)
                    {
                        moved = Directory.Exists(quarantineDir)
                            ? Directory.GetFiles(quarantineDir)
                                .Where(f => Path.GetFileName(f).EndsWith(Path.GetFileName(sourcePath), StringComparison.OrdinalIgnoreCase))
                                .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
                            : null;
                        if (moved is null) await Task.Delay(100);
                    }
                    lines.Add("QUARANTINE_FILE=" + (moved ?? ""));
                    lines.Add("ORIGINAL_EXISTS_AFTER_QUARANTINE=" + File.Exists(sourcePath).ToString(CultureInfo.InvariantCulture));
                    if (moved is not null)
                    {
                        lines.Add("QUARANTINE_BYTES=" + new FileInfo(moved).Length.ToString(CultureInfo.InvariantCulture));
                        lines.Add("QUARANTINE_SHA256=" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(moved))));
                    }
                    if (string.Equals(scenario, "restore", StringComparison.OrdinalIgnoreCase) && moved is not null)
                    {
                        // User-initiated restore, Gate-routed, MOVE back (never
                        // delete). The shared Gate cool-down is 300 s, so this
                        // test-mode-only injected clock evaluates the restore at
                        // quarantine+301 s. The Gate decision and the real
                        // File.Move are unchanged (INJECTED_CLOCK, not a tier).
                        lines.Add("INJECTED_CLOCK=restore Gate evaluation at quarantine_time+301s (test-mode only) to satisfy the real 300s cool-down; Gate decision + File.Move are real");
                        scanner.Service.RequestAction(FileAction.Restore, "payload.bin", moved,
                            TorrentAutonomyLevel.Automatic, DateTimeOffset.UtcNow.AddSeconds(301));
                        for (var i = 0; i < 400 && (!File.Exists(sourcePath) || File.Exists(moved)); i++)
                            await Task.Delay(100);
                        lines.Add("RESTORE_ORIGINAL_EXISTS=" + File.Exists(sourcePath).ToString(CultureInfo.InvariantCulture));
                        lines.Add("RESTORE_QUARANTINE_EXISTS=" + File.Exists(moved).ToString(CultureInfo.InvariantCulture));
                        lines.Add("RESTORE_GATE_REASON=" + (scanner.Service.LastActionResult?.GateReason ?? "none"));
                        lines.Add("RESTORE_APPLIED=" + (scanner.Service.LastActionResult?.Applied.ToString(CultureInfo.InvariantCulture) ?? "none"));
                        lines.Add("RESTORE_BYTES=" + (File.Exists(sourcePath) ? new FileInfo(sourcePath).Length.ToString(CultureInfo.InvariantCulture) : "none"));
                        if (File.Exists(sourcePath))
                            lines.Add("RESTORE_SHA256=" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sourcePath))));
                        lines.Add("ACTION_REQUEST_COUNT_AFTER_RESTORE=" + scanner.Service.ActionRequestCount.ToString(CultureInfo.InvariantCulture));
                        lines.Add("APPLIED_COUNT_AFTER_RESTORE=" + scanner.Service.AppliedCount.ToString(CultureInfo.InvariantCulture));
                    }

                    if (string.Equals(scenario, "cooldown", StringComparison.OrdinalIgnoreCase))
                    {
                        // Immediate second quarantine request through the SAME
                        // Gate (INJECTED trigger, proxy for a rapid second
                        // completion). The Gate cool-down must suppress it.
                        scanner.RequestQuarantine("payload.bin", sourcePath);
                        var r2 = scanner.Service.LastActionResult;
                        lines.Add("R2_APPLIED=" + (r2?.Applied.ToString(CultureInfo.InvariantCulture) ?? "none"));
                        lines.Add("R2_GATE_REASON=" + (r2?.GateReason ?? "none"));
                        lines.Add("ACTION_REQUEST_COUNT_AFTER2=" + scanner.Service.ActionRequestCount.ToString(CultureInfo.InvariantCulture));
                        lines.Add("APPLIED_COUNT_AFTER2=" + scanner.Service.AppliedCount.ToString(CultureInfo.InvariantCulture));
                        lines.Add("BLOCKED_COUNT_AFTER2=" + scanner.Service.BlockedCount.ToString(CultureInfo.InvariantCulture));
                    }
                }
                else
                {
                    // Clean result: no quarantine requested, no Gate action.
                    lines.Add("ACTION_REQUEST_COUNT=" + scanner.Service.ActionRequestCount.ToString(CultureInfo.InvariantCulture));
                    lines.Add("APPLIED_COUNT=" + scanner.Service.AppliedCount.ToString(CultureInfo.InvariantCulture));
                    lines.Add("BLOCKED_COUNT=" + scanner.Service.BlockedCount.ToString(CultureInfo.InvariantCulture));
                }
            }

            var fresh = _manager.Rows.FirstOrDefault(r => string.Equals(r.JournalPath, row.JournalPath, StringComparison.Ordinal)) ?? row;
            lines.Add("GID_FINAL=" + fresh.Aria2Gid);
            lines.Add("STATE_FINAL=" + fresh.State);
            lines.Add("PAYLOAD_EXISTS=" + File.Exists(fresh.TargetPath).ToString(CultureInfo.InvariantCulture));
            lines.Add("DONE=1");
        }
        catch (Exception ex)
        {
            lines.Add("ERR=" + ex.GetType().Name + ": " + ex.Message);
        }
        SmokeWrite(report, lines);
    }
}
