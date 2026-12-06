namespace Gannet.Core.Engine;

// TASK 0.52 (Feature F11 / B3, spec pages 9, 16, 19, 24, 26 OQ-12):
// The single owner of the Speed schedule state machine. Lives in Core so
// the one-minute Main-window timer (and the Settings-Save hook) can drive
// it unchanged, and unit tests can drive it with injected time.
//
// Contract (Page 16 & Page 26): ONE timer evaluates the window; the engine
// receives changeGlobalOption ONLY when the effective pair changed since the
// last accepted push. No per-torrent option is ever touched here.
//
// State:
//   _lastSentPair           - the (dl, ul) pair currently live on the engine,
//                             reset to null on process start (engine fresh).
//   _lastScheduledWindowState - the scheduled evaluation from the previous
//                             tick; a change at a scheduled boundary clears
//                             the manual override.
//   _manualAlternateOverride - user's status-bar toggle; wins over the
//                             schedule until the next scheduled start/end
//                             boundary crossing (spec: manual override is a
//                             one-window override).
public sealed class TorrentSpeedScheduleController
{
    private (long Download, long Upload)? _lastSentPair;
    private bool? _lastScheduledWindowState;
    private bool? _manualAlternateOverride;

    public bool IsAlternateActive { get; private set; }
    public bool? ManualAlternateOverride => _manualAlternateOverride;

    /// <summary>Force the manual override; null restores scheduled behavior.</summary>
    public void SetManualAlternateOverride(bool? value) => _manualAlternateOverride = value;

    /// <summary>Test/seam: clear all remembered state (engine restart, settings reset).</summary>
    public void ResetState()
    {
        _lastSentPair = null;
        _lastScheduledWindowState = null;
        _manualAlternateOverride = null;
        IsAlternateActive = false;
    }

    /// <summary>
    /// Evaluate the window at <paramref name="localNow"/> and push the pair to
    /// the engine iff it changed since the last accepted push. Returns true
    /// when the push was accepted (or nothing needed pushing bilaterally).
    /// <paramref name="force"/> re-pushes the effective pair regardless (used
    /// right after a settings save, which pushes the raw pair itself).
    /// </summary>
    public async Task<bool> EvaluateAsync(
        TorrentSettings settings,
        DateTime localNow,
        Func<long, long, string, Task<bool>> pushGlobalLimitsAsync,
        Action<string>? audit = null,
        string reason = "timer-tick",
        bool force = false)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(pushGlobalLimitsAsync);

        var scheduledActive = TorrentSpeedScheduleEvaluator.IsWindowActive(settings, localNow);

        // Scheduled boundary crossing: drop any manual override so the
        // schedule drives again from the boundary onward.
        if (_lastScheduledWindowState.HasValue && _lastScheduledWindowState.Value != scheduledActive)
            _manualAlternateOverride = null;
        _lastScheduledWindowState = scheduledActive;

        IsAlternateActive = _manualAlternateOverride ?? scheduledActive;
        var pair = TorrentSpeedScheduleEvaluator.ResolveEffectiveOverallLimits(settings, IsAlternateActive);
        var mode = IsAlternateActive ? "alternate" : "normal";

        // Change-only gate (Page 16 & Page 26): no RPC when nothing changed.
        // force=true re-pushes after a settings save (which pushed the raw pair).
        if (!force && _lastSentPair.HasValue && _lastSentPair.Value == pair)
            return true;

        var accepted = await pushGlobalLimitsAsync(pair.DownloadLimitBytes, pair.UploadLimitBytes, mode)
            .ConfigureAwait(false);
        if (accepted)
        {
            _lastSentPair = pair;
            audit?.Invoke($"speed-schedule: mode={mode} dl={pair.DownloadLimitBytes} ul={pair.UploadLimitBytes} reason={reason}");
        }
        return accepted;
    }
}
