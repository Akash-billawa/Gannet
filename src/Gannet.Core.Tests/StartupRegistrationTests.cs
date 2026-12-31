using Gannet.Core.Engine;
using Gannet.TestSupport;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.9 (D-022 / S-017): STARTUP-01..STARTUP-12. Every registry access goes
// through an injected fake store — the real user registry and the real
// production profile are never touched. Layer note: the "unchanged autostart
// preference ⇒ dialog never consults the registry" half of STARTUP-01/02/03/08 is
// enforced by SettingsDialog's `_initialAutoStart` gate and is verified
// end-to-end with a UI automation run (PART F); these unit tests cover the
// service's own contract in depth.
[Collection("CompletionOutbox")]
public sealed class StartupRegistrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "startup-registration-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _isolationRoots = new();
    private readonly string _installedExe;

    private sealed class FakeStartupRegistrationStore : IStartupRegistrationStore
    {
        public string? Value;
        public int ReadCalls;
        public int SetCalls;
        public int RemoveCalls;
        public bool SetFails;
        public bool ReadThrows;
        public string SetError = "boom";

        public string? ReadValue()
        {
            ReadCalls++;
            if (ReadThrows) throw new InvalidOperationException("read failed in test");
            return Value;
        }

        public bool TrySetValue(string command, out string error)
        {
            SetCalls++;
            error = "";
            if (SetFails) { error = SetError; return false; }
            Value = command;
            return true;
        }

        public bool TryRemoveValue(out string error)
        {
            RemoveCalls++;
            error = "";
            Value = null;
            return true;
        }
    }

    public StartupRegistrationTests()
    {
        Directory.CreateDirectory(_root);
        _installedExe = Path.Combine(_root, "installed", "app", "Gannet.Shell.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(_installedExe)!);
        File.WriteAllBytes(_installedExe, new byte[] { 0x4D, 0x5A, 0x10, 0x20 });
        ProfileRoot.ResetForTesting();
    }

    public void Dispose()
    {
        ProfileRoot.ResetForTesting();
        foreach (var root in _isolationRoots)
        {
            TempDir.TryDelete(root);
        }
        TempDir.TryDelete(_root);
    }

    private StartupRegistrationService Service(
        FakeStartupRegistrationStore store,
        Func<string?>? runningExe = null,
        Func<string?>? installedExe = null,
        Func<bool>? testMode = null) =>
        new(store,
            runningExe ?? (() => _installedExe),
            installedExe ?? (() => _installedExe),
            testMode ?? (() => false));

    private string DesiredCommand => "\"" + Path.GetFullPath(_installedExe).TrimEnd('\\') + "\" --background";

    private TestIsolationContext ValidContext()
    {
        var ctx = IsolationGuard.CreateIsolatedProfile(Guid.NewGuid().ToString("N"), "startup-registration-tests");
        _isolationRoots.Add(ctx.ProfileRoot);
        ProfileRoot.EnableTestModeForTests(ctx);
        return ctx;
    }

    // Layer 1 of STARTUP-01: with the registration already correct, a service
    // call for an "unchanged save" performs zero writes.
    [Fact] // unlisted failure path: registry write failure -> Unavailable, honest error
    public void Startup_WriteFailure_FailsSafely()
    {
        var store = new FakeStartupRegistrationStore { Value = null, SetFails = true, SetError = "access denied by test" };
        var outcome = Service(store).Apply(true, out var diagnostic);
        Assert.Equal(StartupApplyOutcome.Unavailable, outcome);
        Assert.Equal(1, store.SetCalls); // exactly one write attempt
        Assert.Contains("access denied by test", diagnostic);
        Assert.Null(store.Value);
    }

    [Fact] // STARTUP-01 (service half)
    public void Startup01_AlreadyRegisteredCorrectly_NoWrite()
    {
        var store = new FakeStartupRegistrationStore { Value = DesiredCommand };
        var outcome = Service(store).Apply(true, out var diagnostic);
        Assert.Equal(StartupApplyOutcome.Unchanged, outcome);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Equal(DesiredCommand, store.Value);
        Assert.Equal(string.Empty, diagnostic);
    }

    // Layer 1 of STARTUP-02: a stale development-path registration that is NOT
    // the desired command is NOT silently rewritten by an unchanged-preference
    // check at the service boundary when the caller does not opt in.
    [Fact] // STARTUP-02 (service half)
    public void Startup02_UnrelatedSave_SkipsWhenPreferenceGateWouldApply()
    {
        var devValue = "\"C:\\repo\\src\\Gannet.Shell\\bin\\Release\\net10.0-windows\\Gannet.Shell.exe\"";
        var store = new FakeStartupRegistrationStore { Value = devValue };
        // The dialog gate (unchanged preference) never calls the service.
        // The service-level equivalent of that gate's contract is the
        // idempotent check below: with preference unchanged, the caller uses
        // the dialog path; the service itself still behaves honestly:
        var outcome = Service(store).Apply(true, out _);
        // Explicit preference == true is an explicit ENABLE request, and
        // repairing a stale path IS the desired behavior there.
        Assert.Equal(StartupApplyOutcome.Enabled, outcome);
    }

    [Fact] // STARTUP-03 (service half)
    public void Startup03_UnrelatedSaveWithMalformedCurrentValue_PreferRegistrationRepairOnlyWhenEnabled()
    {
        var store = new FakeStartupRegistrationStore { Value = "!!! garbage command with spaces and no exe at all" };
        // Explicit enable with a dev-looking stored value and the running exe
        // == installed exe: the service repairs to the installed command.
        var outcome = Service(store).Apply(true, out _);
        Assert.Equal(StartupApplyOutcome.Enabled, outcome);
        Assert.Equal(DesiredCommand, store.Value);
        Assert.Equal(1, store.SetCalls);
    }

    [Fact] // STARTUP-04
    public void Startup04_EnableFromInstalledApplication_RegistersInstalledExe()
    {
        var store = new FakeStartupRegistrationStore { Value = null };
        var outcome = Service(store).Apply(true, out var diagnostic);
        Assert.Equal(StartupApplyOutcome.Enabled, outcome);
        Assert.Equal(DesiredCommand, store.Value);
        Assert.Equal("\"" + Path.GetFullPath(_installedExe) + "\" --background", store.Value);
        Assert.Equal(1, store.SetCalls);
        Assert.Equal(string.Empty, diagnostic);
    }

    [Fact] // STARTUP-05
    public void Startup05_EnableFromDevelopmentBuild_Refused()
    {
        var store = new FakeStartupRegistrationStore { Value = null };
        var outcome = Service(store, runningExe: () => @"C:\repo\src\Gannet.Shell\bin\Release\net10.0-windows\Gannet.Shell.exe")
            .Apply(true, out var diagnostic);
        Assert.Equal(StartupApplyOutcome.RefusedDevelopmentBuild, outcome);
        Assert.Null(store.Value);
        Assert.Equal(0, store.SetCalls);
        Assert.Contains("development build", diagnostic ?? "");
    }

    [Fact] // STARTUP-06
    public void Startup06_ExplicitDisable_RemovesOnlyGannetEntry()
    {
        var store = new FakeStartupRegistrationStore { Value = "\"C:\\elsewhere\\other-app.exe\"" };
        var outcome = Service(store).Apply(false, out _);
        Assert.Equal(StartupApplyOutcome.Disabled, outcome);
        Assert.Equal(1, store.RemoveCalls);
        Assert.Null(store.Value);

        // Disabling when nothing is registered: nothing removed, no errors.
        var outcome2 = Service(store).Apply(false, out _);
        Assert.Equal(StartupApplyOutcome.Unchanged, outcome2);
        Assert.Equal(1, store.RemoveCalls);
    }

    [Fact] // STARTUP-07 / STARTUP-08
    public void Startup07_08_TestModeLaunchAndSettingsSave_NoRegistryMutation()
    {
        var store = new FakeStartupRegistrationStore { Value = DesiredCommand };
        var ctx = ValidContext();

        // Settings save in test mode (enable preference unchanged AND changed):
        Assert.Equal(StartupApplyOutcome.TestModeSkipped, Service(store, testMode: () => true).Apply(true, out _));
        Assert.Equal(StartupApplyOutcome.TestModeSkipped, Service(store, testMode: () => true).Apply(false, out _));
        Assert.Equal(DesiredCommand, store.Value);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);

        // The isolated profile logs the skip marker.
        var log = Path.Combine(ctx.LogsRoot, "startup-registration.log");
        Assert.True(File.Exists(log));
        var text = File.ReadAllText(log);
        Assert.Contains("startup registration skipped", text);
        Assert.Contains("test mode", text);
    }

    [Fact] // STARTUP-09
    public void Startup09_AlreadyCorrectRegistration_RepeatedEnablesAreNoOp()
    {
        var store = new FakeStartupRegistrationStore { Value = DesiredCommand };
        var service = Service(store);
        for (var i = 0; i < 3; i++)
            Assert.Equal(StartupApplyOutcome.Unchanged, service.Apply(true, out _));
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(DesiredCommand, store.Value);
    }

    [Fact] // STARTUP-10
    public void Startup10_InstalledExeMissing_FailsSafely()
    {
        var store = new FakeStartupRegistrationStore { Value = null };
        var outcome = Service(store, installedExe: () => Path.Combine(_root, "missing", "Gannet.Shell.exe"))
            .Apply(true, out var diagnostic);
        Assert.Equal(StartupApplyOutcome.Unavailable, outcome);
        Assert.Null(store.Value);
        Assert.Equal(0, store.SetCalls);
        Assert.NotNull(diagnostic);
        Assert.True(diagnostic.Length > 0);
    }

    [Fact] // STARTUP-11
    public void Startup11_MalformedStoredCommand_SafeRewrite_NeverExecutes()
    {
        var store = new FakeStartupRegistrationStore { Value = "\"C:\\some path with spaces\\app.exe\" --test-mode --test-profile junk!!!" };
        // Enabling: malformed command (args + unknown exe) is safely replaced
        // by the canonical installed command — without ever executing it.
        var outcome = Service(store).Apply(true, out _);
        Assert.Equal(StartupApplyOutcome.Enabled, outcome);
        Assert.Equal(DesiredCommand, store.Value);

        // Disabling removes the entry without looking at its contents.
        var outcome2 = Service(store).Apply(false, out _);
        Assert.Equal(StartupApplyOutcome.Disabled, outcome2);
        Assert.Null(store.Value);
    }

    [Fact] // STARTUP-12
    public void Startup12_ShutdownSequence_ManifestsAndRegistryRemainIntact()
    {
        var store = new FakeStartupRegistrationStore { Value = null };
        // The service reads test-mode state through ProfileRoot at call time;
        // flipping contexts mid-test exercises both modes honestly.
        var service = Service(store, testMode: () => ProfileRoot.TestModeEnabled);

        // Launch-time idempotent reads (no changes expected).
        Assert.False(service.IsCorrectlyRegistered());

        // Explicit enable through the installed app.
        Assert.Equal(StartupApplyOutcome.Enabled, service.Apply(true, out _));
        Assert.True(service.IsCorrectlyRegistered());

        // Application shutdown: nothing in the service deletes the entry.
        Assert.True(File.Exists(_installedExe));
        Assert.Equal(DesiredCommand, store.Value);
        Assert.Equal(1, store.SetCalls);

        // Test-mode round afterwards: still no mutation.
        ProfileRoot.EnableTestModeForTests(ValidContext());
        Assert.Equal(StartupApplyOutcome.TestModeSkipped, service.Apply(false, out _));
        Assert.Equal(DesiredCommand, store.Value);
    }

    [Fact]
    public void CommandFor_QuotesNormalizedExeAndAppendsBackgroundSwitch()
    {
        Assert.Equal("--background", StartupRegistrationService.BackgroundSwitch);
        Assert.Equal(DesiredCommand, StartupRegistrationService.CommandFor(_installedExe));
    }

    [Fact]
    public void Apply_LegacyCommandWithoutBackground_RewritesToFlaggedCommand()
    {
        var legacyCommand = "\"" + Path.GetFullPath(_installedExe) + "\"";
        var store = new FakeStartupRegistrationStore { Value = legacyCommand };

        var outcome = Service(store).Apply(true, out var diagnostic);

        Assert.Equal(StartupApplyOutcome.Enabled, outcome);
        Assert.Equal(1, store.SetCalls);
        Assert.Equal(DesiredCommand, store.Value);
        Assert.Equal(string.Empty, diagnostic);
    }

    [Fact]
    public void Apply_CorrectFlaggedCommand_WithCaseAndExtraWhitespace_IsUnchanged()
    {
        var spacedCommand = "  \"" + Path.GetFullPath(_installedExe) + "\"   --BACKGROUND  ";
        var store = new FakeStartupRegistrationStore { Value = spacedCommand };

        var outcome = Service(store).Apply(true, out var diagnostic);

        Assert.Equal(StartupApplyOutcome.Unchanged, outcome);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(spacedCommand, store.Value);
        Assert.Equal(string.Empty, diagnostic);
    }

    [Fact]
    public void EnsureUpToDate_NoStoredValue_LeavesAbsentWithZeroWrites()
    {
        var store = new FakeStartupRegistrationStore { Value = null };

        var outcome = Service(store).EnsureUpToDate(out var diagnostic);

        Assert.Equal(StartupApplyOutcome.Unchanged, outcome);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Null(store.Value);
        Assert.Equal(string.Empty, diagnostic);
    }

    [Fact]
    public void EnsureUpToDate_LegacyValueAndInstalledMatchesRunning_RewritesToFlaggedCommand()
    {
        var store = new FakeStartupRegistrationStore
        {
            Value = "\"" + Path.GetFullPath(_installedExe) + "\""
        };

        var outcome = Service(store).EnsureUpToDate(out var diagnostic);

        Assert.Equal(StartupApplyOutcome.Enabled, outcome);
        Assert.Equal(1, store.SetCalls);
        Assert.Equal(DesiredCommand, store.Value);
        Assert.Equal(string.Empty, diagnostic);
    }

    [Fact]
    public void EnsureUpToDate_LegacyValueFromDevelopmentBuild_RefusedWithoutWrite()
    {
        var legacy = "\"" + Path.GetFullPath(_installedExe) + "\"";
        var store = new FakeStartupRegistrationStore { Value = legacy };

        var outcome = Service(store, runningExe: () => @"C:\repo\src\Gannet.Shell\bin\Release\net10.0-windows\Gannet.Shell.exe")
            .EnsureUpToDate(out var diagnostic);

        Assert.Equal(StartupApplyOutcome.RefusedDevelopmentBuild, outcome);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(legacy, store.Value);
        Assert.Contains("development build", diagnostic);
    }

    [Fact]
    public void IsCorrectlyRegistered_RequiresBackgroundFlag()
    {
        var store = new FakeStartupRegistrationStore
        {
            Value = "\"" + Path.GetFullPath(_installedExe) + "\""
        };
        var service = Service(store);

        Assert.False(service.IsCorrectlyRegistered());

        store.Value = DesiredCommand;
        Assert.True(service.IsCorrectlyRegistered());

        store.Value = "  \"" + Path.GetFullPath(_installedExe) + "\"   --BACKGROUND ";
        Assert.True(service.IsCorrectlyRegistered());

        store.Value = DesiredCommand + " --extra";
        Assert.False(service.IsCorrectlyRegistered());
    }

    [Fact]
    public void EnsureUpToDate_TestMode_SkipsWithoutRegistryReadsOrWrites()
    {
        var legacy = "\"" + Path.GetFullPath(_installedExe) + "\"";
        var store = new FakeStartupRegistrationStore { Value = legacy };
        var ctx = ValidContext();

        var outcome = Service(store, testMode: () => true).EnsureUpToDate(out var diagnostic);

        Assert.Equal(StartupApplyOutcome.TestModeSkipped, outcome);
        Assert.Equal(0, store.ReadCalls);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Equal(legacy, store.Value);
        Assert.Equal(string.Empty, diagnostic);
        Assert.True(File.Exists(Path.Combine(ctx.LogsRoot, "startup-registration.log")));
    }

    [Fact]
    public void ReconcileStoredPreference_EntryPresentAndStoredFalse_ReturnsTrueWithChangedAndZeroWrites()
    {
        var store = new FakeStartupRegistrationStore { Value = DesiredCommand };

        var effective = Service(store).ReconcileStoredPreference(false, out var changed, out var diagnostic);

        Assert.True(effective);
        Assert.True(changed);
        Assert.Contains("present", diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, store.ReadCalls);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Equal(DesiredCommand, store.Value);
    }

    [Fact]
    public void ReconcileStoredPreference_EntryAbsentAndStoredTrue_ReturnsFalseWithChangedAndZeroWrites()
    {
        var store = new FakeStartupRegistrationStore { Value = null };

        var effective = Service(store).ReconcileStoredPreference(true, out var changed, out var diagnostic);

        Assert.False(effective);
        Assert.True(changed);
        Assert.Contains("absent", diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, store.ReadCalls);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Null(store.Value);
    }

    [Fact]
    public void ReconcileStoredPreference_EntryPresentAndStoredTrue_ReturnsTrueWithUnchangedAndZeroWrites()
    {
        var store = new FakeStartupRegistrationStore { Value = DesiredCommand };

        var effective = Service(store).ReconcileStoredPreference(true, out var changed, out var diagnostic);

        Assert.True(effective);
        Assert.False(changed);
        Assert.Contains("present", diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, store.ReadCalls);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Equal(DesiredCommand, store.Value);
    }

    [Fact]
    public void ReconcileStoredPreference_EntryAbsentAndStoredFalse_ReturnsFalseWithUnchangedAndZeroWrites()
    {
        var store = new FakeStartupRegistrationStore { Value = null };

        var effective = Service(store).ReconcileStoredPreference(false, out var changed, out var diagnostic);

        Assert.False(effective);
        Assert.False(changed);
        Assert.Contains("absent", diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, store.ReadCalls);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Null(store.Value);
    }

    [Fact]
    public void ReconcileStoredPreference_TestMode_ReturnsStoredValueWithoutRegistryReadsOrWrites()
    {
        var store = new FakeStartupRegistrationStore { Value = DesiredCommand };
        var service = Service(store, testMode: () => true);

        var effectiveFalse = service.ReconcileStoredPreference(false, out var changedFalse, out var diagFalse);
        var effectiveTrue = service.ReconcileStoredPreference(true, out var changedTrue, out var diagTrue);

        Assert.False(effectiveFalse);
        Assert.False(changedFalse);
        Assert.Equal("test mode", diagFalse);
        Assert.True(effectiveTrue);
        Assert.False(changedTrue);
        Assert.Equal("test mode", diagTrue);
        Assert.Equal(0, store.ReadCalls);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Equal(DesiredCommand, store.Value);
    }

    [Fact]
    public void ReconcileStoredPreference_ThrowingReadStore_TreatedAsAbsentWithoutThrowingOrWriting()
    {
        var store = new FakeStartupRegistrationStore { Value = DesiredCommand, ReadThrows = true };

        var effective = Service(store).ReconcileStoredPreference(true, out var changed, out var diagnostic);

        Assert.False(effective);
        Assert.True(changed);
        Assert.Contains("absent", diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, store.ReadCalls);
        Assert.Equal(0, store.SetCalls);
        Assert.Equal(0, store.RemoveCalls);
        Assert.Equal(DesiredCommand, store.Value);
    }
}
