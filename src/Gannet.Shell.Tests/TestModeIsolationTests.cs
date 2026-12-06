using System;
using System.IO;
using System.Text.Json;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Shell.Tests;

[CollectionDefinition("TestModeIsolation", DisableParallelization = true)]
public sealed class TestModeIsolationCollection { }

[Collection("TestModeIsolation")]
public sealed class TestModeIsolationTests : IDisposable
{
    private readonly List<string> _cleanupDirs = new();

    public void Dispose()
    {
        foreach (var dir in _cleanupDirs)
        {
            try
            {
                if (Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // Best-effort cleanup of temp test profiles.
            }
        }
    }

    private string TrackDir(string path)
    {
        _cleanupDirs.Add(path);
        return path;
    }

    private static string ShellSourcePath(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private string CreateAuthorizedDirWithoutSentinel(out string runId)
    {
        runId = Guid.NewGuid().ToString("N");
        var dir = Path.Combine(IsolationGuard.AuthorizedTestRoot, runId);
        Directory.CreateDirectory(dir);
        return TrackDir(dir);
    }

    [Fact]
    public void MissingSentinel_FailsClosed()
    {
        var dir = CreateAuthorizedDirWithoutSentinel(out _);

        var ok = IsolationGuard.Validate(dir, out var context, out var diagnostic);

        Assert.False(ok);
        Assert.Null(context);
        Assert.NotNull(diagnostic);
        Assert.Contains("test-run.json", diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InvalidSentinelSchema_FailsClosed()
    {
        var dir = CreateAuthorizedDirWithoutSentinel(out var runId);
        var sentinel = new
        {
            Schema = 999,
            TestMode = "true",
            RunId = runId,
            ProfileRoot = dir,
            DownloadsRoot = Path.Combine(dir, "downloads"),
            MetadataCacheRoot = Path.Combine(dir, "cache", "metadata"),
            SessionsRoot = Path.Combine(dir, "sessions"),
            JournalRoot = Path.Combine(dir, "journal"),
            LogsRoot = Path.Combine(dir, "logs"),
            EvidenceRoot = Path.Combine(dir, "evidence"),
            Harness = "shell-isolation-test",
            CreatedUtc = DateTimeOffset.UtcNow.ToString("o")
        };
        File.WriteAllText(Path.Combine(dir, ProfileRoot.SentinelFileName), JsonSerializer.Serialize(sentinel));

        var ok = IsolationGuard.Validate(dir, out var context, out var diagnostic);

        Assert.False(ok);
        Assert.Null(context);
        Assert.NotNull(diagnostic);
        Assert.Contains("schema", diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InvalidSentinelTestModeFlag_FailsClosed()
    {
        var dir = CreateAuthorizedDirWithoutSentinel(out var runId);
        var sentinel = new
        {
            Schema = ProfileRoot.SentinelSchema,
            TestMode = "false",
            RunId = runId,
            ProfileRoot = dir,
            Harness = "shell-isolation-test",
            CreatedUtc = DateTimeOffset.UtcNow.ToString("o")
        };
        File.WriteAllText(Path.Combine(dir, ProfileRoot.SentinelFileName), JsonSerializer.Serialize(sentinel));

        var ok = IsolationGuard.Validate(dir, out var context, out var diagnostic);

        Assert.False(ok);
        Assert.Null(context);
        Assert.NotNull(diagnostic);
        Assert.Contains("testMode", diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MalformedRunId_FailsClosed()
    {
        var dir = CreateAuthorizedDirWithoutSentinel(out _);
        var sentinel = new
        {
            Schema = ProfileRoot.SentinelSchema,
            TestMode = "true",
            RunId = "not-a-32-hex-run-id",
            ProfileRoot = dir,
            Harness = "shell-isolation-test",
            CreatedUtc = DateTimeOffset.UtcNow.ToString("o")
        };
        File.WriteAllText(Path.Combine(dir, ProfileRoot.SentinelFileName), JsonSerializer.Serialize(sentinel));

        var ok = IsolationGuard.Validate(dir, out var context, out var diagnostic);

        Assert.False(ok);
        Assert.Null(context);
        Assert.NotNull(diagnostic);
        Assert.Contains("runId", diagnostic, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ProfileOutsideAuthorizedRoot_FailsClosed()
    {
        var runId = Guid.NewGuid().ToString("N");
        var outsideDir = TrackDir(Path.Combine(Path.GetTempPath(), "Gannet-Unauthorized-" + runId));
        Directory.CreateDirectory(outsideDir);
        var sentinel = new
        {
            Schema = ProfileRoot.SentinelSchema,
            TestMode = "true",
            RunId = runId,
            ProfileRoot = outsideDir,
            Harness = "shell-isolation-test",
            CreatedUtc = DateTimeOffset.UtcNow.ToString("o")
        };
        File.WriteAllText(Path.Combine(outsideDir, ProfileRoot.SentinelFileName), JsonSerializer.Serialize(sentinel));

        var ok = IsolationGuard.Validate(outsideDir, out var context, out var diagnostic);

        Assert.False(ok);
        Assert.Null(context);
        Assert.NotNull(diagnostic);
    }

    [Fact]
    public void TryEnableFromCommandLine_MissingProfileSwitch_FailsClosed()
    {
        var ok = ProfileRoot.TryEnableFromCommandLine(
            new[] { ProfileRoot.TestModeSwitch },
            out var context,
            out var diagnostic);

        Assert.False(ok);
        Assert.Null(context);
        Assert.NotNull(diagnostic);
        Assert.Contains(ProfileRoot.TestProfileSwitch, diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public void StartupRegistrationService_InTestMode_SuppressesAllRegistryWrites()
    {
        var store = new RecordingStartupStore();
        var service = new StartupRegistrationService(
            store,
            () => @"C:\Users\Example\AppData\Local\Programs\Gannet\app\Gannet.Shell.exe",
            () => @"C:\Users\Example\AppData\Local\Programs\Gannet\app\Gannet.Shell.exe",
            () => true);

        var enableOutcome = service.Apply(true, out var enableDiag);
        var disableOutcome = service.Apply(false, out var disableDiag);

        Assert.Equal(StartupApplyOutcome.TestModeSkipped, enableOutcome);
        Assert.Equal(StartupApplyOutcome.TestModeSkipped, disableOutcome);
        Assert.Equal(string.Empty, enableDiag);
        Assert.Equal(string.Empty, disableDiag);
        Assert.Equal(0, store.ReadCount);
        Assert.Equal(0, store.SetCount);
        Assert.Equal(0, store.RemoveCount);
    }

    [Fact]
    public void ValidTestProfile_RedirectsSettingsDownloadsJournal_EnforcesDestinationGuard_AndBlocksAutostart()
    {
        var runId = Guid.NewGuid().ToString("N");
        var created = IsolationGuard.CreateIsolatedProfile(runId, "shell-isolation-test");
        TrackDir(created.ProfileRoot);

        var ok = ProfileRoot.TryEnableFromCommandLine(
            new[] { ProfileRoot.TestModeSwitch, ProfileRoot.TestProfileSwitch, created.ProfileRoot },
            out var active,
            out var diagnostic);

        Assert.True(ok, diagnostic);
        Assert.NotNull(active);
        Assert.True(ProfileRoot.TestModeEnabled);
        Assert.Equal(created.ProfileRoot, ProfileRoot.Root, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(created.DownloadsRoot, ProfileRoot.DownloadsRoot, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(created.JournalRoot, ProfileRoot.JournalRoot, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(created.SessionsRoot, ProfileRoot.SessionsDirectory, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(created.MetadataCacheRoot, ProfileRoot.MetadataCacheDirectory, StringComparer.OrdinalIgnoreCase);

        // Settings and DefaultDirectory resolve strictly inside the isolated profile.
        Assert.StartsWith(created.ProfileRoot + Path.DirectorySeparatorChar, AppSettings.SettingsFilePath, StringComparison.OrdinalIgnoreCase);
        Assert.False(AppSettings.SettingsFilePath.StartsWith(ProfileRoot.ProductionRoot, StringComparison.OrdinalIgnoreCase));

        var settings = new AppSettings();
        Assert.Equal(created.DownloadsRoot, Path.GetFullPath(settings.DefaultDirectory), StringComparer.OrdinalIgnoreCase);
        settings.Save();

        var savedSettingsPath = Path.Combine(created.ProfileRoot, "settings.json");
        Assert.True(File.Exists(savedSettingsPath));
        Assert.Empty(Directory.GetFiles(created.ProfileRoot, "settings.json.*.tmp"));

        // DestinationGuard allows inside DownloadsRoot and blocks outside/traversal/ADS paths.
        Assert.True(DestinationGuard.ValidateDestination(created.DownloadsRoot, out var okDiag), okDiag);
        Assert.True(DestinationGuard.ValidateDestination(Path.Combine(created.DownloadsRoot, "Documents"), out var subDiag), subDiag);
        Assert.False(DestinationGuard.ValidateDestination(ProfileRoot.ProductionRoot, out _));
        Assert.False(DestinationGuard.ValidateDestination(created.ProfileRoot, out _));
        Assert.False(DestinationGuard.ValidateDestination(created.DownloadsRoot + "-sibling", out _));
        Assert.False(DestinationGuard.ValidateDestination(Path.Combine(created.DownloadsRoot, "..", "escape"), out _));
        Assert.False(DestinationGuard.ValidateDestination(Path.Combine(created.DownloadsRoot, "file.bin:ads"), out _));

        // SettingsService stores and journal resolve inside the isolated profile.
        using (var service = new SettingsService())
        {
            Assert.True(File.Exists(Path.Combine(created.JournalRoot, "observer-journal.db")));
            Assert.True(File.Exists(Path.Combine(created.ProfileRoot, "settings.db")));
            Assert.True(File.Exists(Path.Combine(created.ProfileRoot, "profiles.db")));
        }

        // Autostart registration is a no-op in test mode and logs skip inside the isolated LogsRoot.
        Assert.True(StartupRegistration.TrySetEnabled(true, out var enableErr), enableErr);
        Assert.True(StartupRegistration.TrySetEnabled(false, out var disableErr), disableErr);
        Assert.Equal(string.Empty, enableErr);
        Assert.Equal(string.Empty, disableErr);
        var startupRegLog = Path.Combine(created.LogsRoot, "startup-registration.log");
        Assert.True(File.Exists(startupRegLog));
        Assert.Contains("test mode", File.ReadAllText(startupRegLog), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AppStartup_EnforcesTestIsolationBeforeMutexAndPersistence()
    {
        var appSource = File.ReadAllText(ShellSourcePath("App.xaml.cs"));

        var tryEnableIdx = appSource.IndexOf("ProfileRoot.TryEnableFromCommandLine", StringComparison.Ordinal);
        var destGuardIdx = appSource.IndexOf("DestinationGuard.ValidateDestination", StringComparison.Ordinal);
        var mutexIdx = appSource.IndexOf("AcquireSingleInstance(", StringComparison.Ordinal);
        var persistenceIdx = appSource.IndexOf("InitializePersistenceAsync", StringComparison.Ordinal);

        Assert.True(tryEnableIdx > 0);
        Assert.True(destGuardIdx > tryEnableIdx);
        Assert.True(mutexIdx > destGuardIdx);
        Assert.True(persistenceIdx > mutexIdx);
        Assert.Contains("if (isTestMode)", appSource, StringComparison.Ordinal);
        Assert.Contains(@"Local\Gannet.Test.", appSource, StringComparison.Ordinal);
    }

    private sealed class RecordingStartupStore : IStartupRegistrationStore
    {
        public int ReadCount { get; private set; }
        public int SetCount { get; private set; }
        public int RemoveCount { get; private set; }

        public string? ReadValue()
        {
            ReadCount++;
            return null;
        }

        public bool TrySetValue(string command, out string error)
        {
            SetCount++;
            error = string.Empty;
            return true;
        }

        public bool TryRemoveValue(out string error)
        {
            RemoveCount++;
            error = string.Empty;
            return true;
        }
    }
}
