using System;
using System.IO;
using Gannet.Core.Diagnostics.CrashReporting;
using Gannet.Shell.Services;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class CrashReportingDeferralTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gannet-crash-defer-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch
        {
        }
    }

    private CrashReportingHost CreateHost() =>
        new(_root, "test", TimeSpan.FromMinutes(5));

    private string CreatePendingReport(DateTimeOffset createdUtc, string message)
    {
        var store = new CrashReportStore(Path.Combine(_root, "crash"));
        var report = CrashReportFactory.Create(CrashKinds.Crash, new InvalidOperationException(message));
        report.CreatedUtc = createdUtc;
        var (_, jsonPath) = store.Save(report, markPending: true);
        return Path.GetDirectoryName(jsonPath)!;
    }

    [Fact]
    public void Defer_WritesMarker_ArchivesOtherPending_DoesNotLaunch()
    {
        var olderDir = CreatePendingReport(DateTimeOffset.UtcNow.AddMinutes(-10), "older");
        var newerDir = CreatePendingReport(DateTimeOffset.UtcNow, "newer");
        var store = new CrashReportStore(Path.Combine(_root, "crash"));

        var launched = false;
        var host = CreateHost();
        host.ReporterLauncherForTests = _ =>
        {
            launched = true;
            return true;
        };

        host.DeferPendingReportForBackgroundStartup();

        var markerPath = Path.Combine(_root, "crash", "deferred-report.txt");
        Assert.True(File.Exists(markerPath));
        Assert.Equal(newerDir, File.ReadAllText(markerPath).Trim());
        Assert.True(File.Exists(Path.Combine(olderDir, CrashReportStore.PresentedMarkerFileName)));
        Assert.False(store.IsPending(olderDir));
        Assert.True(store.IsPending(newerDir));
        Assert.False(launched);
    }

    [Fact]
    public void Present_FreshHost_PresentsMarkedReport_AndClearsMarker()
    {
        _ = CreatePendingReport(DateTimeOffset.UtcNow.AddMinutes(-10), "older");
        var chosen = CreatePendingReport(DateTimeOffset.UtcNow, "newer");

        var hostA = CreateHost();
        hostA.DeferPendingReportForBackgroundStartup();

        var markerPath = Path.Combine(_root, "crash", "deferred-report.txt");
        Assert.True(File.Exists(markerPath));

        string? seen = null;
        var hostB = CreateHost();
        hostB.ReporterLauncherForTests = dir =>
        {
            seen = dir;
            return true;
        };

        hostB.PresentPendingReportOnStartup();

        Assert.Equal(chosen, seen);
        Assert.False(File.Exists(markerPath));
    }

    [Fact]
    public void Present_KeepsMarker_WhenLaunchFails()
    {
        _ = CreatePendingReport(DateTimeOffset.UtcNow, "only");

        var hostA = CreateHost();
        hostA.DeferPendingReportForBackgroundStartup();

        var markerPath = Path.Combine(_root, "crash", "deferred-report.txt");
        Assert.True(File.Exists(markerPath));

        var hostB = CreateHost();
        hostB.ReporterLauncherForTests = _ => false;

        hostB.PresentPendingReportOnStartup();

        Assert.True(File.Exists(markerPath));
    }

    [Fact]
    public void Present_ClearsMarker_WhenTargetMissing()
    {
        var crashRoot = Path.Combine(_root, "crash");
        Directory.CreateDirectory(crashRoot);
        var markerPath = Path.Combine(crashRoot, "deferred-report.txt");
        File.WriteAllText(markerPath, Path.Combine(crashRoot, "nonexistent-report-dir"));

        var host = CreateHost();
        host.ReporterLauncherForTests = _ => throw new InvalidOperationException("Reporter should not launch for missing target.");

        host.PresentPendingReportOnStartup();

        Assert.False(File.Exists(markerPath));
    }
}
