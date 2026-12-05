using System.Text.Json;
using Gannet.Core.Models;

namespace Gannet.Core.Tests;

public class SoundSettingsTests
{
    [Fact]
    public void Defaults_DisableAllEvents()
    {
        var settings = new SoundSettings();

        SoundEventSetting[] events =
        [
            settings.DownloadComplete,
            settings.DownloadFailed,
            settings.DownloadStarted,
            settings.DownloadPaused,
            settings.DownloadResumed,
            settings.QueueStarted,
            settings.QueueStopped
        ];

        Assert.All(events, setting =>
        {
            Assert.False(setting.Enabled);
            Assert.Equal("", setting.SoundPath);
        });
    }

    [Fact]
    public void JsonRoundTripsAllSevenEvents()
    {
        var settings = new SoundSettings
        {
            DownloadComplete = new SoundEventSetting { Enabled = true, SoundPath = @"C:\sounds\complete.wav" },
            DownloadFailed = new SoundEventSetting { Enabled = true, SoundPath = @"C:\sounds\failed.wav" },
            DownloadStarted = new SoundEventSetting { Enabled = true, SoundPath = @"C:\sounds\started.wav" },
            DownloadPaused = new SoundEventSetting { Enabled = true, SoundPath = @"C:\sounds\paused.wav" },
            DownloadResumed = new SoundEventSetting { Enabled = true, SoundPath = @"C:\sounds\resumed.wav" },
            QueueStarted = new SoundEventSetting { Enabled = true, SoundPath = @"C:\sounds\queue-start.wav" },
            QueueStopped = new SoundEventSetting { Enabled = true, SoundPath = @"C:\sounds\queue-stop.wav" }
        };

        var restored = JsonSerializer.Deserialize<SoundSettings>(JsonSerializer.Serialize(settings));

        Assert.NotNull(restored);
        Assert.True(restored!.DownloadStarted.Enabled);
        Assert.Equal(@"C:\sounds\started.wav", restored.DownloadStarted.SoundPath);
        Assert.True(restored.DownloadPaused.Enabled);
        Assert.Equal(@"C:\sounds\paused.wav", restored.DownloadPaused.SoundPath);
        Assert.True(restored.DownloadResumed.Enabled);
        Assert.Equal(@"C:\sounds\resumed.wav", restored.DownloadResumed.SoundPath);
        Assert.True(restored.DownloadComplete.Enabled);
        Assert.Equal(@"C:\sounds\complete.wav", restored.DownloadComplete.SoundPath);
        Assert.True(restored.QueueStarted.Enabled);
        Assert.True(restored.QueueStopped.Enabled);
    }

    [Fact]
    public void LegacyJsonKeepsNewEventsDisabled()
    {
        const string legacy = """
            {
              "DownloadComplete": { "Enabled": true, "SoundPath": "C:\\sounds\\complete.wav" },
              "DownloadFailed": { "Enabled": true, "SoundPath": "" },
              "QueueStarted": { "Enabled": false, "SoundPath": "" },
              "QueueStopped": { "Enabled": true, "SoundPath": "C:\\sounds\\queue-stop.wav" }
            }
            """;

        var restored = JsonSerializer.Deserialize<SoundSettings>(legacy);

        Assert.NotNull(restored);
        Assert.True(restored!.DownloadComplete.Enabled);
        Assert.Equal(@"C:\sounds\complete.wav", restored.DownloadComplete.SoundPath);
        Assert.True(restored.DownloadFailed.Enabled);
        Assert.True(restored.QueueStopped.Enabled);
        Assert.False(restored.DownloadStarted.Enabled);
        Assert.False(restored.DownloadPaused.Enabled);
        Assert.False(restored.DownloadResumed.Enabled);
        Assert.Equal("", restored.DownloadStarted.SoundPath);
        Assert.Equal("", restored.DownloadPaused.SoundPath);
        Assert.Equal("", restored.DownloadResumed.SoundPath);
    }
}
