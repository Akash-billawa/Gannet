using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Gannet.Core.Doctor;

// TASK 0.76 (D2): pure diagnosis aggregator. Local causes are always emitted
// before swarm causes. Excluded states never produce a stall diagnosis.
public static class DoctorEvaluator
{
    private static readonly string[] Excluded =
        { "Allocating", "Verifying", "Paused(held)", "Seeding", "Complete" };

    public static IReadOnlyList<Diagnosis> Diagnose(DoctorContext c)
    {
        var t = c.Torrent;

        // TASK 0.80 (F21): seeding has its own diagnosis set — a seeding torrent
        // is in an expected hold state, so it must not produce a generic stall.
        if (string.Equals(t.State, "Seeding", StringComparison.OrdinalIgnoreCase))
        {
            var seed = new List<Diagnosis>();
            if (c.SeedGoalMet)
                seed.Add(new Diagnosis("seeding_goal_met", "{\"local_ratio\":true,\"goal_met\":true}", "High",
                    "SeedGoal_ReadLocalRatio", "Complete the seeding goal (force-save keeps .aria2)", "Suggest", 0));
            if (c.SeedingNoUploadFor is { TotalMinutes: >= 10 } idle)
                seed.Add(new Diagnosis("seeding_stalled", "{\"no_upload_minutes\":" + (int)idle.TotalMinutes + "}", "Medium",
                    "SeedStall_CheckSwarm", "Seeding has no upload — check the swarm", "Suggest", 0));
            foreach (var rule in c.LinterRuleIds.Take(2))
                seed.Add(new Diagnosis("linter:" + rule, "{\"rule_id\":\"" + rule + "\"}", "Low",
                    "Linter_ShowFinding", "Open the Linter finding", "Suggest", 0));
            return seed;
        }

        if (Excluded.Contains(t.State))
            return new[] { new Diagnosis("not_stuck", "{\"state\":\"" + t.State + "\"}", "High",
                "NotStuck_ReadState", "No action - torrent is in an expected hold state", "AdviseOnly", 0) };

        var list = new List<Diagnosis>();
        void Add(Diagnosis d) { if (list.All(x => x.cause != d.cause)) list.Add(d); }

        // "Is it me or the swarm": local side first (T15/C6).
        if (t.DiskFull)
            Add(new Diagnosis("local_disk_full", "{\"disk_full\":true}", "High",
                "DiskFull_ReadFreeSpace", "Free disk space on the target volume", "AskFirst", 0, local: true));
        if (t.EngineUnresponsive)
            Add(new Diagnosis("local_engine_hung", "{\"rpc_timeout\":true}", "High",
                "Engine_RpcPing", "Restart the engine (requires approval)", "AskFirst", 0, local: true));
        if (c.AdapterDown || (c.SimulStallCount >= c.LocalStallThreshold))
            Add(new Diagnosis("local_network", "{\"adapter_down\":" + (c.AdapterDown ? "true" : "false") +
                ",\"simul_stalls\":" + c.SimulStallCount + "}", "High",
                "Network_AdapterProbe", "Check network adapter state", "AskFirst", 0, local: true));

        // Error-code casebook rows (0.72 + new T11/hash-fail rows).
        if (t.ErrorCode == 19)
            Add(new Diagnosis("dns_failure", "{\"code\":19,\"host\":\"" + (t.TrackerHost ?? "unknown") + "\"}",
                "Medium", "Dns_ResolveTracker", "Check tracker DNS", "Suggest", 0));
        if (t.ErrorCode == 25 || t.ErrorCode == 26 || (t.RetryCount > 0 && t.VerifyPending))
            Add(new Diagnosis("hash_fail", "{\"piece_index\":" + (t.PieceIndex?.ToString() ?? "null") +
                ",\"retry_count\":" + t.RetryCount + ",\"verify_pending\":" + (t.VerifyPending ? "true" : "false") + "}",
                "Medium", "HashFail_RecheckIntegrity", "Re-check integrity (read-only verification)", "AskFirst", 0));
        if (t.MinIntervalS is > 0)
            Add(new Diagnosis("tracker_rate_limited", "{\"min_interval_s\":" + t.MinIntervalS +
                ",\"retry_after_s\":" + (t.RetryAfterS?.ToString() ?? "null") + ",\"tracker_host\":\"" +
                (t.TrackerHost ?? "unknown") + "\"}", "High",
                "TrackerInterval_Read", "Wait for retry-after before retrying", "Suggest", 0));

        // Swarm-side only after local causes.
        // TASK 0.78 (F7 / R9, DP-78-13): during a RESTART-RESUME restart window
        // the engine is briefly quiet by design — never emit a false stall.
        if (!list.Any(d => d.local) && !c.Restart.InProgress)
            Add(new Diagnosis("swarm_tracker", "{\"stalled\":true}", "Medium",
                "Swarm_TrackerProbe", "Tracker/peer issue - verify swarm availability", "Suggest", 0));

        // Linter-as-evidence.
        foreach (var rule in c.LinterRuleIds.Take(2))
            Add(new Diagnosis("linter:" + rule, "{\"rule_id\":\"" + rule + "\"}", "Low",
                "Linter_ShowFinding", "Open the Linter finding", "Suggest", 0));

        return list;
    }
}
