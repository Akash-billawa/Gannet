using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.BrowserBridge;

namespace Gannet.Core.Networking;

// TASK 0.8 (D-021 / S-016): THE single choke point for production
// native-messaging registration repairs.
//
// The startup/settings-save repair rewrites the two browser host manifests
// (`%LOCALAPPDATA%\Gannet\com.gannet.host.json` and `com.gannet.host.firefox.json`).
// In test mode (ProfileRoot.TestModeEnabled) this operation must never touch
// the user's production manifests, never touch browser registry targets, and
// must record a sanitized diagnostic saying why it was skipped.
//
// The decision lives HERE — a single service — not scattered as
// `if (TestMode)` checks across call sites. Production behavior is unchanged:
// normal production launches keep resolving the installed Gannet.Host.exe and
// rewriting both manifests (skipping the write only when content is already
// correct, which is a strict improvement over the old unconditional rewrite).
//
// Fail-closed contract: in test mode, NOTHING is written to any manifest
// directory, ever — regardless of caller or arg shape.
public static class BrowserRegistrationService
{
    public const string TestModeSkipDiagnostic =
        "browser-registration repair skipped: application is running in test mode (D-021)";

    public const string StartupRegistrationSkipDiagnostic =
        "Windows startup registration toggle skipped: application is running in test mode (D-021); the Windows registry is not modified";

    // True when the running process is an isolated test launch.
    public static bool RegistrationSkipped => Engine.ProfileRoot.TestModeEnabled;

    // Injectable for tests. Defaults reproduce the production behaviour.
    public static Func<string> DataRootResolver { get; internal set; } = DefaultDataRoot;
    public static Func<string?> HostExeResolver { get; internal set; } = DefaultHostExePath;
    public static Func<string?> IdsFileReader { get; internal set; } = DefaultIdsFile;

    public static string DataRoot => DataRootResolver();

    public static string ChromiumManifestPath => Path.Combine(DataRoot, NativeMessagingHost.ChromiumManifestFile);

    public static string FirefoxManifestPath => Path.Combine(DataRoot, NativeMessagingHost.FirefoxManifestFile);

    public static string IdsFile => Path.Combine(DataRoot, "extension-ids.json");

    public static string HostExePath => HostExeResolver() ?? string.Empty;

    // Write both manifests (Chromium + Firefox shapes). Never called in test
    // mode — callers either gate at the top level or rely on this refusal.
    // Returns an honest outcome: Applied (true when anything changed on disk),
    // Changed (manifests differed), Diagnostic (human-readable, sanitized).
    public static RegistrationOutcome WriteManifests()
    {
        if (RegistrationSkipped)
            return SkipTestMode();

        try
        {
            var dir = DataRoot;
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex)
        {
            return new RegistrationOutcome(false, false, $"manifest directory could not be created ({ex.GetType().Name})");
        }

        var hostExe = HostExeResolver();
        if (string.IsNullOrWhiteSpace(hostExe) || !File.Exists(hostExe))
            return new RegistrationOutcome(false, false, "host executable not found");

        try
        {
            string? ids = IdsFileReader();
            var host = NativeMessagingHost.Load(hostExe, ids);
            var changed = WriteIfChanged(ChromiumManifestPath, host.ChromiumManifestJson());
            changed |= WriteIfChanged(FirefoxManifestPath, host.FirefoxManifestJson());
            return new RegistrationOutcome(true, changed,
                changed ? "registration repaired" : "registration already up to date");
        }
        catch (Exception ex)
        {
            return new RegistrationOutcome(false, false, $"registration repair failed ({ex.GetType().Name})");
        }
    }

    // Writes a sanitized log line into the isolated run's logs folder when a
    // test-mode skip happens inside this service. Never throws.
    public static void LogSkip(string reason = TestModeSkipDiagnostic)
    {
        try
        {
            var logs = Engine.ProfileRoot.TestContext?.LogsRoot;
            if (logs is null) return;
            Directory.CreateDirectory(logs);
            File.AppendAllText(Path.Combine(logs, "browser-registration.log"),
                DateTimeOffset.UtcNow.ToString("o") + " | " + reason + Environment.NewLine);
        }
        catch { }
    }

    // Write both manifests (Chromium + Firefox shapes) and audit + apply
    // registry targets via the injected registry abstraction.
    public static RepairOutcome Repair(IEnumerable<NativeMessagingTarget> targets, INativeMessagingRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(registry);

        var manifestPath = ChromiumManifestPath;
        var hostExe = HostExePath;

        if (RegistrationSkipped)
        {
            LogSkip();
            return FailedRepair(TestModeSkipDiagnostic, manifestPath, hostExe);
        }

        var writeOutcome = WriteManifests();
        if (!writeOutcome.Applied)
            return FailedRepair(writeOutcome.Diagnostic, manifestPath, hostExe);

        string manifestJson;
        try
        {
            manifestJson = File.ReadAllText(manifestPath);
        }
        catch (Exception ex)
        {
            return FailedRepair($"chromium manifest unreadable ({ex.GetType().Name})", manifestPath, hostExe);
        }

        var allowedOrigins = ReadAllowedOrigins(manifestJson);
        var audit = ExtensionAndHostManifestValidator.AuditNativeHostManifest(
            manifestJson, NativeHostTargetBrowser.Chromium);
        var criticalCodes = audit.Findings
            .Where(f => f.Severity == ManifestAuditSeverity.Critical)
            .Select(f => f.Code)
            .ToArray();
        if (criticalCodes.Length > 0)
        {
            return FailedRepair(
                $"chromium manifest audit failed: {string.Join(", ", criticalCodes)}",
                manifestPath,
                hostExe,
                allowedOrigins);
        }

        var registration = NativeMessagingRegistration.Apply(targets, registry);
        var diagnostic = registration.Success
            ? $"{writeOutcome.Diagnostic}; {registration.Diagnostic}"
            : registration.Diagnostic;

        return new RepairOutcome(
            registration.Success,
            diagnostic,
            manifestPath,
            hostExe,
            allowedOrigins,
            registration);
    }

    private static RepairOutcome FailedRepair(
        string diagnostic,
        string manifestPath,
        string hostExe,
        IReadOnlyList<string>? allowedOrigins = null) =>
        new(
            false,
            diagnostic,
            manifestPath,
            hostExe,
            allowedOrigins ?? Array.Empty<string>(),
            new NativeMessagingRegistrationResult(
                false,
                diagnostic,
                Array.Empty<string>(),
                Array.Empty<string>(),
                Array.Empty<string>()));

    private static IReadOnlyList<string> ReadAllowedOrigins(string manifestJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(manifestJson);
            if (doc.RootElement.TryGetProperty("allowed_origins", out var arr)
                && arr.ValueKind == JsonValueKind.Array)
            {
                return arr.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetString()!)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .ToArray();
            }
        }
        catch { }
        return Array.Empty<string>();
    }

    private static RegistrationOutcome SkipTestMode()
    {
        LogSkip();
        return new RegistrationOutcome(false, false, TestModeSkipDiagnostic);
    }

    private static bool WriteIfChanged(string path, string content)
    {
        try
        {
            if (File.Exists(path) && string.Equals(File.ReadAllText(path), content, StringComparison.Ordinal))
                return false;
        }
        catch { /* unreadable -> overwrite with known-good content */ }
        if (!NativeMessagingHost.TryWriteManifestAtomic(path, content))
            throw new IOException($"Atomic manifest write failed for {Path.GetFileName(path)}");
        return true;
    }

    // Default production data root: the user's %LOCALAPPDATA%\Gannet directory.
    internal static string DefaultDataRoot() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gannet");

    // Default production host-exe resolution: installed layout first
    // (<app>\Gannet.Host.exe, then <app>\..\host\Gannet.Host.exe), then the
    // repo-walk dev fallback (unchanged from the historical behaviour).
    // Test-mode never reaches this path (RegistrationSkipped short-circuits).
    internal static string? DefaultHostExePath()
    {
        var baseDir = AppContext.BaseDirectory;
        var candidate = Path.Combine(baseDir, "Gannet.Host.exe");
        if (File.Exists(candidate)) return candidate;
        var sibling = Path.GetFullPath(Path.Combine(baseDir, "..", "host", "Gannet.Host.exe"));
        if (File.Exists(sibling)) return sibling;
        string? dir = Path.TrimEndingDirectorySeparator(baseDir);
        for (var i = 0; i < 6 && dir is not null; i++)
        {
            dir = Path.GetDirectoryName(dir);
            if (dir is null) break;
            var dev = Path.Combine(dir, "Gannet.Host", "bin", "Debug", "net10.0", "Gannet.Host.exe");
            if (File.Exists(dev)) return dev;
        }
        return null;
    }

    internal static string? DefaultIdsFile()
    {
        try
        {
            return File.Exists(IdsFile) ? File.ReadAllText(IdsFile) : null;
        }
        catch { return null; }
    }

    // Test seam: restore every resolver to its production default.
    internal static void ResetResolversForTests()
    {
        DataRootResolver = DefaultDataRoot;
        HostExeResolver = DefaultHostExePath;
        IdsFileReader = DefaultIdsFile;
    }
}

// Outcome of one registration repair attempt.
public readonly record struct RegistrationOutcome(bool Applied, bool Changed, string Diagnostic);

// Outcome of one full manifest + registry repair operation.
public sealed record RepairOutcome(
    bool Success,
    string Diagnostic,
    string ManifestPath,
    string HostExePath,
    IReadOnlyList<string> AllowedOrigins,
    NativeMessagingRegistrationResult Registration);
