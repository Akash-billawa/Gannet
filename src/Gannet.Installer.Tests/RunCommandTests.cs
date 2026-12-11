using System;
using System.IO;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Installer.Tests;

public sealed class RunCommandTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "gannet-installer-run-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void BuildRunCommand_MatchesStartupRegistrationServiceCommandFor()
    {
        var shellExe = Path.Combine(_root, "app", "Gannet.Shell.exe");
        var actual = InstallerOps.BuildRunCommand(shellExe);
        var expected = StartupRegistrationService.CommandFor(shellExe);

        Assert.Equal(expected, actual);
        Assert.Equal("\"" + Path.GetFullPath(shellExe) + "\" --background", actual);
    }

    [Fact]
    public void HasPriorInstall_DetectsVersionJsonOrShellExe()
    {
        var emptyDir = Path.Combine(_root, "empty");
        Directory.CreateDirectory(emptyDir);
        Assert.False(InstallerOps.HasPriorInstall(emptyDir));

        var withVersion = Path.Combine(_root, "with-version");
        Directory.CreateDirectory(withVersion);
        File.WriteAllText(Path.Combine(withVersion, "install-version.json"), "{}");
        Assert.True(InstallerOps.HasPriorInstall(withVersion));

        var withShell = Path.Combine(_root, "with-shell");
        Directory.CreateDirectory(Path.Combine(withShell, "app"));
        File.WriteAllBytes(Path.Combine(withShell, "app", "Gannet.Shell.exe"), new byte[] { 0x4D, 0x5A });
        Assert.True(InstallerOps.HasPriorInstall(withShell));
    }

    [Fact]
    public void DecideRunValueAction_PreservesAbsentRunValueOnExistingInstall()
    {
        var fresh = InstallerOps.DecideRunValueAction(hadPriorInstall: false, existingRunValue: null);
        Assert.Equal(InstallerOps.RunValueAction.Create, fresh.Action);
        Assert.Contains("created", fresh.LogMessage);

        var existingOff = InstallerOps.DecideRunValueAction(hadPriorInstall: true, existingRunValue: null);
        Assert.Equal(InstallerOps.RunValueAction.LeaveAbsent, existingOff.Action);
        Assert.Equal("autostart: left off (existing install, Run value absent)", existingOff.LogMessage);

        var existingOn = InstallerOps.DecideRunValueAction(
            hadPriorInstall: true,
            existingRunValue: "\"C:\\Users\\Test\\AppData\\Local\\Programs\\Gannet\\app\\Gannet.Shell.exe\"");
        Assert.Equal(InstallerOps.RunValueAction.Update, existingOn.Action);
        Assert.Contains("updated", existingOn.LogMessage);
    }

    [Fact]
    public void EvaluateVerifyRunValue_AcceptsFlaggedOrAbsent_RejectsLegacy()
    {
        var shellExe = Path.Combine(_root, "app", "Gannet.Shell.exe");
        var expectedCommand = StartupRegistrationService.CommandFor(shellExe);

        var passFlagged = InstallerOps.EvaluateVerifyRunValue(expectedCommand, shellExe);
        Assert.True(passFlagged.Passed);
        Assert.Equal("PASS autostart run value", passFlagged.LogLine);

        var passAbsent = InstallerOps.EvaluateVerifyRunValue(null, shellExe);
        Assert.True(passAbsent.Passed);
        Assert.Equal("PASS-SKIP autostart run value (absent - user disabled)", passAbsent.LogLine);

        var failLegacy = InstallerOps.EvaluateVerifyRunValue("\"" + Path.GetFullPath(shellExe) + "\"", shellExe);
        Assert.False(failLegacy.Passed);
        Assert.Equal("FAIL autostart run value", failLegacy.LogLine);
    }

    [Fact]
    public void ShouldWriteRunValueForIntegration_RespectsPriorInstallAndExistingValue()
    {
        var legacyCommand = "\"C:\\Users\\Test\\AppData\\Local\\Programs\\Gannet\\app\\Gannet.Shell.exe\"";

        Assert.True(WindowsInstallerSystemIntegrator.ShouldWriteRunValueForIntegration(
            hadPriorInstall: false, existingRunValue: null));
        Assert.False(WindowsInstallerSystemIntegrator.ShouldWriteRunValueForIntegration(
            hadPriorInstall: true, existingRunValue: null));
        Assert.True(WindowsInstallerSystemIntegrator.ShouldWriteRunValueForIntegration(
            hadPriorInstall: true, existingRunValue: legacyCommand));
        Assert.True(WindowsInstallerSystemIntegrator.ShouldWriteRunValueForIntegration(
            hadPriorInstall: false, existingRunValue: legacyCommand));
    }

    [Fact]
    public void InstallerRegistrationSpec_HadPriorInstall_DefaultsToFalse_AndCanBeSet()
    {
        var defaultSpec = new InstallerRegistrationSpec(
            "C:\\install", "C:\\state", "chromium-id", "firefox-id");
        Assert.False(defaultSpec.HadPriorInstall);

        var priorInstallSpec = new InstallerRegistrationSpec(
            "C:\\install", "C:\\state", "chromium-id", "firefox-id", true);
        Assert.True(priorInstallSpec.HadPriorInstall);
    }

    [Fact]
    public void EvaluateVerifyRunValue_RespectsExpectation()
    {
        var shellExe = Path.Combine(_root, "app", "Gannet.Shell.exe");
        var expectedCommand = StartupRegistrationService.CommandFor(shellExe);

        var presentOk = InstallerOps.EvaluateVerifyRunValue(
            expectedCommand, shellExe, InstallerOps.RunValueExpectation.Present);
        Assert.True(presentOk.Passed);
        Assert.Equal("PASS autostart run value", presentOk.LogLine);

        var presentMissing = InstallerOps.EvaluateVerifyRunValue(
            null, shellExe, InstallerOps.RunValueExpectation.Present);
        Assert.False(presentMissing.Passed);
        Assert.Contains("FAIL", presentMissing.LogLine);

        var absentOk = InstallerOps.EvaluateVerifyRunValue(
            null, shellExe, InstallerOps.RunValueExpectation.Absent);
        Assert.True(absentOk.Passed);
        Assert.Equal("PASS-SKIP autostart run value (absent - user disabled)", absentOk.LogLine);

        var defaultOk = InstallerOps.EvaluateVerifyRunValue(null, shellExe);
        Assert.True(defaultOk.Passed);
        Assert.Equal("PASS-SKIP autostart run value (absent - user disabled)", defaultOk.LogLine);
    }

    [Fact]
    public void ExpectationFromInstallLog_UsesLastMatchingEntry()
    {
        Assert.Equal(
            InstallerOps.RunValueExpectation.Present,
            InstallerOps.ExpectationFromInstallLog(new[] { "autostart: created Run value" }));

        Assert.Equal(
            InstallerOps.RunValueExpectation.Absent,
            InstallerOps.ExpectationFromInstallLog(new[] { "autostart: left off (existing install, Run value absent)" }));

        Assert.Equal(
            InstallerOps.RunValueExpectation.Present,
            InstallerOps.ExpectationFromInstallLog(new[] { "autostart: updated Run value" }));

        Assert.Equal(
            InstallerOps.RunValueExpectation.Unknown,
            InstallerOps.ExpectationFromInstallLog(new[] { "unrelated line" }));

        Assert.Equal(
            InstallerOps.RunValueExpectation.Absent,
            InstallerOps.ExpectationFromInstallLog(new[]
            {
                "autostart: created Run value",
                "autostart: left off (existing install, Run value absent)"
            }));
    }
}
