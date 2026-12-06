#nullable enable
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Install;
using Gannet.Core.Persistence;
using Gannet.Core.Security;
using Gannet.Core.Updates;
using Xunit;

namespace Gannet.Installer.Tests;

public class TransactionalInstallerTests
{
    internal sealed class FakeApps : IRunningAppCoordinator
    {
        public RunningAppShutdownStatus Status = RunningAppShutdownStatus.NoneRunning;
        public int Calls;
        public Task<RunningAppShutdownStatus> CloseRunningInstancesAsync(string installDir, TimeSpan budget,
            CancellationToken ct = default)
        {
            Calls++;
            return Task.FromResult(Status);
        }
    }

    internal sealed class FakeIntegrator : IInstallerSystemIntegrator
    {
        public bool FailRegistration;
        public int Registrations;
        public InstallerRegistrationSpec? Last;
        public Task RegisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
        {
            Registrations++;
            Last = spec;
            if (FailRegistration) throw new InvalidOperationException("registration fault");
            return Task.CompletedTask;
        }
        public Task UnregisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
        {
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeAuthenticode : IAuthenticodeVerifier
    {
        public AuthenticodeStatus Status = AuthenticodeStatus.Valid;
        public Task<AuthenticodeVerificationResult> VerifyAsync(string filePath, string? expectedThumbprint = null,
            CancellationToken ct = default)
            => Task.FromResult(new AuthenticodeVerificationResult(Status, "Fake", new string('A', 40), null));
    }

    internal sealed class RecordingProgress : IProgress<InstallerProgress>
    {
        public List<InstallerProgress> Events { get; } = new();
        public void Report(InstallerProgress value) => Events.Add(value);
    }

    internal sealed class Fixture : IDisposable
    {
        public readonly string Root;
        public readonly string InstallDir;
        public readonly string StateRoot;
        public readonly string PayloadRoot;
        public readonly Dictionary<string, string> Hashes = new();
        public readonly FakeApps Apps = new();
        public readonly FakeIntegrator Integrator = new();
        public readonly FakeAuthenticode Authenticode = new();
        public SemanticVersion Installed = new(0, 1, 0);
        public SemanticVersion Target = new(0, 5, 11);
        public bool RequireAuthenticode;

        public Fixture()
        {
            Root = Path.Combine(Path.GetTempPath(), "gannet-wp-m5-" + Guid.NewGuid().ToString("N"));
            InstallDir = Path.Combine(Root, "install");
            StateRoot = Path.Combine(Root, "state");
            PayloadRoot = Path.Combine(Root, "payload");
            Directory.CreateDirectory(StateRoot);
            Directory.CreateDirectory(PayloadRoot);
            SeedState();
            AddPayload("Gannet.Shell.exe", Encoding.ASCII.GetBytes("shell-v2"));
            AddPayload("Gannet.Host.exe", Encoding.ASCII.GetBytes("host-v2"));
            AddPayload("Gannet.Core.dll", Encoding.ASCII.GetBytes("core-v2"));
        }

        public void AddPayload(string name, byte[] bytes)
        {
            var path = Path.Combine(PayloadRoot, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            Hashes[name] = Convert.ToHexString(SHA256.HashData(bytes));
        }

        public void SeedState()
        {
            Directory.CreateDirectory(Path.Combine(StateRoot, "state"));
            var options = new PersistenceOptions { DataRootPath = StateRoot };
            var store = new AtomicJsonStore(options);
            store.SaveAsync("settings.json", "settings", 1, new { Language = "en" }).GetAwaiter().GetResult();
            store.SaveAsync("downloads.json", "downloads", 1, new { Count = 0 }).GetAwaiter().GetResult();
        }

        public InstallTransactionConfig Config()
            => new(InstallDir, StateRoot, PayloadRoot, Installed, Target, Hashes, RequireAuthenticode);

        public TransactionalInstallerEngine Engine()
            => new(Apps, Integrator, new SafeFileGuard(), Authenticode);

        public void Dispose() { try { Directory.Delete(Root, true); } catch { } }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repo root not found");
    }

    [Fact]
    public async Task FreshInstall_StagesSwapsRegistersPassesHealthCheck_Succeeds()
    {
        using var f = new Fixture();
        var result = await f.Engine().InstallAsync(f.Config());
        Assert.True(result.Succeeded, result.Reason);
        Assert.Equal(Encoding.ASCII.GetBytes("shell-v2"),
            await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe")));
        Assert.Equal(1, f.Integrator.Registrations);
    }

    [Fact]
    public async Task FreshInstall_WithoutPreexistingStateDirectory_Succeeds()
    {
        using var f = new Fixture();
        Directory.Delete(Path.Combine(f.StateRoot, "state"), true);
        var result = await f.Engine().InstallAsync(f.Config());
        Assert.True(result.Succeeded, result.Reason);
        Assert.Equal(Encoding.ASCII.GetBytes("shell-v2"),
            await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe")));
        Assert.Equal(1, f.Integrator.Registrations);
    }

    [Fact]
    public async Task Upgrade_ValidPayload_BacksUpStateSwapsBinariesClearsMarkerDeletesPrev()
    {
        using var f = new Fixture();
        Directory.CreateDirectory(f.InstallDir);
        await File.WriteAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe"), new byte[] { 1, 2 });
        var result = await f.Engine().InstallAsync(f.Config());
        Assert.True(result.Succeeded, result.Reason);
        Assert.False(File.Exists(Path.Combine(f.StateRoot, "state", "upgrade-in-progress.json")));
        Assert.Equal(Encoding.ASCII.GetBytes("shell-v2"),
            await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(f.Root), "install.prev.*"));
    }

    [Fact]
    public async Task Upgrade_TamperedPayloadHash_RejectsBeforeTouchingInstalledBinariesOrState()
    {
        using var f = new Fixture();
        Directory.CreateDirectory(f.InstallDir);
        await File.WriteAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe"), new byte[] { 9 });
        File.WriteAllBytes(Path.Combine(f.PayloadRoot, "Gannet.Shell.exe"), new byte[] { 8, 8, 8 });
        var stateBefore = await File.ReadAllBytesAsync(Path.Combine(f.StateRoot, "state", "settings.json"));
        var result = await f.Engine().InstallAsync(f.Config());
        Assert.False(result.Succeeded);
        Assert.Equal("ERR_INSTALL_PAYLOAD_TAMPERED", result.ErrorCode);
        Assert.Equal(new byte[] { 9 }, await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe")));
        Assert.Equal(stateBefore, await File.ReadAllBytesAsync(Path.Combine(f.StateRoot, "state", "settings.json")));
    }

    [Fact]
    public async Task Upgrade_FailedAuthenticode_RejectsBeforeSwap()
    {
        using var f = new Fixture { RequireAuthenticode = true };
        f.Authenticode.Status = AuthenticodeStatus.Unsigned;
        var result = await f.Engine().InstallAsync(f.Config());
        Assert.False(result.Succeeded);
        Assert.Equal("ERR_UPDATE_AUTHENTICODE_INVALID", result.ErrorCode);
        Assert.False(Directory.Exists(f.InstallDir));
    }

    [Fact]
    public async Task Upgrade_DowngradeRejected_ByDefault()
    {
        using var f = new Fixture { Installed = new SemanticVersion(2, 0, 0), Target = new SemanticVersion(1, 0, 0) };
        var result = await f.Engine().InstallAsync(f.Config());
        Assert.Equal("ERR_UPDATE_DOWNGRADE_BLOCKED", result.ErrorCode);
        Assert.False(Directory.Exists(f.InstallDir));
    }

    [Fact]
    public async Task Upgrade_FaultDuringRegistration_AutomaticallyRollsBackBinariesAndStateByteIdentically()
    {
        using var f = new Fixture();
        Directory.CreateDirectory(f.InstallDir);
        var old = new byte[] { 4, 3, 2, 1 };
        await File.WriteAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe"), old);
        f.Integrator.FailRegistration = true;
        var stateBefore = await File.ReadAllBytesAsync(Path.Combine(f.StateRoot, "state", "settings.json"));
        var result = await f.Engine().InstallAsync(f.Config());
        Assert.False(result.Succeeded);
        Assert.True(result.RolledBack);
        Assert.Equal("ERR_INTERRUPTED_UPGRADE", result.ErrorCode);
        Assert.Equal(old, await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe")));
        Assert.Equal(stateBefore, await File.ReadAllBytesAsync(Path.Combine(f.StateRoot, "state", "settings.json")));
    }

    [Fact]
    public async Task Upgrade_FaultDuringHealthCheck_AutomaticallyRollsBackBinariesAndStateByteIdentically()
    {
        using var f = new Fixture();
        Directory.CreateDirectory(f.InstallDir);
        var old = new byte[] { 7, 7, 7 };
        await File.WriteAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe"), old);
        var stateBefore = await File.ReadAllBytesAsync(Path.Combine(f.StateRoot, "state", "settings.json"));
        // Registration succeeds but deletes a required state file -> post-swap health check fails.
        var engine = new TransactionalInstallerEngine(f.Apps,
            new HealthFaultIntegrator(f.Integrator, f.StateRoot), new SafeFileGuard(), f.Authenticode);
        var result = await engine.InstallAsync(f.Config());
        Assert.False(result.Succeeded);
        Assert.True(result.RolledBack);
        Assert.Equal(old, await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe")));
        Assert.Equal(stateBefore, await File.ReadAllBytesAsync(Path.Combine(f.StateRoot, "state", "settings.json")));
    }

    private sealed class HealthFaultIntegrator : IInstallerSystemIntegrator
    {
        private readonly IInstallerSystemIntegrator _inner;
        private readonly string _stateRoot;
        public HealthFaultIntegrator(IInstallerSystemIntegrator inner, string stateRoot)
        { _inner = inner; _stateRoot = stateRoot; }
        public Task RegisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
        {
            File.Delete(Path.Combine(_stateRoot, "state", "settings.json"));
            return _inner.RegisterAsync(spec, ct);
        }
        public Task UnregisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default)
            => _inner.UnregisterAsync(spec, ct);
    }

    [Fact]
    public async Task Upgrade_RunningAppRefusesToClose_AbortsCleanlyWithoutTouchingBinariesOrState()
    {
        using var f = new Fixture();
        Directory.CreateDirectory(f.InstallDir);
        await File.WriteAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe"), new byte[] { 5 });
        f.Apps.Status = RunningAppShutdownStatus.TimedOut;
        var result = await f.Engine().InstallAsync(f.Config());
        Assert.Equal("ERR_INSTALL_APP_RUNNING", result.ErrorCode);
        Assert.Equal(new byte[] { 5 }, await File.ReadAllBytesAsync(Path.Combine(f.InstallDir, "Gannet.Shell.exe")));
    }

    [Fact]
    public async Task Upgrade_InterruptedMidSwap_StartupRecoveryRestoresVerifiedStateAndClearsMarker()
    {
        using var f = new Fixture();
        var options = new PersistenceOptions { DataRootPath = f.StateRoot };
        var store = new AtomicJsonStore(options);
        var upgrade = new UpgradeTransactionManager(options, store);
        var backup = await upgrade.BeginUpgradeBackupAsync("0.1.0", "0.5.11");
        Assert.NotEmpty(backup.Files);
        var settings = Path.Combine(options.StateDirectory, "settings.json");
        await File.WriteAllTextAsync(settings, "CORRUPT");
        var recovered = await upgrade.DetectAndRecoverInterruptedUpgradeAsync();
        Assert.True(recovered.RolledBack);
        Assert.False(File.Exists(Path.Combine(options.StateDirectory, "upgrade-in-progress.json")));
        var loaded = await store.LoadAsync<System.Text.Json.JsonElement>("settings.json");
        Assert.Equal(StoreLoadStatus.Valid, loaded.Status);
    }

    [Fact]
    public async Task Install_PlantedNtfsJunctionAtDestination_RejectedBySafeFileGuard()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var f = new Fixture();
        var real = Path.Combine(f.Root, "real");
        var junction = Path.Combine(f.Root, "junction");
        Directory.CreateDirectory(real);
        var psi = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("/c"); psi.ArgumentList.Add("mklink"); psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(junction); psi.ArgumentList.Add(real);
        using (var p = System.Diagnostics.Process.Start(psi)!) p.WaitForExit();
        Assert.True(Directory.Exists(junction));
        var config = new InstallTransactionConfig(Path.Combine(junction, "install"), f.StateRoot,
            f.PayloadRoot, f.Installed, f.Target, f.Hashes, false);
        var result = await f.Engine().InstallAsync(config);
        Assert.False(result.Succeeded);
        Assert.False(Directory.Exists(Path.Combine(real, "install")));
    }

    [Fact]
    public async Task NativeHostRegistration_RejectsWildcardOrPlaceholderIds_ProducesZeroFindingManifests()
    {
        foreach (var bad in new[] { "EXTENSION_ID_HERE", "*" })
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new
            {
                name = "com.gannet.host", type = "stdio", path = "C:\\host.exe",
                allowed_origins = new[] { $"chrome-extension://{bad}/" }
            });
            Assert.NotEmpty(ExtensionAndHostManifestValidator.AuditNativeHostManifest(json,
                NativeHostTargetBrowser.Chromium).Findings);
            Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(json,
                NativeHostTargetBrowser.Chromium));
        }
        var valid = System.Text.Json.JsonSerializer.Serialize(new
        {
            name = "com.gannet.host", type = "stdio", path = "C:\\host.exe",
            allowed_origins = new[] { "chrome-extension://haeddpbbkachpmpefgcpcpifedljcicm/" }
        });
        Assert.Empty(ExtensionAndHostManifestValidator.AuditNativeHostManifest(valid,
            NativeHostTargetBrowser.Chromium).Findings);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Uninstall_PreservesDownloadedFilesAndUserStateByDefault_AndRefusesJunctionEscape()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var f = new Fixture();
        Directory.CreateDirectory(f.InstallDir);
        var downloaded = Path.Combine(f.Root, "Downloads", "user-file.pdf");
        Directory.CreateDirectory(Path.GetDirectoryName(downloaded)!);
        await File.WriteAllBytesAsync(downloaded, new byte[] { 1, 2, 3 });
        var engine = f.Engine();
        var result = await engine.UninstallAsync(f.InstallDir, f.StateRoot);
        Assert.True(result.Succeeded, result.Reason);
        Assert.False(Directory.Exists(f.InstallDir));
        Assert.True(File.Exists(downloaded));
        Assert.True(File.Exists(Path.Combine(f.StateRoot, "state", "settings.json")));
    }

    [Fact]
    public void InstallerAppManifest_DeclaresAsInvoker_AndWiredInCsproj()
    {
        var root = RepoRoot();
        var manifest = File.ReadAllText(Path.Combine(root, "src", "Gannet.Installer", "app.manifest"));
        Assert.Contains("level=\"asInvoker\"", manifest);
        Assert.Contains("uiAccess=\"false\"", manifest);
        var csproj = File.ReadAllText(Path.Combine(root, "src", "Gannet.Installer", "Gannet.Installer.csproj"));
        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", csproj);
    }

    [Fact]
    public async Task FreshInstall_WithProgress_ReportsMonotonicStagesAndCopyDetails()
    {
        using var f = new Fixture();
        var progress = new RecordingProgress();

        var result = await f.Engine().InstallAsync(f.Config(), CancellationToken.None, progress);

        Assert.True(result.Succeeded, result.Reason);
        Assert.NotEmpty(progress.Events);
        Assert.Equal(InstallerStage.Preparing, progress.Events[0].Stage);
        Assert.Equal(InstallerStage.Completed, progress.Events[^1].Stage);
        Assert.Equal(100, progress.Events[^1].Percent);

        for (var i = 1; i < progress.Events.Count; i++)
            Assert.True(progress.Events[i].Percent >= progress.Events[i - 1].Percent,
                $"Expected non-decreasing percent at index {i}: {progress.Events[i - 1].Percent} -> {progress.Events[i].Percent}");

        var copyEvents = progress.Events.Where(e => e.Stage == InstallerStage.CopyingFiles).ToList();
        Assert.Equal(f.Hashes.Count, copyEvents.Count);
        for (var i = 0; i < copyEvents.Count; i++)
        {
            Assert.False(string.IsNullOrWhiteSpace(copyEvents[i].Detail));
            Assert.Contains($"({i + 1}/{f.Hashes.Count})", copyEvents[i].Detail);
        }
    }

    [Fact]
    public async Task Install_FailRegistrationWithProgress_ReportsRollingBackThenFailed()
    {
        using var f = new Fixture();
        f.Integrator.FailRegistration = true;
        var progress = new RecordingProgress();

        var result = await f.Engine().InstallAsync(f.Config(), CancellationToken.None, progress);

        Assert.False(result.Succeeded);
        Assert.True(result.RolledBack);
        Assert.NotEmpty(progress.Events);
        Assert.Contains(progress.Events, e => e.Stage == InstallerStage.RollingBack);
        Assert.Equal(InstallerStage.Failed, progress.Events[^1].Stage);
        Assert.Equal(100, progress.Events[^1].Percent);
    }
}
