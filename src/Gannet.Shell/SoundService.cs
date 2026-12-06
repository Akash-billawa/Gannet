using System.Collections.Concurrent;
using System.IO;
using System.Media;
using System.Threading.Tasks;
using Gannet.Core.Models;

namespace Gannet.Shell;

/// <summary>
/// Service for playing audio feedback for Gannet events:
/// download complete, download failed, download started, download paused,
/// download resumed, queue started, and queue stopped.
/// If a custom .wav file is set and exists, it plays via SoundPlayer;
/// otherwise falls back to standard Windows system sounds.
/// </summary>
public static class SoundService
{
    private static readonly ConcurrentDictionary<string, long> _lastPlayedTicks = new(StringComparer.OrdinalIgnoreCase);

    public static Action<string>? PlayHook { get; set; }

    public static void Play(SoundEventSetting? setting, SystemSound fallbackSound, string eventName = "")
    {
        if (setting is null || !setting.Enabled) return;

        if (PlayHook is { } hook)
        {
            hook(eventName);
            return;
        }

        // Throttle rapid repeated cues of the same event (e.g. batch download completions) to at most once per 1200ms
        if (!string.IsNullOrEmpty(eventName))
        {
            var now = Environment.TickCount64;
            if (_lastPlayedTicks.TryGetValue(eventName, out var last) && now - last < 1200)
            {
                return;
            }
            _lastPlayedTicks[eventName] = now;
        }

        Task.Run(() =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(setting.SoundPath) && File.Exists(setting.SoundPath))
                {
                    using var player = new SoundPlayer(setting.SoundPath);
                    player.PlaySync();
                    return;
                }
            }
            catch
            {
            }

            try
            {
                fallbackSound.Play();
            }
            catch
            {
            }
        });
    }

    public static void Preview(string? path, SystemSound fallbackSound)
    {
        Task.Run(() =>
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                {
                    using var player = new SoundPlayer(path);
                    player.PlaySync();
                    return;
                }
            }
            catch
            {
            }

            try
            {
                fallbackSound.Play();
            }
            catch
            {
            }
        });
    }
}
