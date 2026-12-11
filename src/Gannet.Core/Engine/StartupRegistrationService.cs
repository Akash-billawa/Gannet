using System;
using System.IO;

namespace Gannet.Core.Engine;

// TASK 0.9 (D-022 / S-017): THE authoritative Windows startup (Run key)
// registration service.
//
// One authority distinguishes:
//   - the user's current preference (checkbox),
//   - the existing HKCU Run registration (stored command),
//   - the desired installed production executable,
//   - the actual executable currently running (dev build vs installed app),
//   - test mode (ProfileRoot.TestModeEnabled).
//
// Registration never happens as a side effect of an unrelated Settings save:
// callers supply the CURRENT user preference, and this service writes only
// when the preference was explicitly changed AND the running process is the
// verified installed production build. Test mode never writes or removes
// the Run key at all.
//
// Registry access is isolated behind IStartupRegistrationStore so tests can
// inject a fully fake store and never touch the real user registry.
public interface IStartupRegistrationStore
{
    // Reads the current stored command, or null when the entry is absent or
    // unreadable. Never returns a partially-trusted value.
    string? ReadValue();

    // Writes the value; returns false with a sanitized error on failure.
    bool TrySetValue(string command, out string error);

    // Removes ONLY this entry; returns false with a sanitized error on failure.
    bool TryRemoveValue(out string error);
}

public enum StartupApplyOutcome
{
    Unchanged,                 // nothing needed doing / preference unchanged
    Enabled,                   // registry now registers the installed app
    Disabled,                  // Run entry removed on explicit disable
    RefusedDevelopmentBuild,   // running from an uninstalled development build
    Unavailable,               // cannot determine paths / registry failure
    TestModeSkipped,           // test mode: never touch the Run key
}

public sealed class StartupRegistrationService
{
    public const string BackgroundSwitch = "--background";

    private readonly IStartupRegistrationStore _store;
    private readonly Func<string?> _runningExeResolver;
    private readonly Func<string?> _installedExeResolver;
    private readonly Func<bool> _testModeEnabled;

    public StartupRegistrationService(IStartupRegistrationStore store,
        Func<string?> runningExeResolver,
        Func<string?> installedExeResolver,
        Func<bool> testModeEnabled)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _runningExeResolver = runningExeResolver ?? throw new ArgumentNullException(nameof(runningExeResolver));
        _installedExeResolver = installedExeResolver ?? throw new ArgumentNullException(nameof(installedExeResolver));
        _testModeEnabled = testModeEnabled ?? throw new ArgumentNullException(nameof(testModeEnabled));
    }

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    public static string CommandFor(string exePath) => "\"" + Normalize(exePath) + "\" " + BackgroundSwitch;

    // Parses a stored command ("\"C:\path\app.exe\" [args...]" or bare) into its
    // exe path and whether its sole argument token is BackgroundSwitch.
    // Never executes it; returns false when the shape cannot be trusted.
    private static bool TryParseCommand(string? command, out string? exePath, out bool hasBackgroundSwitch)
    {
        exePath = null;
        hasBackgroundSwitch = false;
        if (string.IsNullOrWhiteSpace(command)) return false;
        var trimmed = command.Trim();
        if (trimmed.Length == 0) return false;

        string remainder;
        if (trimmed[0] == '"')
        {
            var end = trimmed.IndexOf('"', 1);
            if (end <= 1) return false;
            exePath = trimmed.Substring(1, end - 1);
            remainder = trimmed.Substring(end + 1);
        }
        else
        {
            // No quotes: a bare exe path may not contain spaces. Take until first whitespace.
            var space = trimmed.IndexOfAny(new[] { ' ', '\t' });
            if (space < 0)
            {
                exePath = trimmed;
                remainder = string.Empty;
            }
            else
            {
                exePath = trimmed.Substring(0, space);
                remainder = trimmed.Substring(space);
            }
        }

        if (remainder.Length > 0 && char.IsWhiteSpace(remainder[0]))
        {
            var tokens = remainder.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            hasBackgroundSwitch = tokens.Length == 1 &&
                string.Equals(tokens[0], BackgroundSwitch, StringComparison.OrdinalIgnoreCase);
        }

        return true;
    }

    private static bool MatchesDesiredCommand(string? command, string installedExe) =>
        TryParseCommand(command, out var exePath, out var hasBackgroundSwitch) &&
        hasBackgroundSwitch &&
        SameExe(exePath, installedExe);

    private static bool SameExe(string? a, string? b)
    {
        if (a is null || b is null) return false;
        try { return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    // Apply the user's current preference. Idempotent: no write when the
    // registry already holds exactly the desired command (or its absence).
    public StartupApplyOutcome Apply(bool preferredEnabled, out string diagnostic)
    {
        diagnostic = string.Empty;

        if (_testModeEnabled())
        {
            LogSkip();
            return StartupApplyOutcome.TestModeSkipped;
        }

        string? current = null;
        try { current = _store.ReadValue(); }
        catch { /* treat unreadable as unknown */ }

        if (!preferredEnabled)
        {
            if (string.IsNullOrWhiteSpace(current))
                return StartupApplyOutcome.Unchanged; // already absent; do not touch anything else
            if (!_store.TryRemoveValue(out var rmError))
            {
                diagnostic = "the Gannet startup entry could not be removed: " + rmError;
                return StartupApplyOutcome.Unavailable;
            }
            return StartupApplyOutcome.Disabled;
        }

        return ApplyEnable(current, out diagnostic);
    }

    // Upgrades an existing registration (e.g. legacy unflagged command, stale path,
    // or malformed value) to the canonical flagged command, without ever creating
    // a Run entry when none exists.
    public StartupApplyOutcome EnsureUpToDate(out string diagnostic)
    {
        diagnostic = string.Empty;

        if (_testModeEnabled())
        {
            LogSkip();
            return StartupApplyOutcome.TestModeSkipped;
        }

        string? current = null;
        try { current = _store.ReadValue(); }
        catch { /* treat unreadable as absent */ }

        if (string.IsNullOrWhiteSpace(current))
            return StartupApplyOutcome.Unchanged;

        return ApplyEnable(current, out diagnostic);
    }

    // Reconciles the stored AutoStartWithWindows preference from the actual
    // Windows Run entry without ever creating or removing the Run entry.
    public bool ReconcileStoredPreference(bool storedPreference, out bool changed, out string diagnostic)
    {
        if (_testModeEnabled())
        {
            changed = false;
            diagnostic = "test mode";
            return storedPreference;
        }

        string? current = null;
        try { current = _store.ReadValue(); }
        catch { /* treat unreadable as absent */ }

        var effective = !string.IsNullOrWhiteSpace(current);
        changed = effective != storedPreference;
        diagnostic = effective
            ? (changed
                ? "Windows startup entry is present; the stored preference now reflects it."
                : "Windows startup entry is present; the stored preference already reflects it.")
            : (changed
                ? "Windows startup entry is absent; the stored preference now reflects it."
                : "Windows startup entry is absent; the stored preference already reflects it.");
        return effective;
    }

    private StartupApplyOutcome ApplyEnable(string? current, out string diagnostic)
    {
        diagnostic = string.Empty;

        // Enable path: only the verified installed production exe may be registered.
        var installed = _installedExeResolver();
        if (string.IsNullOrWhiteSpace(installed) || !File.Exists(installed))
        {
            diagnostic = "the installed Gannet application could not be verified at " + (installed ?? "(unknown)");
            return StartupApplyOutcome.Unavailable;
        }

        var running = _runningExeResolver();
        if (string.IsNullOrWhiteSpace(running))
        {
            diagnostic = "the path of the running executable could not be determined";
            return StartupApplyOutcome.Unavailable;
        }

        if (!SameExe(running, installed))
        {
            diagnostic = "Gannet is running from an uninstalled development build (" + Normalize(running) +
                         "); the Windows startup entry is only registered for the installed application.";
            return StartupApplyOutcome.RefusedDevelopmentBuild;
        }

        // Idempotent: already correctly registered with exe + --background? Nothing to do.
        if (MatchesDesiredCommand(current, installed))
            return StartupApplyOutcome.Unchanged;

        var desired = CommandFor(installed!);
        if (!_store.TrySetValue(desired, out var setError))
        {
            diagnostic = "the Gannet startup entry could not be written: " + setError;
            return StartupApplyOutcome.Unavailable;
        }
        return StartupApplyOutcome.Enabled;
    }

    // True when the stored registration matches the installed production exe with --background.
    public bool IsCorrectlyRegistered()
    {
        var installed = _installedExeResolver();
        if (string.IsNullOrWhiteSpace(installed)) return false;
        string? current = null;
        try { current = _store.ReadValue(); } catch { return false; }
        return MatchesDesiredCommand(current, installed);
    }

    // Default installed-production resolver: the installer's payload location.
    // Deliberately NOT the repo/dev layout.
    public static string? DefaultInstalledExePath()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var candidate = Path.Combine(local, "Programs", "Gannet", "app", "Gannet.Shell.exe");
        return File.Exists(candidate) ? candidate : null;
    }

    private static void LogSkip()
    {
        try
        {
            var logs = ProfileRoot.TestContext?.LogsRoot;
            if (logs is null) return;
            Directory.CreateDirectory(logs);
            File.AppendAllText(Path.Combine(logs, "startup-registration.log"),
                DateTimeOffset.UtcNow.ToString("o") + " | " +
                "Windows startup registration skipped: application is running in test mode (D-022); the Windows registry is not modified" +
                Environment.NewLine);
        }
        catch { }
    }
}
