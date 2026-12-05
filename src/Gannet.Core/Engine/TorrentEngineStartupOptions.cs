namespace Gannet.Core.Engine;

// TASK 0.42 (Feature F1 / A1): deterministic aria2 launch arguments for the
// Engine-restart-scope torrent settings. Pure function: identical inputs
// produce identical arguments, so the startup command line is golden-testable
// and "what the running engine was started with" is fully determined by the
// persisted TorrentSettings snapshot captured at launch.
//
// Argument order is stable: ports first, then DHT/IPv6, disk/session tuning,
// queue semantics, interface, DHT routing tables. Flags are always emitted
// (never conditional on "default") so the command line is a faithful mirror
// of the settings the user saved - e.g. --disable-ipv6=false is passed as
// such; values are never silently guessed.
public static class TorrentEngineStartupOptions
{
    public static IReadOnlyList<string> Build(TorrentSettings settings, string? effectiveInterfaceOverride = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var args = new List<string>(16);

        // Ports. Range mode publishes both TCP and UDP port ranges; Fixed mode
        // publishes the single configured TCP and UDP ports.
        if (settings.PortMode == TorrentPortMode.Fixed)
        {
            args.Add($"--listen-port={settings.FixedTcpPort}");
            args.Add($"--dht-listen-port={settings.FixedUdpPort}");
        }
        else
        {
            var min = Math.Clamp(settings.ListenPortMin, 1024, 65535);
            var max = Math.Clamp(settings.ListenPortMax, min, 65535);
            args.Add($"--listen-port={min}-{max}");
            args.Add($"--dht-listen-port={min}-{max}");
        }

        args.Add($"--enable-dht={Bool(settings.EnableDht)}");
        args.Add($"--enable-dht6={Bool(settings.EnableDht6)}");
        args.Add($"--disable-ipv6={Bool(settings.DisableIpv6)}");
        args.Add($"--disk-cache={Math.Max(0, settings.DiskCacheMegabytes)}M");
        args.Add($"--auto-save-interval={Math.Clamp(settings.ControlFileSaveIntervalSeconds, 0, 600)}");
        args.Add($"--bt-detach-seed-only={Bool(settings.SeedDetachFromQueue)}");

        // Interface. A resolved effective IP (carefully corrected by the F8
        // adapter guard at spawn/restart time, e.g. after a VPN re-assigned the
        // tunnel's address) wins over the persisted raw BindInterface string.
        var interfaceValue = !string.IsNullOrWhiteSpace(effectiveInterfaceOverride)
            ? effectiveInterfaceOverride.Trim()
            : settings.BindInterface.Trim();
        if (interfaceValue.Length > 0)
        {
            args.Add($"--interface={interfaceValue}");
        }

        // TASK 0.44 (Feature F3 / A3): the DHT routing-table files are ALWAYS
        // resolved and always emitted - blank resolves to the profile defaults
        // (<profileRoot>\dht.dat / dht6.dat); a directory resolves to
        // <dir>\dht.dat / <dir>\dht6.dat; a file path resolves to itself and
        // the same path with "6" before the extension. Never aria2's implicit
        // $HOME/$XDG_CACHE_HOME location.
        var (dhtPath4, dhtPath6) = TorrentStoragePathResolver.ResolveDhtFilePaths(
            settings.DhtRoutingTableFile, ProfileRoot.Root);
        args.Add($"--dht-file-path={dhtPath4}");
        args.Add($"--dht-file-path6={dhtPath6}");

        return args;
    }

    private static string Bool(bool value) => value ? "true" : "false";
}
