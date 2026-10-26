namespace ReaDM.Core.Models;

/// <summary>
/// Individual sound event configuration (enabled state and custom .wav file path).
/// When SoundPath is empty or missing on disk, the default system sound is played.
/// </summary>
public sealed class SoundEventSetting
{
    public bool Enabled { get; set; }
    public string SoundPath { get; set; } = string.Empty;
}

/// <summary>
/// Sound settings for ReaDM events matching IDM's Options -> Sounds tab:
/// 1. Download complete
/// 2. Download failed
/// 3. Queue processing started
/// 4. Queue processing stopped
/// </summary>
public sealed class SoundSettings
{
    public SoundEventSetting DownloadComplete { get; set; } = new();
    public SoundEventSetting DownloadFailed { get; set; } = new();
    public SoundEventSetting QueueStarted { get; set; } = new();
    public SoundEventSetting QueueStopped { get; set; } = new();
}
