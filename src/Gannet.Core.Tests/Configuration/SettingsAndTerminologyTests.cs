using System.Reflection;
using Gannet.Core.AppConfiguration;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Configuration;

public class SettingsAndTerminologyTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp3-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task RoundTripsEightSections_AndClampsOutOfRangeValues()
    {
        var root = NewRoot();
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var service = new JsonSettingsService(store);
            var adversarial = AppSettingsModel.Default with
            {
                Downloads = AppSettingsModel.Default.Downloads with { MaxConcurrentDownloads = 999, MaxSegmentsPerDownload = 100 },
                Advanced = AppSettingsModel.Default.Advanced with
                {
                    GrabberRequestsPerSecond = 50, PeriodicSyncMinutes = 1,
                    MaxLogBytes = 999 * 1024 * 1024, MinFreeDiskFloorBytes = 999 * 1024 * 1024
                }
            };
            await store.SaveAsync("settings.json", "settings", 1, adversarial);
            var loaded = await service.LoadAsync();
            Assert.Equal(10, loaded.Downloads.MaxConcurrentDownloads);
            Assert.Equal(16, loaded.Downloads.MaxSegmentsPerDownload);
            Assert.Equal(4, loaded.Advanced.GrabberRequestsPerSecond);
            Assert.Equal(5, loaded.Advanced.PeriodicSyncMinutes);
            Assert.Equal(52_428_800, loaded.Advanced.MaxLogBytes);
            Assert.NotEmpty(service.LastNotices);
            Assert.All(service.LastNotices, n => Assert.False(CanonicalUiTerminology.ContainsBannedInternalJargon(n.UserMessage)));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void SettingsReflection_HasNoSecretTelemetryOrTlsBypass()
    {
        foreach (var type in typeof(AppSettingsModel).Assembly.GetTypes()
                     .Where(t => t.Namespace == "Gannet.Core.AppConfiguration"))
        {
            foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                foreach (var banned in new[] { "Password", "Secret", "Cookie", "IgnoreSsl", "BypassTls", "Telemetry" })
                    Assert.DoesNotContain(banned, property.Name, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void Terminology_IsDistinctAndJargonFree()
    {
        Assert.NotEqual(CanonicalUiTerminology.RemoveFromList, CanonicalUiTerminology.DeleteFile);
        Assert.Equal("Remind Me Later", CanonicalUiTerminology.RemindMeLater);
        Assert.All(CanonicalUiTerminology.Labels.Values,
            value => Assert.False(CanonicalUiTerminology.ContainsBannedInternalJargon(value)));
        Assert.True(CanonicalUiTerminology.ContainsBannedInternalJargon("socket error"));
        Assert.True(CanonicalUiTerminology.ContainsBannedInternalJargon("IPC frame"));
    }
}
