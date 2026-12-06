using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class ProcessHardeningAndLimitsTests
{
    [Fact]
    public void DefaultLimits_MatchBlueprintCeilings()
    {
        var d = ResourceLimitsPolicy.Default;
        Assert.Equal(10, d.MaxGlobalConcurrentDownloads);
        Assert.Equal(16, d.MaxSegmentsPerDownload);
        Assert.Equal(50, d.MaxQueuedIpcMessages);
        Assert.Equal(262_144, d.MaxIpcFrameBytes);
        Assert.Equal(65_536, d.MaxHttpResponseHeadersBytes);
        Assert.Equal(16_777_216, d.MaxManifestBytes);
        Assert.Equal(10, d.MaxRedirectHops);
        Assert.Equal(52_428_800, d.MaxLogTotalBytes);
        Assert.Equal(5, d.MaxGrabberDepth);
        Assert.Equal(1_000, d.MaxGrabberFiles);
        Assert.Equal(4, d.MaxGrabberRequestsPerSecond);
        Assert.Equal(209_715_200, d.MinFreeDiskFloorBytes);
    }

    [Fact]
    public void Clamp_EnforcesCeilings()
    {
        var clamped = ResourceLimitsPolicy.Clamp(new ResourceLimitsPolicy
        {
            MaxGlobalConcurrentDownloads = 999,
            MaxSegmentsPerDownload = 999,
            MaxIpcFrameBytes = 99_999_999,
            MaxRedirectHops = 500,
            MinFreeDiskFloorBytes = 9_999_999_999
        });
        Assert.Equal(ResourceLimitsPolicy.Default.MaxGlobalConcurrentDownloads, clamped.MaxGlobalConcurrentDownloads);
        Assert.Equal(ResourceLimitsPolicy.Default.MaxSegmentsPerDownload, clamped.MaxSegmentsPerDownload);
        Assert.Equal(ResourceLimitsPolicy.Default.MaxIpcFrameBytes, clamped.MaxIpcFrameBytes);
        Assert.Equal(ResourceLimitsPolicy.Default.MaxRedirectHops, clamped.MaxRedirectHops);
        Assert.Equal(ResourceLimitsPolicy.Default.MinFreeDiskFloorBytes, clamped.MinFreeDiskFloorBytes);
        Assert.Same(ResourceLimitsPolicy.Default, ResourceLimitsPolicy.Clamp(null));
    }

    [Fact]
    public void ApplySafeDllSearchOrder_IsIdempotentAndSucceeds()
    {
        Assert.True(ProcessHardening.ApplySafeDllSearchOrder());
        Assert.True(ProcessHardening.ApplySafeDllSearchOrder());
    }

    [Fact]
    public void AppManifestAudit_ReadOnly_ReportsAsInvokerOrDebt()
    {
        var root = FindRepoRoot();
        var manifest = Path.Combine(root, "src", "Gannet.Shell", "app.manifest");
        if (!File.Exists(manifest))
        {
            // DEBT-1.3-SHELL-MANIFEST: no Shell manifest present; reported, not edited.
            Assert.False(File.Exists(manifest));
            return;
        }
        Assert.Contains("asInvoker", File.ReadAllText(manifest), StringComparison.OrdinalIgnoreCase);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("Repository root (Gannet.sln) not found.");
    }
}
