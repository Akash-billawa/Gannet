#nullable enable
namespace Gannet.Installer;

/// <summary>Graceful shutdown of running Gannet instances owned by the target install dir.</summary>
public interface IRunningAppCoordinator
{
    Task<RunningAppShutdownStatus> CloseRunningInstancesAsync(string installDir, TimeSpan budget,
        CancellationToken ct = default);
}

/// <summary>OS side effects (HKCU host registration, shortcuts, uninstall entry).</summary>
public interface IInstallerSystemIntegrator
{
    Task RegisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default);
    Task UnregisterAsync(InstallerRegistrationSpec spec, CancellationToken ct = default);
}
