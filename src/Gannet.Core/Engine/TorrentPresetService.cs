namespace Gannet.Core.Engine;

// TASK 0.50 (Feature F9 / B1, spec pages 9, 12-13, 16, 19, 24, 26 - "5 Presets &
// Line-Speed Mbit/s field"): the single source of truth for the five preset
// bundles, the 80/50/20% line-speed math, and the "<Preset>, modified"
// detection + reset behaviour. Pure, deterministic, never throws.
//
// Rules (spec):
//   * Presets write ONLY their covered Live + New-torrents fields; NEVER ports,
//     DHT, the adapter binding, trackers, paths, file allocation, detach-seed,
//     or any destructive option.
//   * Line speed 0 (unset) => every percentage-based limit is Unlimited (0).
//     Line speed > 0 => KB/s caps computed via whole-KB rounding so the
//     preset round-trip through the KB/s textboxes is byte-identical and
//     never flickers a false "modified" state.
//   * Default preset's canonical values == factory defaults so the golden
//     per-job option maps stay byte-identical.
//   * Private-torrents seeding for the Private trackers preset round-trips
//     through TorrentOptionBuilder (isPrivate=true) with PrivateSeedGoal /
//     PrivateSeedRatio.
//
// "MaxConcurrentTorrents" covers the existing ConcurrentTorrents field. Its
// per-preset handling is documented: Default/Fast/PrivateTrackers/Seeder keep
// the caller-supplied baseline (factory "3" default; the UI passes the
// working value so presets never stomp a user's concurrent count, per the
// Page-12 "Today's value" cells); Background explicitly sets 1.
public static class TorrentPresetService
{
    public const int FactoryConcurrentTorrentsDefault = 3;

    // TASK 0.67: spec page 12 "Presets", bullet 6 - a preset switch never
    // touches an Engine-restart setting. When the Seeder preset is selected
    // while seeding-detach (--bt-detach-seed-only) is off, the page asks about
    // that one setting SEPARATELY. This pure helper only DESCRIBES the ask; it
    // never mutates the settings (the UI performs the opt-in explicitly).
    public sealed record PresetCompanionRecommendation(
        string SettingKey, string PromptMessage, string ActionLabel);

    public static PresetCompanionRecommendation? GetCompanionRecommendation(
        TorrentPresetKind preset, TorrentSettings? currentSettings)
    {
        if (currentSettings is null) return null;
        if (preset != TorrentPresetKind.Seeder || currentSettings.SeedingDoesNotUseQueueSlot)
            return null;
        return new PresetCompanionRecommendation(
            nameof(TorrentSettings.SeedingDoesNotUseQueueSlot),
            "The Seeder preset works best with \u201cSeeding does not use a queue slot\u201d enabled (requires an engine restart). Turn it on?",
            "Turn on");
    }

    // ---- Public display names & status labels ------------------------------

    public static string PresetName(TorrentPresetKind kind) => kind switch
    {
        TorrentPresetKind.Default => "Default",
        TorrentPresetKind.Fast => "Fast",
        TorrentPresetKind.PrivateTrackers => "Private trackers",
        TorrentPresetKind.Seeder => "Seeder",
        TorrentPresetKind.Background => "Background",
        _ => "Default"
    };

    public static string FormatPresetDisplayStatus(TorrentSettings current)
        => IsPresetModified(current)
            ? PresetName(current.SelectedPreset) + ", modified"
            : PresetName(current.SelectedPreset);

    // ---- Line-speed math (Page 13) -----------------------------------------

    // Returns the whole-KB/s-rounded byte count for `percent`% of
    // `lineSpeedMbps` Mbit/s. 0 when either input is <= 0.
    //   100 Mbit/s: 80% -> 9 766 KB/s (10 000 384 B), 50% -> 6 104 KB/s (6 250 496 B),
    //               20% -> 2 441 KB/s (2 499 584 B).
    public static long ComputeLimitBytesFromLineSpeed(double lineSpeedMbps, int percent)
    {
        if (lineSpeedMbps <= 0 || percent <= 0) return 0;
        // 1 Mbit/s = 1,000,000 bits/s = 125,000 bytes/s (spec).
        var bytesPerSecond = lineSpeedMbps * 125_000.0 * (percent / 100.0);
        var kbPerSecond = (int)Math.Round(bytesPerSecond / 1024.0, MidpointRounding.AwayFromZero);
        if (kbPerSecond < 1) kbPerSecond = 1;
        return (long)kbPerSecond * 1024L;
    }

    // ---- Preset application --------------------------------------------------

    // Applies the preset's covered values to `target`.
    // Mutates ONLY: SeedGoal, SeedRatio, SeedTimeMinutes,
    //               PrivateSeedGoal, PrivateSeedRatio,
    //               MaxPeersPerTorrent, RequestPeerSpeedLimitKbps,
    //               OverallUploadLimitBytes, OverallDownloadLimitBytes,
    //               ConcurrentTorrents, StallTimeoutSeconds.
    // Never touches ports, DHT, the adapter binding, trackers, paths, file
    // allocation, DetachSeedOnly or any destructive option.
    public static TorrentSettings ApplyPreset(
        TorrentSettings target,
        TorrentPresetKind preset,
        int lineSpeedMbps,
        int baselineConcurrentTorrents = FactoryConcurrentTorrentsDefault)
    {
        ArgumentNullException.ThrowIfNull(target);
        target.LineSpeedMbps = Math.Max(0, lineSpeedMbps);
        target.SelectedPreset = preset;
        var keepConcurrent = Math.Max(0, baselineConcurrentTorrents);
        switch (preset)
        {
            case TorrentPresetKind.Default:
                ApplyCommon(target, concurrentTorrents: keepConcurrent);
                target.SeedGoal = TorrentSeedGoalMode.NoSeed;
                target.PrivateSeedGoal = TorrentSeedGoalMode.NoSeed;
                break;

            case TorrentPresetKind.Fast:
                ApplyCommon(target, concurrentTorrents: keepConcurrent);
                target.SeedGoal = TorrentSeedGoalMode.NoSeed;
                target.PrivateSeedGoal = TorrentSeedGoalMode.NoSeed;
                target.MaxPeersPerTorrent = 100;
                target.RequestPeerSpeedLimitKbps = 10240; // 10 MB/s
                target.OverallUploadLimitBytes = ComputeLimitBytesFromLineSpeed(lineSpeedMbps, 80);
                target.OverallDownloadLimitBytes = 0;
                break;

            case TorrentPresetKind.PrivateTrackers:
                ApplyCommon(target, concurrentTorrents: keepConcurrent);
                target.SeedGoal = TorrentSeedGoalMode.NoSeed;      // public: Don't seed
                target.PrivateSeedGoal = TorrentSeedGoalMode.UntilRatio;
                target.PrivateSeedRatio = 1.0;                       // private: ratio 1.0
                target.OverallUploadLimitBytes = ComputeLimitBytesFromLineSpeed(lineSpeedMbps, 80);
                target.OverallDownloadLimitBytes = 0;
                break;

            case TorrentPresetKind.Seeder:
                ApplyCommon(target, concurrentTorrents: keepConcurrent);
                target.SeedGoal = TorrentSeedGoalMode.RatioOrMinutes;
                target.SeedRatio = 2.0;
                target.SeedTimeMinutes = 4320;                       // 3 days
                target.PrivateSeedGoal = TorrentSeedGoalMode.RatioOrMinutes;
                target.PrivateSeedRatio = 2.0;
                target.OverallUploadLimitBytes = ComputeLimitBytesFromLineSpeed(lineSpeedMbps, 80);
                target.OverallDownloadLimitBytes = 0;
                break;

            case TorrentPresetKind.Background:
                ApplyCommon(target, concurrentTorrents: 1);
                target.SeedGoal = TorrentSeedGoalMode.NoSeed;
                target.PrivateSeedGoal = TorrentSeedGoalMode.NoSeed;
                target.MaxPeersPerTorrent = 20;
                target.OverallUploadLimitBytes = ComputeLimitBytesFromLineSpeed(lineSpeedMbps, 20);
                target.OverallDownloadLimitBytes = ComputeLimitBytesFromLineSpeed(lineSpeedMbps, 50);
                target.StallTimeoutSeconds = 1800;                   // 30 minutes
                break;
        }
        return target;
    }

    private static void ApplyCommon(TorrentSettings target, int concurrentTorrents)
    {
        target.MaxPeersPerTorrent = 55;
        target.RequestPeerSpeedLimitKbps = 50;
        target.OverallUploadLimitBytes = 0;
        target.OverallDownloadLimitBytes = 0;
        target.ConcurrentTorrents = concurrentTorrents;
        target.StallTimeoutSeconds = 0;
        target.SeedRatio = 1.0;
        target.SeedTimeMinutes = 0;
        target.PrivateSeedRatio = 1.0;
    }

    // The covered field set used for "<Preset>, modified" comparison.
    // ConcurrentTorrents is included only for Background (canonical 1) — for
    // every other preset the page lets the user keep their own value, per
    // the Page-12 "Today's value" cells.
    public static bool IsPresetModified(TorrentSettings current)
    {
        ArgumentNullException.ThrowIfNull(current);
        var preset = current.SelectedPreset;
        var reference = (TorrentSettings)current.Clone();
        reference.SelectedPreset = preset;
        reference.LineSpeedMbps = current.LineSpeedMbps;
        // Exact same baseline treatment as the interactive apply from the UI:
        // non-Background presets keep the current concurrent value (so it
        // never compares unequal); Background forces 1.
        var baseline = preset == TorrentPresetKind.Background ? 1 : current.ConcurrentTorrents;
        ApplyPreset(reference, preset, current.LineSpeedMbps, baseline);

        bool Same<T>(Func<TorrentSettings, T> get) => EqualityComparer<T>.Default.Equals(get(current), get(reference));
        if (!Same(s => s.SeedGoal) || !Same(s => s.SeedRatio) || !Same(s => s.SeedTimeMinutes)) return true;
        if (!Same(s => s.PrivateSeedGoal) || !Same(s => s.PrivateSeedRatio)) return true;
        if (!Same(s => s.MaxPeersPerTorrent) || !Same(s => s.RequestPeerSpeedLimitKbps)) return true;
        if (!Same(s => s.OverallUploadLimitBytes) || !Same(s => s.OverallDownloadLimitBytes)) return true;
        if (!Same(s => s.StallTimeoutSeconds)) return true;
        if (!Same(s => s.ConcurrentTorrents)) return true;
        return false;
    }
}
