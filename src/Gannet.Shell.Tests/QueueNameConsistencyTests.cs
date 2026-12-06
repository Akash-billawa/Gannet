using System.IO;
using System.Windows;
using Gannet.Core.Queues;
using Xunit;

namespace Gannet.Shell.Tests;

public class QueueNameConsistencyTests
{
    private static string ShellSourcePath(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    [Fact]
    public void CanonicalConstants_MatchCoreMainQueue_AndKeepCategoryGeneralSeparate()
    {
        Assert.Equal("Main Queue", QueueNames.MainQueueName);
        Assert.Equal("General", QueueNames.MainQueueKey);
        Assert.Equal("Synchronization queue", QueueNames.SyncQueueName);
        Assert.Equal("Synchronization queue", QueueNames.SyncQueueKey);
        Assert.Equal(WellKnownQueueIds.MainQueueName, QueueNames.MainQueueName);
        Assert.Equal("General", CategoryTaxonomy.General.Name);
    }

    [Theory]
    [InlineData(null, "Main Queue")]
    [InlineData("", "Main Queue")]
    [InlineData("   ", "Main Queue")]
    [InlineData("General", "Main Queue")]
    [InlineData("general", "Main Queue")]
    [InlineData("Main", "Main Queue")]
    [InlineData("main", "Main Queue")]
    [InlineData("Main Queue", "Main Queue")]
    [InlineData("Main queue", "Main Queue")]
    [InlineData("Main download queue", "Main Queue")]
    [InlineData("Synchronization queue", "Synchronization queue")]
    [InlineData("synchronization queue", "Synchronization queue")]
    [InlineData("Sync", "Synchronization queue")]
    [InlineData("sync", "Synchronization queue")]
    [InlineData("Sync Queue", "Synchronization queue")]
    [InlineData("Sync queue", "Synchronization queue")]
    [InlineData("Custom Batch", "Custom Batch")]
    [InlineData("  4K Movies  ", "4K Movies")]
    public void DisplayName_NormalizesBuiltInAliases_AndPreservesCustomQueues(string? input, string expected)
    {
        Assert.Equal(expected, QueueNames.DisplayName(input));
        Assert.Equal(expected, MainWindow.QueueDisplayName(input));
    }

    [Theory]
    [InlineData(null, "General")]
    [InlineData("", "General")]
    [InlineData("   ", "General")]
    [InlineData("General", "General")]
    [InlineData("Main", "General")]
    [InlineData("Main Queue", "General")]
    [InlineData("Main queue", "General")]
    [InlineData("Main download queue", "General")]
    [InlineData("Synchronization queue", "Synchronization queue")]
    [InlineData("Sync", "Synchronization queue")]
    [InlineData("Sync Queue", "Synchronization queue")]
    [InlineData("Sync queue", "Synchronization queue")]
    [InlineData("Custom Batch", "Custom Batch")]
    public void NormalizeKey_PreservesGeneralShellKey_AndMigratesLegacyAliasesOnRead(string? input, string expectedKey)
    {
        Assert.Equal(expectedKey, QueueNames.NormalizeKey(input));
    }

    [Fact]
    public void DownloadRow_AndPersistedDownload_DefaultToGeneralKey_AndDisplayCanonicalNames()
    {
        var row = new DownloadRow();
        Assert.Equal("General", row.Queue);
        Assert.Equal("Main Queue", row.QueueDisplayShort);

        row.Queue = "Synchronization queue";
        Assert.Equal("Synchronization queue", row.Queue);
        Assert.Equal("Synchronization queue", row.QueueDisplayShort);

        row.SetTerminated(DownloadState.Queued);
        Assert.Equal("In Synchronization queue", row.TelemetrySecondaryText);

        row.Queue = "Main download queue";
        Assert.Equal("General", row.Queue);
        Assert.Equal("Main Queue", row.QueueDisplayShort);
        Assert.Equal("In Main Queue", row.TelemetrySecondaryText);

        row.Queue = "User Queue";
        Assert.Equal("User Queue", row.Queue);
        Assert.Equal("User Queue", row.QueueDisplayShort);

        var persisted = new PersistedDownload();
        Assert.Equal("General", persisted.Queue);
        Assert.Equal("General", persisted.Category);
    }

    [Fact]
    public void RailConstruction_UsesCanonicalQueueLabels_PreservesKeys_AndDoesNotCollideWithCategoryGeneral()
    {
        var settings = new AppSettings
        {
            Queues =
            [
                new QueueDefinition { Name = "General" },
                new QueueDefinition { Name = "Synchronization queue", IsPeriodic = true },
                new QueueDefinition { Name = "Main download queue" },
                new QueueDefinition { Name = "Sync Queue", IsPeriodic = true },
                new QueueDefinition { Name = "User ISO Queue" }
            ]
        };

        var queueNav = MainWindow.BuildQueueNavItems(settings);
        Assert.Equal(3, queueNav.Count);

        var main = Assert.Single(queueNav, i => i.Tag == "Q:General");
        Assert.Equal("Main Queue", main.Label);
        Assert.Equal("Main Queue", main.AutomationName);
        Assert.Equal("General", main.QueueName);
        Assert.False(main.IsSync);

        var sync = Assert.Single(queueNav, i => i.Tag == "Q:Synchronization queue");
        Assert.Equal("Synchronization queue", sync.Label);
        Assert.Equal("Synchronization queue", sync.AutomationName);
        Assert.Equal("Synchronization queue", sync.QueueName);
        Assert.True(sync.IsSync);

        var custom = Assert.Single(queueNav, i => i.Tag == "Q:User ISO Queue");
        Assert.Equal("User ISO Queue", custom.Label);
        Assert.Equal("User ISO Queue", custom.QueueName);

        var categoryNav = MainWindow.BuildCategoryNavItems(settings, []);
        var generalCategory = Assert.Single(categoryNav, i => i.Tag == "General");
        Assert.Equal("General", generalCategory.Label);
        Assert.Equal("General", generalCategory.Tag);
    }

    [Fact]
    public void AddUrlQueueOptions_DisplayMainQueueForGeneralKey_AndPreserveKey()
    {
        var settings = new AppSettings
        {
            NamedQueues = ["Main Queue", "Synchronization queue", "Movies"]
        };

        var options = FileInfoDialog.BuildQueueOptions(settings, presetQueue: null);

        Assert.Equal(3, options.Count);
        Assert.Equal("General", options[0].Key);
        Assert.Equal("Main Queue", options[0].Label);
        Assert.Equal("Main Queue", options[0].ToString());

        Assert.Equal("Synchronization queue", options[1].Key);
        Assert.Equal("Synchronization queue", options[1].Label);

        Assert.Equal("Movies", options[2].Key);
        Assert.Equal("Movies", options[2].Label);

        var withAliasPreset = FileInfoDialog.BuildQueueOptions(settings, presetQueue: "Main download queue");
        Assert.Equal(3, withAliasPreset.Count);
        Assert.Equal("General", withAliasPreset[0].Key);
    }

    [Fact]
    public void SourceContracts_UseCanonicalQueueDisplay_WithoutLegacyAliasesOrPersistedRenames()
    {
        var mainWindow = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
        var queueScheduler = File.ReadAllText(ShellSourcePath("QueueScheduler.cs"));
        var schedulerDialog = File.ReadAllText(ShellSourcePath("SchedulerDialog.xaml.cs"));
        var fileInfoDialog = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs"));
        var downloadModels = File.ReadAllText(ShellSourcePath("DownloadModels.cs"));

        Assert.DoesNotContain("CreateQueueNavItem(\"Main\"", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("CreateQueueNavItem(\"Sync\"", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Main download queue", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Main queue\"", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("\"Sync queue\"", mainWindow, StringComparison.Ordinal);

        Assert.DoesNotContain("\"Main download queue\"", queueScheduler, StringComparison.Ordinal);
        Assert.Contains("QueueNames.DisplayName(lane)", queueScheduler, StringComparison.Ordinal);

        Assert.Contains("MainWindow.QueueDisplayName(Def.Name)", schedulerDialog, StringComparison.Ordinal);
        Assert.Contains("QueueNames.MainQueueKey", schedulerDialog, StringComparison.Ordinal);

        Assert.Contains("QueueBox.DisplayMemberPath = nameof(QueueLaneOption.Label);", fileInfoDialog, StringComparison.Ordinal);
        Assert.Contains("QueueBox.SelectedValuePath = nameof(QueueLaneOption.Key);", fileInfoDialog, StringComparison.Ordinal);
        Assert.Contains("string Queue = \"General\"", fileInfoDialog, StringComparison.Ordinal);

        Assert.DoesNotContain("\"Sync Queue\"", downloadModels, StringComparison.Ordinal);
        Assert.Contains("public string Queue { get; set; } = \"General\";", downloadModels, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveQueueLane_PrefersRowThenQueueThenCategory_AndFallsBackToMain()
    {
        var row = new DownloadRow { Queue = "Movies" };
        var queue = new NavigationItem { IsQueue = true, QueueName = "Synchronization queue" };
        var category = new NavigationItem { IsQueue = true, QueueName = "Music" };

        Assert.Equal("Movies", MainWindow.ResolveQueueLane(row, queue, category));
        Assert.Equal("Synchronization queue", MainWindow.ResolveQueueLane(null, queue, category));
        Assert.Equal("Music", MainWindow.ResolveQueueLane(null, null, category));
        Assert.Equal(QueueNames.MainQueueKey, MainWindow.ResolveQueueLane(null, null, null));
    }
}
