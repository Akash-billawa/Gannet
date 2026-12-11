using System.IO;
using Microsoft.Win32;

namespace Gannet.Shell;

// TASK 0.9 (D-022 / S-017): thin façade over the authoritative
// StartupRegistrationService (Core). The Run key is written only through
// that service and only when the user explicitly changed the preference,
// or when the preference stays unchanged AND the current registration is
// already correct (no write). Test mode never touches the registry.
internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Gannet";

    // Win32 HKCU bottom-layer store for the service.
    private sealed class Win32Store : Gannet.Core.Engine.IStartupRegistrationStore
    {
        public string? ReadValue()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
                var value = key?.GetValue(RunValueName);
                return value as string;
            }
            catch { return null; }
        }

        public bool TrySetValue(string command, out string error)
        {
            error = "";
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
                if (key is null) { error = "The Windows startup registry key could not be opened."; return false; }
                key.SetValue(RunValueName, command, RegistryValueKind.String);
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }

        public bool TryRemoveValue(out string error)
        {
            error = "";
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
                key?.DeleteValue(RunValueName, throwOnMissingValue: false);
                return true;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
    }

    private static readonly Win32Store Store = new();

    private static Gannet.Core.Engine.StartupRegistrationService Service =>
        new(Store,
            () => Environment.ProcessPath,
            Gannet.Core.Engine.StartupRegistrationService.DefaultInstalledExePath,
            () => Gannet.Core.Engine.ProfileRoot.TestModeEnabled);

    public static bool IsEnabled(bool fallback = false)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return fallback;
        }
    }

    // Called ONLY when the user explicitly changed the autostart preference
    // in Settings, or with the unchanged preference (service is idempotent).
    // Returns true when no user-visible failure occurred.
    public static bool TrySetEnabled(bool enabled, out string error)
    {
        error = "";
        var outcome = Service.Apply(enabled, out var diagnostic);
        switch (outcome)
        {
            case Gannet.Core.Engine.StartupApplyOutcome.Unchanged:
            case Gannet.Core.Engine.StartupApplyOutcome.Enabled:
            case Gannet.Core.Engine.StartupApplyOutcome.Disabled:
            case Gannet.Core.Engine.StartupApplyOutcome.TestModeSkipped:
                return true;
            case Gannet.Core.Engine.StartupApplyOutcome.RefusedDevelopmentBuild:
            case Gannet.Core.Engine.StartupApplyOutcome.Unavailable:
                error = diagnostic;
                return false;
            default:
                error = diagnostic;
                return false;
        }
    }

    // Best-effort startup upgrade: adds --background to an existing Run entry
    // without creating an absent one, and never shows UI.
    public static void EnsureUpToDate()
    {
        try
        {
            Service.EnsureUpToDate(out _);
        }
        catch
        {
        }
    }

    // Reconciles the stored preference from the actual Run entry without ever
    // creating or removing the Run entry. Returns null if an unexpected error occurs.
    public static bool? ReconcileStoredPreference(bool stored)
    {
        try
        {
            return Service.ReconcileStoredPreference(stored, out _, out _);
        }
        catch
        {
            return null;
        }
    }

    // Used by smoke/diagnostics to report the desired/registered state.
    internal static Gannet.Core.Engine.StartupRegistrationService RegistrationService => Service;
}
