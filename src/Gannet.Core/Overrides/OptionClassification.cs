using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Overrides;

// TASK 0.74 (R0): single source of truth for how every option touched by the
// 25-feature spec may be applied. F7/F9/F11/F20 read this table.
public enum OptionClass
{
    LIVE,             // safe via changeOption on an active download
    RESTART_RESUME,   // non-path; needs restart that resumes from control file (F7)
    RESTART_FRESH,    // dir/out/index-out; NEVER applied to active (T2 / F20)
    ADD_ONLY,         // only takes effect at add time
    UNSUPPORTED
}

public sealed record OptionClassInfo(string Option, OptionClass Class, string ManualRef, string? Forward);

public static class OptionClassification
{
    // The six live per-torrent changeOption options (aria2 manual 1.37.0).
    public static readonly string[] LivePerTorrent =
    {
        "bt-max-peers", "bt-request-peer-speed-limit", "bt-remove-unselected-file",
        "force-save", "max-download-limit", "max-upload-limit"
    };

    // Live global list (F7 forward) - the six plus their global counterparts;
    // explicitly excludes checksum/index-out/out/pause/select-file.
    public static readonly string[] LiveGlobal =
    {
        "bt-max-peers", "bt-request-peer-speed-limit", "bt-remove-unselected-file", "force-save",
        "max-download-limit", "max-upload-limit", "max-overall-download-limit", "max-overall-upload-limit",
        "max-concurrent-downloads", "bt-tracker-timeout", "bt-tracker-connect-timeout", "disk-cache"
    };

    public static readonly string[] RestartFresh = { "dir", "out", "index-out" };

    public static readonly string[] AddOnly =
    {
        "follow-torrent", "bt-save-metadata", "pause-metadata", "bt-stop-timeout",
        "bt-load-saved-metadata", "bt-metadata-only", "seed-ratio", "seed-time",
        "enable-dht", "enable-dht6", "enable-peer-exchange", "bt-enable-lpd",
        "check-integrity", "select-file", "bt-exclude-tracker", "file-allocation"
    };

    // TASK 0.78 (F7 / P-78-06): global options that changeGlobalOption does NOT
    // affect on running downloads — they apply to new downloads only. The UI
    // shows "applies to new downloads" for these. (aria2 1.37.0 manual.)
    public static readonly string[] NonLiveGlobal =
    {
        "checksum", "pause", "select-file", "bt-stop-timeout",
        "file-allocation", "follow-torrent"
    };

    // TASK 0.78 (F7 / R0): the complete set of global option keys the engine
    // exposes via aria2.getGlobalOption (1.37.0). The table must classify every
    // one of them; unknown keys fall back to new-downloads-only, never LIVE —
    // so a future aria2 option cannot silently be treated as a live mutation.
    public static readonly string[] AllGlobalOptions =
    {
        "allow-overwrite","allow-piece-length-change","always-resume","async-dns",
        "auto-file-renaming","auto-save-interval","bt-enable-lpd","bt-exclude-tracker",
        "bt-external-ip","bt-force-encryption","bt-hash-check-seed","bt-load-saved-metadata",
        "bt-max-open-files","bt-max-peers","bt-metadata-only","bt-min-crypto-level",
        "bt-prioritize-piece","bt-remove-unselected-file","bt-request-peer-speed-limit",
        "bt-require-crypto","bt-save-metadata","bt-seed-unverified","bt-stop-timeout",
        "bt-tracker","bt-tracker-connect-timeout","bt-tracker-interval","bt-tracker-timeout",
        "check-integrity","checksum","conditional-download","connect-timeout","continue",
        "dht-entry-point","dht-entry-point6","dht-file-path","dht-file-path6","dht-listen-port",
        "dht-message-timeout","dir","disk-cache","disable-ipv6","dns-timeout","enable-dht",
        "enable-dht6","enable-http-keep-alive","enable-http-pipelining","enable-peer-exchange",
        "event-poll","file-allocation","follow-torrent","force-save","ftp-proxy","ftp-proxy-passwd",
        "ftp-proxy-user","ftp-reuse-connection","ftp-type","hash-check-only","header",
        "http-accept-gzip","http-auth-challenge","http-no-cache","http-proxy","http-proxy-passwd",
        "http-proxy-user","http-timeout","https-proxy","https-proxy-passwd","https-proxy-user",
        "index-out","listen-port","lowest-speed-limit","max-concurrent-downloads",
        "max-connection-per-server","max-download-limit","max-download-result","max-file-not-found",
        "max-mmap-limit","max-overall-download-limit","max-overall-upload-limit","max-resume-failure-tries",
        "max-seeders","max-save-metadata","max-tries","max-upload-limit","min-split-size",
        "netrc-path","no-file-allocation-limit","no-netrc","no-proxy","out","override",
        "parameterized-uri","pause","pause-metadata","peer-agent","peer-id-prefix","proxy-method",
        "realtime-chunk-checksum","referer","remote-time","remove-control-file","retry-wait",
        "rpc-listen-interface","rpc-listen-port","rpc-max-request-size","rpc-save-upload-metadata",
        "rpc-secret","seed-ratio","seed-time","select-file","split","ssh-host-key-md",
        "start-after","stop-after","stream-piece-selector","timeout","truncate-same-name",
        "uri-selector","user-agent","watch-process-interval"
    };

    // A global option is LIVE only if it is on the live-global list AND not on
    // the non-live exception list. Everything else is new-downloads-only.
    public static OptionClass ClassifyGlobal(string option)
    {
        // Path options are RESTART_FRESH first (T2 trap) — never LIVE or ADD_ONLY.
        if (RestartFresh.Contains(option, StringComparer.Ordinal)) return OptionClass.RESTART_FRESH;
        if (NonLiveGlobal.Contains(option, StringComparer.Ordinal)) return OptionClass.ADD_ONLY;
        if (LiveGlobal.Contains(option, StringComparer.Ordinal)) return OptionClass.LIVE;
        if (Info(option).Class == OptionClass.RESTART_RESUME) return OptionClass.RESTART_RESUME;
        return OptionClass.ADD_ONLY; // safe default: never treat an unknown/global option as LIVE
    }

    public static OptionClass Classify(string option)
        => Map.TryGetValue(option, out var i) ? i.Class : OptionClass.UNSUPPORTED;

    public static OptionClassInfo Info(string option)
        => Map.TryGetValue(option, out var i) ? i
            : new OptionClassInfo(option, OptionClass.UNSUPPORTED, "manual:unknown", "F7");

    public static IReadOnlyCollection<OptionClassInfo> All => Map.Values;

    // Every option named across the 25-feature option surface.
    // Initialized AFTER the arrays above (static field order matters).
    private static readonly Dictionary<string, OptionClassInfo> Map = Build();

    public static readonly string[] AllFeatureOptions =
    {
        "bt-max-peers","bt-request-peer-speed-limit","bt-remove-unselected-file","force-save",
        "max-download-limit","max-upload-limit","max-overall-download-limit","max-overall-upload-limit",
        "max-concurrent-downloads","bt-tracker-timeout","bt-tracker-connect-timeout","disk-cache",
        "dir","out","index-out","follow-torrent","bt-save-metadata","pause-metadata",
        "bt-stop-timeout","bt-load-saved-metadata","bt-metadata-only","seed-ratio","seed-time",
        "enable-dht","enable-dht6","enable-peer-exchange","bt-enable-lpd","check-integrity",
        "select-file","bt-tracker","bt-exclude-tracker","file-allocation","bt-tracker-interval",
        "listen-port","dht-listen-port","interface","disable-ipv6","bt-require-crypto",
        "bt-min-crypto-level","bt-prioritize-piece","bt-detach-seed-only","auto-save-interval"
    };

    private static Dictionary<string, OptionClassInfo> Build()
    {
        var map = new Dictionary<string, OptionClassInfo>(StringComparer.Ordinal);
        foreach (var o in LivePerTorrent)
            map[o] = new(o, OptionClass.LIVE, "aria2 manual 1.37.0: changeOption (per torrent)", null);
        foreach (var o in LiveGlobal)
            if (!map.ContainsKey(o)) map[o] = new(o, OptionClass.LIVE, "aria2 manual 1.37.0: changeGlobalOption", "F7");
        foreach (var o in RestartFresh)
            map[o] = new(o, OptionClass.RESTART_FRESH, "T2 field report: path option restarts download", "F20");
        foreach (var o in AddOnly)
            map[o] = new(o, OptionClass.ADD_ONLY, "aria2 manual: add-time option", null);
        var nonPathChangeable = new[] { "bt-tracker", "bt-tracker-interval", "listen-port", "dht-listen-port", "interface",
            "disable-ipv6", "bt-require-crypto", "bt-min-crypto-level", "bt-prioritize-piece",
            "bt-detach-seed-only", "auto-save-interval" };
        foreach (var o in nonPathChangeable)
            map[o] = new(o, OptionClass.RESTART_RESUME, "aria2 >=1.36.0 accepts on active, restart to apply", "F7");
        return map;
    }
}
