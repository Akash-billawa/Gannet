using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Gannet.Core.Engine;

// Test-isolation guard (TASK 0.6, D-017). One controlled profile root for the
// whole application: production launches resolve to %LOCALAPPDATA%\Gannet,
// isolated test runs resolve to an explicitly validated run directory
// (%TEMP%\Gannet-TestRuns\<runId>\). Every persistent path in Gannet routes
// through ProfileRoot; no component may invent its own profile location.
//
// Fail-closed contract: if --test-mode is requested but any validation step
// fails, the process refuses to start the test application. There is no
// fallback to the production profile, ever.
public static class ProfileRoot
{
    public const string TestModeSwitch = "--test-mode";
    public const string TestProfileSwitch = "--test-profile";
    public const string SentinelFileName = "test-run.json";
    public const int SentinelSchema = 1;

    private static readonly object Gate = new();
    private static string? _rootOverride;          // internal test seam
    private static string? _productionOverride;    // internal test seam for negative tests

    public static bool TestModeEnabled { get; private set; }
    public static TestIsolationContext? TestContext { get; private set; }

    public static string Root
    {
        get
        {
            lock (Gate)
            {
                if (_rootOverride is not null) return _rootOverride;
                if (TestModeEnabled && TestContext is not null)
                    return TestContext.ProfileRoot;
                return _productionOverride ?? ProductionRoot;
            }
        }
    }

    public static string ProductionRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gannet");

    // The user-facing downloads location. Production: the user's Downloads
    // folder (existing behavior). Test mode: the isolated run's downloads dir.
    public static string DownloadsRoot =>
        TestModeEnabled && TestContext is not null
            ? TestContext.DownloadsRoot
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public static string SessionsDirectory => Path.Combine(Root, "sessions");
    public static string MetadataCacheDirectory => Path.Combine(Root, "cache", "metadata");
    public static string JournalRoot => Path.Combine(Root, "journal");

    public static string CliErrorsLog => Path.Combine(Root, "cli-errors.log");
    public static string CaptureGuardLog => Path.Combine(Root, "capture-guard.log");

    // Internal seam for Gannet.Core.Tests; resets guard state. Not for app code.
    internal static void ResetForTesting()
    {
        lock (Gate)
        {
            _rootOverride = null;
            _productionOverride = null;
            TestModeEnabled = false;
            TestContext = null;
        }
    }

    // Internal seam for unit tests. Not for application code.
    internal static void EnableTestModeForTests(TestIsolationContext context)
    {
        EnableTestModeForTestsInternal(context);
    }

    // Internal seam for unit tests: override the test context's downloads root.
    // Used by destination-containment negative tests.
    internal static void EnableTestModeForTests(TestIsolationContext context, string downloadsRootOverride)
    {
        var ctx = context with { DownloadsRoot = downloadsRootOverride };
        EnableTestModeForTestsInternal(ctx);
    }

    private static void EnableTestModeForTestsInternal(TestIsolationContext context)
    {
        lock (Gate)
        {
            TestModeEnabled = true;
            TestContext = context;
            _rootOverride = null;
        }
    }

    // Internal seam for negative-path tests: pretend the production root is elsewhere.
    internal static void OverrideProductionRootForTests(string root)
    {
        lock (Gate) { _productionOverride = root; }
    }

    // Resolves a path under the active root.
    public static string UnderRoot(params string[] segments) => Root.Length == 0
        ? Path.Combine(segments)
        : Path.Combine(new[] { Root }.Concat(segments).ToArray());

    // Try to enable test mode from raw application arguments. On success returns
    // true with a validated TestIsolationContext in `context`. On any failure
    // returns false with a single-line diagnostic suitable for a cli-errors log.
    public static bool TryEnableFromCommandLine(string[]? args, out TestIsolationContext? context, out string? diagnostic)
    {
        context = null;
        diagnostic = null;
        if (args is null || args.Length == 0) return false;

        var testModeIndex = Array.IndexOf(args, TestModeSwitch);
        if (testModeIndex < 0) return false; // not a test invocation: production behavior, no isolation gate

        var profileIndex = Array.IndexOf(args, TestProfileSwitch);
        if (profileIndex < 0 || profileIndex + 1 >= args.Length)
        {
            diagnostic = $"test mode requested but {TestProfileSwitch} is missing or has no value";
            return false;
        }
        var requested = args[profileIndex + 1];
        var ok = IsolationGuard.Validate(requested, out var ctx, out diagnostic);
        if (!ok) return false;
        lock (Gate)
        {
            TestModeEnabled = true;
            TestContext = ctx;
            _rootOverride = null;
        }
        context = ctx;
        return true;
    }

    // Apply a validated context. Throws on invalid invocation; caller decides how to fail.
    public static bool EnableTestMode(string profile, out TestIsolationContext? context, out string? diagnostic)
    {
        var ok = IsolationGuard.Validate(profile, out context, out diagnostic);
        if (!ok) return false;
        lock (Gate)
        {
            TestModeEnabled = true;
            TestContext = context;
            _rootOverride = null;
        }
        return true;
    }
}

public sealed record TestIsolationContext(
    string ProfileRoot,
    string DownloadsRoot,
    string MetadataCacheRoot,
    string SessionsRoot,
    string JournalRoot,
    string LogsRoot,
    string EvidenceRoot,
    string RunId,
    string Harness,
    DateTimeOffset CreatedUtc);
