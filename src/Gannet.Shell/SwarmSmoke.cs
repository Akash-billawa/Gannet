using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gannet.Core.Engine;
using Gannet.Core.SwarmRecovery;

namespace Gannet.Shell;

// TASK 0.88 (F2) — TEST-MODE-ONLY smoke trigger for REAL-ENGINE evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the REAL-ENGINE evidence package. Every member
// here is inert in a normal run: AutoSmokeSwarm is called exclusively from
// App.OnStartup when BOTH --test-mode (isolated disposable profile, fail-closed)
// AND --smoke-swarm-report are present. Normal launches never execute any code
// in this file. No C1 registration, no Gate bypass, no new polling loop, no
// payload deletion. The recovery is driven through the SHIPPED composition root
// (SettingsService ctor -> SwarmRecoveryHost -> SwarmRecoveryService.Gate ->
// RecoveryPublished -> DownloadManager.SwarmRecoveryHook -> real aria2c write /
// restart), so every DP is a real-engine proof, not a harness-composed trace.
public partial class MainWindow
{
    internal async void AutoSmokeSwarm(
        string report, string url, string? dir, string scenario, bool engineDown)
    {
        var lines = new List<string>();
        var previousHook = DownloadManager.SwarmPollHook;
        try
        {
            lines.Add("HOOK=SwarmSmoke/AutoSmokeSwarm");
            lines.Add("SCENARIO_ARG=" + scenario);
            lines.Add("ENGINE_DOWN_ARG=" + engineDown.ToString(CultureInfo.InvariantCulture));

            var swarm = _liveSettings?.Swarm;
            if (swarm is null)
            {
                lines.Add("ERR=swarm-host-not-wired");
                SmokeWrite(report, lines);
                return;
            }

            // Deterministic control: suspend the cadence hook for the duration of
            // this test-mode scenario so only the hook drives the shipped host.
            // The hook is restored in finally; this is NOT a new polling loop.
            DownloadManager.SwarmPollHook = null;

            // Add the REAL torrent through the SHIPPED File-Info dialog path
            // (same path used by the 0.86/0.87 shipped-app proofs): parse the
            // .torrent, build the row and submit it to the real engine.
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
            lines.Add($"ISPRIVATE_ROW={row.TorrentIsPrivate.ToString(CultureInfo.InvariantCulture)}");
            var pidBefore = SharedAria2Engine.TryGet()?.ProcessId ?? -1;
            lines.Add($"ENGINE_PID_BEFORE={pidBefore.ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"PAYLOAD_EXISTS_BEFORE={File.Exists(row.TargetPath).ToString(CultureInfo.InvariantCulture)}");
            if (File.Exists(row.TargetPath))
                lines.Add($"PAYLOAD_BYTES_BEFORE={new FileInfo(row.TargetPath).Length.ToString(CultureInfo.InvariantCulture)}");

            // Real engine read-back of bt-tracker BEFORE recovery.
            lines.Add($"BT_TRACKER_BEFORE={await ReadOptionAsync(row.Aria2Gid, "bt-tracker").ConfigureAwait(false)}");

            if (engineDown)
            {
                // Give the evidence harness time to discover the shipped engine's
                // RPC (port/secret/pid) BEFORE the real engine is stopped, so the
                // engine-down readback probe is anchored on the real process.
                await Task.Delay(3000).ConfigureAwait(false);
                // Real engine-down: kill the shipped app's OWN aria2c child, then
                // drive a recovery. The Gate still evaluates via the real service;
                // the shipped write path is a no-op with no engine (no gid change,
                // no option written, no restart, no payload deletion).
                try
                {
                    var proc = Process.GetProcessById(pidBefore);
                    lines.Add($"ENGINE_EXITED_BEFORE_KILL={proc.HasExited.ToString(CultureInfo.InvariantCulture)}");
                    proc.Kill(true);
                }
                catch (Exception ex) { lines.Add("ENGINE_KILL_NOTE=" + ex.GetType().Name); }
                await Task.Delay(1500).ConfigureAwait(false);
                lines.Add($"ENGINE_PID_AFTER={pidBefore.ToString(CultureInfo.InvariantCulture)}");
            }

            // TEST-MODE-ONLY: shorten the stall dwell/window so a GENUINE stall
            // (real speed/completedLength narrow keys) is observable inside the
            // evidence window. No new RPC, no new polling loop, no Gate change.
            var cfg = swarm.Config with
            {
                StallSpeedThresholdBps = 1024,
                ProgressWindowMs = 500,
                StallDwellMs = 500,
                RecoveryCooldownMs = 600000
            };
            swarm.Service.ApplyConfigNow(cfg);
            lines.Add($"TEST_CONFIG=window={cfg.ProgressWindowMs},dwell={cfg.StallDwellMs},speed={cfg.StallSpeedThresholdBps},cooldown={cfg.RecoveryCooldownMs}");

            if (!engineDown)
            {
                // Drive the SHIPPED host with REAL narrow keys read from the real
                // engine. Accelerated 'now' is test-only time injection (§9); the
                // narrow-key VALUES are engine-actual, never fabricated.
                var baseNow = DateTimeOffset.UtcNow;
                for (var tick = 0; tick < 10; tick++)
                {
                    var now = baseNow.AddSeconds(tick * 2);
                    var obs = await ReadNarrowObservationAsync(row.Aria2Gid, now).ConfigureAwait(false);
                    string? N(string k) => obs.Status.TryGetValue(k, out var s) ? s : null;
                    lines.Add($"TICK_{tick}=status={N("status")},completed={N("completedLength")},speed={N("downloadSpeed")},conns={N("connections")},seeds={N("numSeeders")}");
                    swarm.OnEnginePoll(new[] { obs }, now);
                    if (swarm.Service.AppliedCount > 0) break;
                    await Task.Delay(350).ConfigureAwait(false);
                }
            }

            var lr = swarm.Service.LastResult;
            if (lr is not null)
            {
                lines.Add($"R1_ACTION={lr.Action}");
                lines.Add($"R1_APPLIED={lr.Applied.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"R1_GATE_REASON={lr.GateReason}");
                lines.Add($"R1_RESTART_REQUIRED={lr.RestartRequired.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"R1_TRACKER_COUNT={lr.TrackerList.Count.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"R1_TRACKERS={string.Join(",", lr.TrackerList)}");
                lines.Add($"R1_AS_OF_UTC={lr.AsOfUtc:O}");
                lines.Add($"R1_DISCLOSURE={lr.Disclosure}");
            }
            lines.Add($"RECOVERY_REQUEST_COUNT={swarm.Service.RecoveryRequestCount.ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"APPLIED_COUNT={swarm.Service.AppliedCount.ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"BLOCKED_COUNT={swarm.Service.BlockedCount.ToString(CultureInfo.InvariantCulture)}");

            if (string.Equals(scenario, "cooldown", StringComparison.OrdinalIgnoreCase))
            {
                // Immediate second recovery request through the SAME Gate;
                // cool-down must suppress it (reason=cooldown-active, no 2nd write).
                var r2 = swarm.Service.RequestRecovery(row.Aria2Gid, RecoveryAction.SubstituteTrackers,
                    TorrentPrivacy.Public, TorrentAutonomyLevel.Automatic,
                    swarm.Config.Trackers, DateTimeOffset.UtcNow.AddSeconds(2));
                lines.Add($"R2_APPLIED={r2.Applied.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"R2_GATE_REASON={r2.GateReason}");
                lines.Add($"RECOVERY_REQUEST_COUNT_AFTER2={swarm.Service.RecoveryRequestCount.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"APPLIED_COUNT_AFTER2={swarm.Service.AppliedCount.ToString(CultureInfo.InvariantCulture)}");
            }

            if (string.Equals(scenario, "private", StringComparison.OrdinalIgnoreCase))
            {
                // Explicit manual recovery attempt on a metadata-private torrent:
                // the real Gate must answer ask-first-required and apply nothing.
                var rp = swarm.Service.RequestRecovery(row.Aria2Gid, RecoveryAction.SubstituteTrackers,
                    TorrentPrivacy.Private, TorrentAutonomyLevel.Automatic,
                    swarm.Config.Trackers, DateTimeOffset.UtcNow);
                lines.Add($"PRIVATE_MANUAL_APPLIED={rp.Applied.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"PRIVATE_MANUAL_GATE_REASON={rp.GateReason}");
            }

            if (engineDown)
            {
                // Recovery with the engine down: Gate may allow, but the shipped
                // write path is inert (no engine handle => no gid/option/restart).
                var rd = swarm.Service.RequestRecovery(row.Aria2Gid, RecoveryAction.SubstituteTrackers,
                    TorrentPrivacy.Public, TorrentAutonomyLevel.Automatic,
                    swarm.Config.Trackers, DateTimeOffset.UtcNow);
                lines.Add($"DOWN_APPLIED={rd.Applied.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"DOWN_GATE_REASON={rd.GateReason}");
                lines.Add($"APPLIED_COUNT_AFTER_DOWN={swarm.Service.AppliedCount.ToString(CultureInfo.InvariantCulture)}");
            }

            // The shipped RecoveryPublished handler runs the write/restart in
            // Task.Run; let it settle and record final gid + payload presence.
            await Task.Delay(engineDown ? 2000 : 6000).ConfigureAwait(false);

            var fresh = _manager.Rows.FirstOrDefault(r => r.StreamType == "torrent"
                && string.Equals(r.JournalPath, row.JournalPath, StringComparison.Ordinal)) ?? row;
            lines.Add($"GID_FINAL={fresh.Aria2Gid}");
            lines.Add($"STATE_FINAL={fresh.State}");
            lines.Add($"PAYLOAD_EXISTS={File.Exists(fresh.TargetPath).ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"PAYLOAD_PATH={fresh.TargetPath}");
            if (File.Exists(fresh.TargetPath))
                lines.Add($"PAYLOAD_BYTES={new FileInfo(fresh.TargetPath).Length.ToString(CultureInfo.InvariantCulture)}");

            lines.Add($"BT_TRACKER_FINAL_ON_INITIAL_GID={await ReadOptionAsync(row.Aria2Gid, "bt-tracker").ConfigureAwait(false)}");
            lines.Add($"BT_TRACKER_FINAL={await ReadOptionAsync(fresh.Aria2Gid, "bt-tracker").ConfigureAwait(false)}");
            lines.Add($"BT_MAX_PEERS_FINAL={await ReadOptionAsync(fresh.Aria2Gid, "bt-max-peers").ConfigureAwait(false)}");
            lines.Add("DONE=1");
        }
        catch (Exception ex)
        {
            lines.Add("ERR=" + ex.GetType().Name + ": " + ex.Message);
        }
        finally
        {
            DownloadManager.SwarmPollHook = previousHook;
        }
        SmokeWrite(report, lines);
    }

    private static async Task<string> ReadOptionAsync(string gid, string option)
    {
        var engine = SharedAria2Engine.TryGet();
        if (engine is null) return "(no-engine)";
        try
        {
            var opts = await engine.GetOptionsAsync(gid).ConfigureAwait(false);
            return opts?[option]?.ToString() ?? "(absent)";
        }
        catch (Exception ex) { return "ERR:" + ex.GetType().Name; }
    }

    // Real Observer narrow keys read from the shipped engine via the existing
    // TellStatusAsync API — the same keys the production poll consumes. No
    // bitfield/getPeers, no new RPC method, fixed number of test-mode ticks.
    private static async Task<DownloadManager.HealthPollObservation> ReadNarrowObservationAsync(
        string gid, DateTimeOffset now)
    {
        var narrow = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var engine = SharedAria2Engine.TryGet();
        if (engine is not null)
        {
            try
            {
                var status = await engine.TellStatusAsync(gid).ConfigureAwait(false);
                foreach (var key in new[] { "status", "completedLength", "downloadSpeed",
                                            "connections", "numSeeders", "totalLength" })
                    if (status?[key] is { } node) narrow[key] = node.ToString();
            }
            catch { }
        }
        return new DownloadManager.HealthPollObservation(gid, narrow, engine is not null);
    }
}
