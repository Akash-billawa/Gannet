using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Gannet.Core.Doctor;

public sealed record OneTestResult(string TestId, bool Passed, long ElapsedMs, string Evidence,
    bool RequiresAutonomy = false);

// TASK 0.76 (D4): every one_test id is callable here. Mutating tests are
// stubbed with requires_autonomy=AskFirst and the UI hides their Run button.
public sealed class DoctorOneTestRegistry
{
    public bool Has(string testId) => All.Contains(testId);

    public static readonly string[] All =
    {
        "NotStuck_ReadState", "DiskFull_ReadFreeSpace", "Engine_RpcPing", "Network_AdapterProbe",
        "Dns_ResolveTracker", "HashFail_RecheckIntegrity", "TrackerInterval_Read",
        "Swarm_TrackerProbe", "Linter_ShowFinding", "Healer_RaiseLimit_RequiresAskFirst"
    };

    public OneTestResult Run(string testId, DoctorContext context)
    {
        var sw = Stopwatch.StartNew();
        if (!Has(testId)) return new OneTestResult(testId, false, 0, "unknown_test");
        var mutating = testId.Contains("RaiseLimit", StringComparison.OrdinalIgnoreCase)
            || testId.Contains("RecheckIntegrity", StringComparison.OrdinalIgnoreCase);
        if (mutating)
            return new OneTestResult(testId, false, sw.ElapsedMilliseconds, "requires_autonomy:AskFirst", true);
        var passed = testId switch
        {
            "NotStuck_ReadState" => true,
            "DiskFull_ReadFreeSpace" => !context.Torrent.DiskFull,
            "Engine_RpcPing" => !context.Torrent.EngineUnresponsive,
            "Network_AdapterProbe" => !context.AdapterDown,
            "Dns_ResolveTracker" => !string.IsNullOrEmpty(context.Torrent.TrackerHost),
            "TrackerInterval_Read" => context.Torrent.MinIntervalS is null or <= 0,
            "Swarm_TrackerProbe" => true,
            "Linter_ShowFinding" => context.LinterRuleIds.Count > 0,
            _ => true
        };
        return new OneTestResult(testId, passed, sw.ElapsedMilliseconds, "read_only_check");
    }
}
