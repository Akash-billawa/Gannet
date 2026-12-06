using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Overrides;

namespace Gannet.Core.Linter;

// TASK 0.75 (R2): 10 live rules + 3 forward-reference stubs. Each is pure and
// read-only; no rule mutates engine opts, override store, or torrent state.

public sealed class RemoveControlFileRule : LinterRuleBase
{
    public override string RuleId => "remove-control-file";
    public override LinterSeverity Severity => LinterSeverity.Block;
    public override string Category => "resume-safety";
    public override string[] EvidenceFields => new[] { "current_value" };
    public override string OneTest => "Rule_RemoveControlFileTrue_Blocks";
    public override LinterFinding? Evaluate(LinterContext c)
    {
        var v = c.EngineOptions.TryGetValue("remove-control-file", out var x) ? x : null;
        return v == "true" ? Finding("{\"current_value\":true}", "Turn off remove-control-file (destroys progress-resume)") : null;
    }
}

public sealed class RpcExposureRule : LinterRuleBase
{
    public override string RuleId => "rpc-exposure";
    public override LinterSeverity Severity => LinterSeverity.Block;
    public override string Category => "security";
    public override string[] EvidenceFields => new[] { "rpc_listen_all", "rpc_secret" };
    public override string OneTest => "Rule_RpcListenAllTrue_Blocks";
    public override LinterFinding? Evaluate(LinterContext c)
    {
        var listenAll = c.EngineOptions.TryGetValue("rpc-listen-all", out var a) && a == "true";
        var secret = c.EngineOptions.TryGetValue("rpc-secret", out var s) && !string.IsNullOrWhiteSpace(s);
        if (listenAll && !secret)
            return Finding("{\"rpc_listen_all\":true,\"rpc_secret\":\"missing\"}", "Set a loopback-only bind and a rpc-secret");
        if (listenAll)
            return Finding("{\"rpc_listen_all\":true,\"rpc_secret\":\"[REDACTED]\"}", "Set a rpc-secret", LinterSeverity.Warn);
        return null;
    }
}

public sealed class TrackerIntervalRule : LinterRuleBase
{
    public override string RuleId => "bt-tracker-interval";
    public override LinterSeverity Severity => LinterSeverity.Block;
    public override string Category => "rate-limit";
    public override string[] EvidenceFields => new[] { "value", "opt_in" };
    public override string OneTest => "Rule_TrackerIntervalPositive_Blocks";
    public override LinterFinding? Evaluate(LinterContext c)
    {
        var raw = c.OverrideValues.TryGetValue("bt-tracker-interval", out var v) ? v
            : c.EngineOptions.TryGetValue("bt-tracker-interval", out var e) ? e : "0";
        var positive = double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0;
        return positive && !c.ConfigOptIn
            ? Finding("{\"value\":" + raw + ",\"opt_in\":false}", "Set bt-tracker-interval=0 or opt in via config profile")
            : null;
    }
}

public sealed class StopTimeoutMagnetRule : LinterRuleBase
{
    public override string RuleId => "bt-stop-timeout-magnets";
    public override LinterSeverity Severity => LinterSeverity.Warn;
    public override string Category => "metadata-timeout";
    public override string[] EvidenceFields => new[] { "value", "magnets_active" };
    public override string OneTest => "Rule_StopTimeoutZeroWithMagnetsActive_Warns";
    public override LinterFinding? Evaluate(LinterContext c)
    {
        var raw = c.EngineOptions.TryGetValue("bt-stop-timeout", out var v) ? v : "0";
        return raw == "0" && c.MagnetActive
            ? Finding("{\"value\":0,\"magnets_active\":true}", "Set bt-stop-timeout > 0 so magnets cannot hang")
            : null;
    }
}

public sealed class FallocLegacyFsRule : LinterRuleBase
{
    public override string RuleId => "falloc-legacy-fs";
    public override LinterSeverity Severity => LinterSeverity.Block;
    public override string Category => "filesystem";
    public override string[] EvidenceFields => new[] { "fs_type", "file_allocation" };
    public override string OneTest => "Rule_FallocOnFat32_Blocks";
    public override LinterFinding? Evaluate(LinterContext c)
    {
        var allocation = c.EngineOptions.TryGetValue("file-allocation", out var a) ? a : "none";
        var fs = c.FilesystemType ?? "";
        return allocation == "falloc" && (fs.Equals("FAT32", StringComparison.OrdinalIgnoreCase)
            || fs.Equals("ext3", StringComparison.OrdinalIgnoreCase))
            ? Finding("{\"fs_type\":\"" + fs + "\",\"file_allocation\":\"falloc\"}", "Use prealloc or none on legacy filesystems")
            : null;
    }
}

public sealed class FallocPrivilegeRule : LinterRuleBase
{
    public override string RuleId => "falloc-privilege";
    public override LinterSeverity Severity => LinterSeverity.Warn;
    public override string Category => "filesystem";
    public override string[] EvidenceFields => new[] { "privilege_present", "fs_type" };
    public override string OneTest => "Rule_FallocOnNtfsWithoutPrivilege_Warns";
    public override LinterFinding? Evaluate(LinterContext c)
    {
        var allocation = c.EngineOptions.TryGetValue("file-allocation", out var a) ? a : "none";
        if (allocation != "falloc") return null;
        if (!c.ProbeAvailable)
            return Finding("{\"reason\":\"probe_unavailable\"}", "Privilege probe unavailable; rule deferred", LinterSeverity.Info, true);
        var fs = c.FilesystemType ?? "";
        if (fs.Equals("NTFS", StringComparison.OrdinalIgnoreCase) && !c.PrivilegePresent)
            return Finding("{\"privilege_present\":false,\"fs_type\":\"NTFS\"}", "Grant SeManageVolumePrivilege or use prealloc");
        return null;
    }
}

public sealed class ImplicitSeedRatioRule : LinterRuleBase
{
    public override string RuleId => "implicit-seed-ratio";
    public override LinterSeverity Severity => LinterSeverity.Warn;
    public override string Category => "seed-goal";
    public override string[] EvidenceFields => new[] { "engine_value", "store_value" };
    public override string OneTest => "Rule_SeedRatioEngineDiffersFromStore_Warns";
    public override LinterFinding? Evaluate(LinterContext c)
    {
        var engine = c.EngineOptions.TryGetValue("seed-ratio", out var e) ? e : "1.0";
        var hasExplicit = c.OverrideValues.TryGetValue("seed-ratio", out var s);
        if (!hasExplicit)
            return Finding("{\"engine_value\":\"" + engine + "\",\"store_value\":\"(implicit)\"}",
                "Write seed-ratio explicitly at add (T8)");
        return !string.Equals(engine, s, StringComparison.Ordinal)
            ? Finding("{\"engine_value\":\"" + engine + "\",\"store_value\":\"" + s + "\"}",
                "Write seed-ratio explicitly at add (T8)")
            : null;
    }
}

public sealed class PathApplyIntentRule : LinterRuleBase
{
    public override string RuleId => "path-apply-intent";
    public override LinterSeverity Severity => LinterSeverity.Block;
    public override string Category => "path-safety";
    public override string[] EvidenceFields => new[] { "option", "active" };
    public override string OneTest => "Rule_PathApplyIntentOnActive_Blocks";
    public override LinterFinding? Evaluate(LinterContext c) => c.PathApplyIntentOnActive
        ? Finding("{\"option\":\"dir|out|index-out\",\"active\":true}", "wait_stopped_or_StorageManager_F20")
        : null;
}

public sealed class ValueNormalizationRule : LinterRuleBase
{
    public override string RuleId => "value-normalization";
    public override LinterSeverity Severity => LinterSeverity.Info;
    public override string Category => "receipt";
    public override string[] EvidenceFields => new[] { "requested", "stored" };
    public override string OneTest => "Rule_ValueNormalizationReceipt_Info";
    public override LinterFinding? Evaluate(LinterContext c)
    {
        var normalized = c.Receipts.Where(r => r.Status == "applied_normalized").ToList();
        if (normalized.Count == 0) return null;
        var r = normalized[0];
        return Finding("{\"requested\":\"" + r.Intended + "\",\"stored\":\"" + r.ReadBack + "\"}",
            "Open affected torrent to see the normalized value", LinterSeverity.Info);
    }
}

public sealed class PauseMetadataMagnetRule : LinterRuleBase
{
    public override string RuleId => "pause-metadata-magnet";
    public override LinterSeverity Severity => LinterSeverity.Warn;
    public override string Category => "scanner-precondition";
    public override string[] EvidenceFields => new[] { "pause_metadata", "scanner_enabled" };
    public override string OneTest => "Rule_PauseMetadataFalseWithScannerEnabled_Warns";
    public override LinterFinding? Evaluate(LinterContext c) => c.PauseMetadataFalseOnMagnetAdd && c.ScannerEnabled
        ? Finding("{\"pause_metadata\":false,\"scanner_enabled\":true}", "Set pause-metadata=true for the scanner checkpoint")
        : null;
}

// Forward-reference stubs: visible in the UI as "arrives with Fxx".
public sealed class ForwardStubRule : LinterRuleBase
{
    private readonly string _id; private readonly string _forward;
    public ForwardStubRule(string id, string forward) { _id = id; _forward = forward; }
    public override string RuleId => _id;
    public override LinterSeverity Severity => LinterSeverity.Info;
    public override string Category => "forward-reference";
    public override string[] EvidenceFields => new[] { "reason" };
    public override string OneTest => "Stub_" + _id.Replace('-', '_') + "_ProducesForwardRefFinding";
    public override LinterFinding? Evaluate(LinterContext c)
        => Finding("{\"reason\":\"forward_ref:" + _forward + "\"}", "This check arrives with " + _forward,
            LinterSeverity.Info, true);
}
