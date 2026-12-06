using System.Collections.Generic;
using System.IO;

namespace Gannet.Core.Engine;

// TASK 0.57 (Feature F16 / C1, spec - "Separate Torrent Engine Process",
// Page 20/24): the role-defining arguments for the dedicated non-torrent
// HTTP engine (Slot 2). The shared engine launcher (Aria2Engine.StartAsync)
// already supplies the base RPC flags (--enable-rpc=true
// --rpc-listen-all=false --rpc-listen-port=<portB> --rpc-secret=<secretB>)
// with the port + secret passed in Aria2EngineOptions; this builder adds
// ONLY the role-defining flags so the two aria2c children can coexist with
// zero collision: no BitTorrent ports (6881-6999), no DHT state, no LPD, no
// peer exchange, distinct session file.
//
// Contract constraints (spec): explicit --enable-dht=false,
// --enable-dht6=false, --bt-enable-lpd=false, --enable-peer-exchange=false,
// and its own session file <profile>\sessions\http-engine.session. Never
// passed: --listen-port / --dht-listen-port (would collide with the
// torrent slot's binding) or anything touching dht.dat / dht6.dat.
public static class HttpEngineStartupOptions
{
    public const string HttpSessionFileName = "http-engine.session";
    public const string TorrentSessionFileName = "torrent-engine.session";

    /// <summary>The role-specific session file name.</summary>
    public static string SessionFileName(Aria2EngineRole role)
        => role == Aria2EngineRole.Http ? HttpSessionFileName : TorrentSessionFileName;

    /// <summary>Full path to the session file for <paramref name="role"/>.</summary>
    public static string SessionFilePath(string profileRoot, Aria2EngineRole role)
        => Path.Combine(profileRoot, "sessions", SessionFileName(role));

    /// <summary>
    /// Build the role-defining argument list for the HTTP engine. Never
    /// throws: an empty session path is tolerated (spawn-time failure is
    /// the caller's domain).
    /// </summary>
    public static IReadOnlyList<string> Build(string sessionFilePath, string? interfaceOverride = null)
    {
        var session = (sessionFilePath ?? string.Empty).Replace('\\', '/');
        var args = new List<string>
        {
            "--enable-dht=false",
            "--enable-dht6=false",
            "--bt-enable-lpd=false",
            "--enable-peer-exchange=false",
            "--pause=true",
            "--save-session=" + session
        };
        if (!string.IsNullOrWhiteSpace(interfaceOverride))
        {
            args.Add("--interface=" + interfaceOverride!.Trim());
        }
        return args;
    }
}
