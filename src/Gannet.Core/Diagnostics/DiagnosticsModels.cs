namespace Gannet.Core.Diagnostics;

public enum DiagnosticLogLevel { Debug, Info, Warning, Error }

public sealed record DiagnosticLogEntry(
    DateTimeOffset TimestampUtc,
    DiagnosticLogLevel Level,
    string Message,
    string? Source = null);

public enum HealthCheckSeverity { Healthy, Warning, Critical }

public sealed record DiagnosticCheckResult(
    string Name,
    HealthCheckSeverity Severity,
    string UserMessage,
    string? Detail = null);

public sealed record SystemDiagnosticReport(
    HealthCheckSeverity OverallSeverity,
    IReadOnlyList<DiagnosticCheckResult> Checks,
    DateTimeOffset GeneratedUtc);

public sealed record DiagnosticBundleResult(
    bool IsSuccess,
    string? BundlePath,
    string? ErrorCode,
    string? Reason);

public enum SelfRepairActionKind { TempCleanup, StoreRecovery, UpgradeRollback, CategoryBootstrap, QueueBootstrap }

public sealed record SelfRepairItemResult(
    SelfRepairActionKind Kind,
    bool Succeeded,
    string UserMessage,
    string? Detail = null);

public sealed record SelfRepairReport(
    bool IsSuccess,
    IReadOnlyList<SelfRepairItemResult> Actions,
    string? Reason);
