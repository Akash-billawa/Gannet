#nullable enable
using Gannet.Core.Updates;

namespace Gannet.Installer;

public enum RunningAppShutdownStatus { NoneRunning, ClosedCleanly, TimedOut }

public sealed record InstallerRegistrationSpec(
    string InstallDir,
    string StateRootDir,
    string ChromiumExtensionId,
    string FirefoxAddOnId,
    bool HadPriorInstall = false);

public sealed record InstallTransactionConfig(
    string InstallDir,
    string StateRootDir,
    string PayloadSourceDir,
    SemanticVersion InstalledVersion,
    SemanticVersion TargetVersion,
    IReadOnlyDictionary<string, string> PayloadFileHashes,
    bool RequireAuthenticode,
    bool AllowDowngrade = false,
    bool RemoveUserData = false);

public sealed record InstallTransactionResult(
    bool Succeeded,
    bool RolledBack,
    string ErrorCode,
    string Reason,
    string? InstallDir = null);

public sealed record RunningAppInfo(string ProcessName, string ExecutablePath, int ProcessId);
