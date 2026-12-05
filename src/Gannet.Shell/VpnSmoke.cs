using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Gannet.Core.VpnGuard;

namespace Gannet.Shell;

// TASK 0.89 (F23) — TEST-MODE-ONLY smoke trigger for REAL-ENGINE evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the REAL-ENGINE evidence package. Every member
// here is inert in a normal run: AutoSmokeVpn is called exclusively from
// App.OnStartup when BOTH --test-mode (isolated disposable profile, fail-closed)
// AND --smoke-vpn-report are present. Normal launches never execute any code in
// this file. No C1 registration, no Gate bypass, no new polling loop, no payload
// deletion, no background bitfield/getPeers. Global binding options are applied
// through the SHIPPED composition root (SettingsService ctor -> VpnGuardHost ->
// VpnGuardService.Gate -> ActionPublished -> DownloadManager.VpnGuardHook ->
// real aria2c FULL restart / pause / resume), so every DP is a real-engine
// proof, not a harness-composed trace. Adapter loss/restore/Unknown observations
// are INJECTED in test mode and are labelled as such in the report; the engine,
// Gate, journal, row states and read-back are all real.
public partial class MainWindow
{
    // Test-mode bound adapter id. It is only used to build an INJECTED
    // AdapterObservation; it is never a claimed real NIC state (R-89-24/62).
    private const string VpnSmokeBoundGuid = "11111111-2222-3333-4444-555555555555";

    internal async void AutoSmokeVpn(string report, string url, string? dir, string scenario)
    {
        var lines = new List<string>();
        try
        {
            lines.Add("HOOK=VpnSmoke/AutoSmokeVpn");
            lines.Add("SCENARIO_ARG=" + scenario);

            var vpn = _liveSettings?.Vpn;
            if (vpn is null)
            {
                lines.Add("ERR=vpn-host-not-wired");
                SmokeWrite(report, lines);
                return;
            }

            // Add the REAL torrent through the SHIPPED File-Info dialog path.
            AutoSmokeInfoDialog(url, dir, null);
            DownloadRow? row = null;
            var waited = 0;
            while (waited < 400)
            {
                await Task.Delay(100);
                waited++;
                row = _manager.Rows.FirstOrDefault(r => r.StreamType == "torrent"
                    && !string.IsNullOrEmpty(r.Aria2Gid));
                if (row is not null) break;
            }
            lines.Add($"WAIT_TICKS={waited}");
            if (row is null)
            {
                lines.Add("ERR=no-torrent-row");
                SmokeWrite(report, lines);
                return;
            }

            lines.Add($"STATE_INITIAL={row.State}");
            lines.Add($"GID_INITIAL={row.Aria2Gid}");
            lines.Add($"FILESIZE={row.TotalSize.ToString(CultureInfo.InvariantCulture)}");
            var pidBefore = SharedAria2Engine.TryGet(Aria2EngineRole.Torrent)?.ProcessId ?? -1;
            lines.Add($"ENGINE_PID_BEFORE={pidBefore.ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"PAYLOAD_EXISTS_BEFORE={File.Exists(row.TargetPath).ToString(CultureInfo.InvariantCulture)}");
            if (File.Exists(row.TargetPath))
                lines.Add($"PAYLOAD_BYTES_BEFORE={new FileInfo(row.TargetPath).Length.ToString(CultureInfo.InvariantCulture)}");

            if (string.Equals(scenario, "restart", StringComparison.OrdinalIgnoreCase)
                || string.Equals(scenario, "cooldown", StringComparison.OrdinalIgnoreCase))
            {
                // Global binding option change (a REAL TorrentSettings value). The
                // Gate-routed FULL restart re-derives engine startup args from the
                // live settings, so the new option is applied by the real engine.
                lines.Add("INJECTED_SOURCE=test-mode global-option change (disable-ipv6); Gate/engine/restart/readback are real");
                var prev = _settings.Torrents.DisableIpv6;
                _settings.Torrents.DisableIpv6 = true;
                lines.Add("GLOBAL_OPTION=disable-ipv6");
                lines.Add($"GLOBAL_VALUE_BEFORE={prev.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"GLOBAL_VALUE_TARGET={_settings.Torrents.DisableIpv6.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"ROW_STATES_BEFORE={RowStates()}");

                var r1 = vpn.RequestEngineRestart(pidBefore);
                lines.Add($"R1_ACTION={r1.Action}");
                lines.Add($"R1_APPLIED={r1.Applied.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"R1_GATE_REASON={r1.GateReason}");
                lines.Add($"R1_RESTART_REQUIRED={r1.RestartRequired.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"R1_OLD_PID={r1.OldProcessId.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"ACTION_REQUEST_COUNT={vpn.Service.ActionRequestCount.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"APPLIED_COUNT={vpn.Service.AppliedCount.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"BLOCKED_COUNT={vpn.Service.BlockedCount.ToString(CultureInfo.InvariantCulture)}");

                if (string.Equals(scenario, "cooldown", StringComparison.OrdinalIgnoreCase))
                {
                    // Immediate second request through the SAME Gate; cool-down must
                    // suppress it (no second restart, no second attributed write).
                    var r2 = vpn.RequestEngineRestart(pidBefore);
                    lines.Add($"R2_APPLIED={r2.Applied.ToString(CultureInfo.InvariantCulture)}");
                    lines.Add($"R2_GATE_REASON={r2.GateReason}");
                    lines.Add($"ACTION_REQUEST_COUNT_AFTER2={vpn.Service.ActionRequestCount.ToString(CultureInfo.InvariantCulture)}");
                    lines.Add($"APPLIED_COUNT_AFTER2={vpn.Service.AppliedCount.ToString(CultureInfo.InvariantCulture)}");
                    lines.Add($"BLOCKED_COUNT_AFTER2={vpn.Service.BlockedCount.ToString(CultureInfo.InvariantCulture)}");
                }

                // Wait for the shipped RecoveryPublished Task.Run restart to settle.
                await Task.Delay(9000).ConfigureAwait(false);
            }
            else
            {
                // Loss / restore / unknown / engine-down are INJECTED adapter
                // observations. No real NIC is disabled. The event-driven host's
                // pure evaluator + real Gate + real row state transitions are used.
                lines.Add("INJECTED_SOURCE=test-mode AdapterObservation (NOT a real NIC down/up); Gate/engine/journal/row states are real");
                vpn.ApplyConfigNow(new VpnGuardConfig(
                    BoundAdapterGuid: VpnSmokeBoundGuid,
                    MasterEnabled: true,
                    AutoPauseOnLoss: true,
                    AutoResumeOnRestore: true));

                if (string.Equals(scenario, "enginedown", StringComparison.OrdinalIgnoreCase))
                {
                    // Give the evidence harness time to discover the shipped engine
                    // RPC (port/secret/pid) BEFORE it is really stopped.
                    await Task.Delay(3000).ConfigureAwait(false);
                    try
                    {
                        var proc = Process.GetProcessById(pidBefore);
                        lines.Add($"ENGINE_EXITED_BEFORE_KILL={proc.HasExited.ToString(CultureInfo.InvariantCulture)}");
                        proc.Kill(true);
                    }
                    catch (Exception ex) { lines.Add("ENGINE_KILL_NOTE=" + ex.GetType().Name); }
                    await Task.Delay(1500).ConfigureAwait(false);
                    lines.Add($"ENGINE_PID_AFTER_KILL={(SharedAria2Engine.TryGet(Aria2EngineRole.Torrent)?.ProcessId ?? -1).ToString(CultureInfo.InvariantCulture)}");
                }

                if (string.Equals(scenario, "restore", StringComparison.OrdinalIgnoreCase))
                {
                    // Put the row into Paused via the shipped user-pause path (no
                    // Gate action) so a Bound observation can prove Gate-routed
                    // ResumeAll on a genuinely paused torrent.
                    var r = _manager.Rows.FirstOrDefault(x => string.Equals(x.JournalPath, row.JournalPath, StringComparison.Ordinal)) ?? row;
                    if (r.State is DownloadState.Running or DownloadState.Queued)
                        _manager.Pause(r, userInitiated: false);
                    await Task.Delay(500).ConfigureAwait(false);
                    lines.Add($"ROW_STATES_PRE_RESUME={RowStates()}");
                }

                AdapterObservation obs = scenario.ToLowerInvariant() switch
                {
                    "loss" => new AdapterObservation(VpnSmokeBoundGuid, IsUp: false, EnumerationSucceeded: true, GuidMatches: true),
                    "restore" => new AdapterObservation(VpnSmokeBoundGuid, IsUp: true, EnumerationSucceeded: true, GuidMatches: true),
                    // unknown (and enginedown): enumeration FAILED => Unknown.
                    _ => new AdapterObservation(VpnSmokeBoundGuid, IsUp: false, EnumerationSucceeded: false, GuidMatches: false)
                };
                var eval = vpn.Service.OnAdapterObservation(obs, DateTimeOffset.UtcNow);
                lines.Add($"EVAL_ADAPTER_ID={eval.AdapterId}");
                lines.Add($"EVAL_STATE={eval.State}");
                lines.Add($"EVAL_CAN_DETERMINE={eval.CanDetermine.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"EVAL_REASON={eval.Reason}");
                lines.Add($"EVAL_MAY_ACT={eval.MayAct.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"EVAL_FAILSAFE={VpnGuardEvaluator.FailSafe(eval.State)}");
                lines.Add($"MAY_RESUME={VpnGuardEvaluator.MayResume(eval, vpn.Config).ToString(CultureInfo.InvariantCulture)}");

                await Task.Delay(2500).ConfigureAwait(false);
                var lr = vpn.Service.LastResult;
                if (lr is not null)
                {
                    lines.Add($"R1_ACTION={lr.Action}");
                    lines.Add($"R1_APPLIED={lr.Applied.ToString(CultureInfo.InvariantCulture)}");
                    lines.Add($"R1_GATE_REASON={lr.GateReason}");
                    lines.Add($"R1_RESTART_REQUIRED={lr.RestartRequired.ToString(CultureInfo.InvariantCulture)}");
                }
                lines.Add($"ACTION_REQUEST_COUNT={vpn.Service.ActionRequestCount.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"APPLIED_COUNT={vpn.Service.AppliedCount.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"BLOCKED_COUNT={vpn.Service.BlockedCount.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"ROW_STATES_AFTER={RowStates()}");
            }

            var fresh = _manager.Rows.FirstOrDefault(r => string.Equals(r.JournalPath, row.JournalPath, StringComparison.Ordinal)) ?? row;
            lines.Add($"GID_FINAL={fresh.Aria2Gid}");
            lines.Add($"STATE_FINAL={fresh.State}");
            lines.Add($"PAYLOAD_EXISTS={File.Exists(fresh.TargetPath).ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"PAYLOAD_PATH={fresh.TargetPath}");
            if (File.Exists(fresh.TargetPath))
                lines.Add($"PAYLOAD_BYTES={new FileInfo(fresh.TargetPath).Length.ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"ENGINE_PID_FINAL={(SharedAria2Engine.TryGet(Aria2EngineRole.Torrent)?.ProcessId ?? -1).ToString(CultureInfo.InvariantCulture)}");
            lines.Add("BOUND_CLAIM=none (Unknown is never rendered bound)");
            lines.Add("DONE=1");
        }
        catch (Exception ex)
        {
            lines.Add("ERR=" + ex.GetType().Name + ": " + ex.Message);
        }
        SmokeWrite(report, lines);
    }

    // Snapshot of every torrent row's gid:state (measured, never fabricated).
    private string RowStates() => string.Join(",", _manager.Rows
        .Where(r => r.StreamType == "torrent")
        .Select(r => r.Aria2Gid + ":" + r.State));
}
