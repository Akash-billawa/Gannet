#nullable enable
namespace Gannet.Installer;

public enum InstallerStage
{
    Preparing,
    VerifyingPayload,
    StoppingApps,
    BackingUpState,
    CopyingFiles,
    FinalizingFiles,
    RegisteringBrowsers,
    VerifyingInstall,
    RollingBack,
    Completed,
    Uninstalling,
    RemovingIntegration,
    RemovingFiles,
    Removed,
    Failed
}

public sealed record InstallerProgress(
    InstallerStage Stage,
    int Percent,
    string Message,
    string? Detail = null);
