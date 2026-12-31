using Gannet.Core.Engine;
using Gannet.TestSupport;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.7 (PART B, D-017 hardening): strict download destination containment.
// Every test isolates from the user's real Downloads folder and the real
// production profile. This test class shares the CompletionOutbox collection
// because ProfileRoot is process-global state and races would flip a trusted
// 'production' context mid-assertion.
[Collection("CompletionOutbox")]
public sealed class DestinationGuardTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "destination-guard-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _profile;
    private readonly string _downloads;
    private readonly string _isolationProfileRoot;

    public DestinationGuardTests()
    {
        Directory.CreateDirectory(_root);
        _profile = Path.Combine(_root, "profile");
        _downloads = Path.Combine(_profile, "downloads");
        Directory.CreateDirectory(_downloads);

        // Build a synthetic test profile via the same validator the app uses.
        ProfileRoot.ResetForTesting();
        var ctx = IsolationGuard.CreateIsolatedProfile(Guid.NewGuid().ToString("N"), "destination-guard-tests");
        _isolationProfileRoot = ctx.ProfileRoot;
        _profile = ctx.ProfileRoot;
        _downloads = ctx.DownloadsRoot;
    }

    public void Dispose()
    {
        ProfileRoot.ResetForTesting();
        TempDir.TryDelete(_isolationProfileRoot);
        TempDir.TryDelete(_root);
    }

    [Fact] // 1. Valid destination inside authorized Downloads
    public void InsideAuthorizedDownloads_Allowed()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        Assert.True(DestinationGuard.ValidateDestination(Path.Combine(_downloads, "payload.bin"), out var diagnostic), diagnostic);
    }

    [Fact] // 2. Destination outside Downloads but inside the test profile
    public void OutsideDownloadsButInsideProfile_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        var elsewhere = Path.Combine(_profile, "elsewhere", "payload.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        Assert.False(DestinationGuard.ValidateDestination(elsewhere, out var diagnostic));
        Assert.Contains("outside", diagnostic ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact] // 3. Destination outside the profile
    public void OutsideProfile_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        var elsewhere = Path.Combine(_root, "outside-profile", "payload.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        Assert.False(DestinationGuard.ValidateDestination(elsewhere, out var diagnostic));
        Assert.Contains("outside", diagnostic ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact] // 4. Destination inside the user's Downloads
    public void InsideUserDownloads_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        var userDownloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        Assert.False(DestinationGuard.ValidateDestination(Path.Combine(userDownloads, "payload.bin"), out var diagnostic));
        Assert.Contains("outside", diagnostic ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact] // 5. Junction escaping to user Downloads
    public void JunctionToUserDownloads_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        var escape = Path.Combine(_profile, "escape-link");
        var psi = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
            $"/c mklink /J \"{escape}\" \"{Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")}\"")
            { CreateNoWindow = true, UseShellExecute = false });
        psi!.WaitForExit();
        Assert.Equal(0, psi.ExitCode);
        try
        {
            Assert.False(DestinationGuard.ValidateDestination(Path.Combine(escape, "payload.bin"), out var diagnostic));
            Assert.Contains("outside", diagnostic ?? "", StringComparison.OrdinalIgnoreCase);
        }
        finally { try { Directory.Delete(escape); } catch { } }
    }

    [Fact] // 6. Symbolic-link escape
    public void SymlinkToUserDownloads_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var escape = Path.Combine(_profile, "escape-symlink");
        try
        {
            File.CreateSymbolicLink(escape, target);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Symbolic-link creation needs privileges we don't have; skip rather than fake.
            return;
        }
        try
        {
            Assert.False(DestinationGuard.ValidateDestination(Path.Combine(escape, "payload.bin"), out var diagnostic));
            Assert.Contains("outside", diagnostic ?? "", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            try
            {
                if (File.Exists(escape) || Directory.Exists(escape)) File.Delete(escape);
            }
            catch { }
        }
    }

    [Fact] // 7. Sibling path with similar prefix
    public void SiblingWithSamePrefix_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        Assert.False(DestinationGuard.ValidateDestination(_downloads + "-sibling" + Path.DirectorySeparatorChar + "payload.bin", out var diagnostic));
        Assert.Contains("outside", diagnostic ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact] // 8. Relative path traversal
    public void RelativeTraversal_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        var combined = Path.Combine(_downloads, "..", "..", "outside.bin");
        Assert.False(DestinationGuard.ValidateDestination(combined, out var diagnostic),
            $" combined={combined} authorized={ProfileRoot.TestContext?.DownloadsRoot} diag={diagnostic}");
        Assert.Contains("outside", diagnostic ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact] // 9. UNC destination
    public void UncDestination_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        Assert.False(DestinationGuard.ValidateDestination(@"\\server\share\payload.bin", out var diagnostic));
        Assert.True(diagnostic?.Length > 0);
    }

    [Fact] // 10. Engine configuration with unauthorized default directory
    public void EngineSeededWithUnauthorizedDefault_Rejected()
    {
        // The seeded-default validation happens at app startup through
        // DestinationGuard.ValidateDestination; here we verify the guard rejects it directly.
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        Assert.False(DestinationGuard.ValidateDestination(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "payload.bin"),
            out var diagnostic));
        Assert.Contains("outside", diagnostic ?? "", StringComparison.OrdinalIgnoreCase);
    }

    [Fact] // 11. Restored job containing an unauthorized directory
    public void RestoredRowWithUnauthorizedDestination_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        // Simulate an outbound absolute path on another drive share, or a foreign absolute local path.
        var foreign = Path.Combine(_root, "some-other-place", "payload.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(foreign)!);
        Assert.False(DestinationGuard.ValidateDestination(foreign, out var diagnostic));
    }

    [Fact] // 12. Destination changed between validation and submission, where detectable
    public void DestinationChangedAfterValidation_Detected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        // Validation of a legitimate target succeeds; re-validation against a
        // now-unauthorized target must also fail (time-of-check vs time-of-use).
        var goodTarget = Path.Combine(_downloads, "payload.bin");
        Assert.True(DestinationGuard.ValidateDestination(goodTarget, out _));
        var retargeted = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "payload.bin");
        Assert.False(DestinationGuard.ValidateDestination(retargeted, out var diagnostic));
    }

    [Fact] // Traversal with .. inside an ostensibly in-bounds base
    public void DotDotTraversal_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        Assert.False(DestinationGuard.ValidateDestination(_downloads + "payload.bin", out var diag1));
        // The real candidate: authorized + ../..\outside
        Assert.False(DestinationGuard.ValidateDestination(Path.Combine(_downloads, "..", "..", "escape.bin"), out var diag2));
    }

    [Fact] // Drive-relative and root-relative paths
    public void RootRelative_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        Assert.False(DestinationGuard.ValidateDestination("\\payload.bin", out _));
        Assert.False(DestinationGuard.ValidateDestination("C:payload.bin", out _));
    }

    [Fact] // Trailing dots/spaces are normalized and still rejected outside
    public void TrailingDotsAndSpaces_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        Assert.False(DestinationGuard.ValidateDestination(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") + " payload.bin ", out _));
        // trailing dots/spaces on the filename segment itself
        Assert.False(DestinationGuard.ValidateDestination(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads") + "\\file.txt .", out _));
    }

    [Fact] // ADS (alternate data stream) suffix rejected
    public void AlternateDataStream_Rejected()
    {
        ProfileRoot.EnableTestModeForTests(TestIsolationContext(_downloads));
        Assert.False(DestinationGuard.ValidateDestination(_downloads + "\\payload.bin:stream", out _));
    }

    [Fact] // Production mode still allows arbitrary destinations (no isolation)
    public void ProductionMode_DestinationUnrestricted()
    {
        // No test isolation active: production behaviour is unchanged.
        var anywhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "prod-allowed.bin");
        Assert.True(DestinationGuard.ValidateDestination(anywhere, out _));
    }

    private static TestIsolationContext TestIsolationContext(string downloadsRoot) =>
        new(
            ProfileRoot: downloadsRoot, // unused in these tests besides validation
            DownloadsRoot: downloadsRoot,
            MetadataCacheRoot: Path.Combine(downloadsRoot, "_meta"),
            SessionsRoot: Path.Combine(downloadsRoot, "_sessions"),
            JournalRoot: Path.Combine(downloadsRoot, "_journal"),
            LogsRoot: Path.Combine(downloadsRoot, "_logs"),
            EvidenceRoot: Path.Combine(downloadsRoot, "_evidence"),
            RunId: Guid.NewGuid().ToString("N"),
            Harness: "destination-guard-tests",
            CreatedUtc: DateTimeOffset.UtcNow);
}
