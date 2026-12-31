using Gannet.Core.Engine;
using Gannet.TestSupport;
using System.Text.Json;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.15 - D-028: the test-mode refusal path must be side-effect-free.
// Every rejected invocation must (a) fail, (b) never enable test mode,
// (c) never flip the profile root away from production, and (d) leave the
// production root completely untouched - no files created, none modified.
// The production root here is an override (the user's real profile is never
// touched).
[Collection("CompletionOutbox")]
public sealed class RefusalPathTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "gannet-refusal-tests-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _isolationRoots = new();
    private string Prod => Path.Combine(_root, "prod");

    public RefusalPathTests()
    {
        Directory.CreateDirectory(Prod);
        ProfileRoot.ResetForTesting();
        ProfileRoot.OverrideProductionRootForTests(Prod);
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

    private static string[] ArgsFor(string profile) => new[]
    {
        ProfileRoot.TestModeSwitch,
        ProfileRoot.TestProfileSwitch,
        profile
    };

    // Writes a complete, valid sentinel into root (caller decides what to break).
    private static void WriteSentinel(string root,
        int schema = ProfileRoot.SentinelSchema,
        string testMode = "true",
        string? runId = null,
        string? harness = "refusal-tests",
        string? profileRoot = null,
        string? createdUtc = null)
    {
        var marker = new Dictionary<string, object?>
        {
            ["Schema"] = schema,
            ["TestMode"] = testMode,
            ["RunId"] = runId ?? Guid.NewGuid().ToString("N"),
            ["ProfileRoot"] = profileRoot ?? root,
            ["DownloadsRoot"] = Path.Combine(root, "downloads"),
            ["MetadataCacheRoot"] = Path.Combine(root, "cache", "metadata"),
            ["SessionsRoot"] = Path.Combine(root, "sessions"),
            ["JournalRoot"] = Path.Combine(root, "journal"),
            ["LogsRoot"] = Path.Combine(root, "logs"),
            ["EvidenceRoot"] = Path.Combine(root, "evidence"),
            ["Harness"] = harness,
            ["CreatedUtc"] = createdUtc ?? DateTimeOffset.UtcNow.ToString("o"),
        };
        File.WriteAllText(Path.Combine(root, ProfileRoot.SentinelFileName),
            JsonSerializer.Serialize(marker));
    }

    private (string root, string runId) MakeRunRoot()
    {
        var runId = Guid.NewGuid().ToString("N");
        var root = Path.Combine(IsolationGuard.AuthorizedTestRoot, runId);
        Directory.CreateDirectory(root);
        _isolationRoots.Add(root);
        return (root, runId);
    }

    private void Reset() => ProfileRoot.ResetForTesting();

    private void AssertRefusalPreservesProduction(bool ok, TestIsolationContext? ctx, string? diagnostic)
    {
        Assert.False(ok, "refusal expected but validation succeeded");
        Assert.Null(ctx);
        Assert.False(string.IsNullOrWhiteSpace(diagnostic), "refusal must carry a diagnostic");
        Assert.False(ProfileRoot.TestModeEnabled, "test mode must never be enabled by a refused launch");
        Assert.Null(ProfileRoot.TestContext);
        // The profile root stays the (overridden) production root; a refusal
        // never falls back to an isolated root either.
        Assert.Equal(Prod, ProfileRoot.Root, StringComparer.OrdinalIgnoreCase);
        // And the production root contains nothing but what the test seeded.
        Assert.Empty(Directory.GetFiles(Prod, "*", SearchOption.AllDirectories));
    }

    [Fact] // D028-01
    public void TestModeWithOmittedProfilePath_DoesNotEnableTestMode()
    {
        var ok = ProfileRoot.TryEnableFromCommandLine(new[] { ProfileRoot.TestModeSwitch }, out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-02
    public void TestModeWithOmittedProfileValue_DoesNotEnableTestMode()
    {
        var ok = ProfileRoot.TryEnableFromCommandLine(new[] { ProfileRoot.TestModeSwitch, ProfileRoot.TestProfileSwitch }, out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-03
    public void NonexistentProfilePath_Refuses()
    {
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(Path.Combine(_root, "does-not-exist")), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-04
    public void ExistingDirectoryWithoutSentinel_Refuses()
    {
        var (runRoot, _) = MakeRunRoot();
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(runRoot), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-05
    public void SentinelFileIsADirectory_RefusesCleanly()
    {
        var (dirAsSentinel, _) = MakeRunRoot();
        Directory.CreateDirectory(Path.Combine(dirAsSentinel, ProfileRoot.SentinelFileName)); // a directory, not a file
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(dirAsSentinel), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-06
    public void SentinelWithMalformedRunId_Refuses()
    {
        var (malformedRoot, _) = MakeRunRoot();
        WriteSentinel(malformedRoot, runId: "d02718bac51c43488cd8b82225a04122fd"); // 34 hex - the incident shape
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(malformedRoot), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-07
    public void SentinelWithUnsupportedSchema_Refuses()
    {
        var (schemaRoot, schemaRunId) = MakeRunRoot();
        WriteSentinel(schemaRoot, schema: 2, runId: schemaRunId);
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(schemaRoot), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-08
    public void SentinelWithTestModeNotTrue_Refuses()
    {
        var (notTestModeRoot, notTestModeRunId) = MakeRunRoot();
        WriteSentinel(notTestModeRoot, testMode: "false", runId: notTestModeRunId);
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(notTestModeRoot), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-09
    public void SentinelWithDeclaredProductionRoot_Refuses()
    {
        var (crossRoot, crossRunId) = MakeRunRoot();
        WriteSentinel(crossRoot, runId: crossRunId, profileRoot: Prod); // sentinel massaging the production root into being the run root
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(crossRoot), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-10
    public void SentinelWithMissingHarness_Refuses()
    {
        var (noHarnessRoot, noHarnessRunId) = MakeRunRoot();
        WriteSentinel(noHarnessRoot, runId: noHarnessRunId, harness: "");
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(noHarnessRoot), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-11
    public void SentinelWithFutureCreatedUtc_Refuses()
    {
        var (futureRoot, futureRunId) = MakeRunRoot();
        WriteSentinel(futureRoot, runId: futureRunId, createdUtc: DateTimeOffset.UtcNow.AddDays(1).ToString("o"));
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(futureRoot), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-12
    public void SentinelWithUnreadableJson_Refuses()
    {
        var (jsonRoot, _) = MakeRunRoot();
        File.WriteAllText(Path.Combine(jsonRoot, ProfileRoot.SentinelFileName), "{ not json ]");
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(jsonRoot), out var ctx, out var diagnostic);
        AssertRefusalPreservesProduction(ok, ctx, diagnostic);
    }

    [Fact] // D028-13
    public void SweepOfRefusalCases_AllLeaveProductionUntouched()
    {
        // One combined sweep across several refusal classes, run back-to-back on a
        // single shared production override: no case may create or modify a
        // single byte.
        AssertRefusal(ArgsFor(Path.Combine(_root, "does-not-exist")));
        Reset();
        var (noSentinelRoot, _) = MakeRunRoot();
        AssertRefusal(ArgsFor(noSentinelRoot));
        Reset();
        var (dirAsSentinelRoot, dirAsSentinelRunId) = MakeRunRoot();
        Directory.CreateDirectory(Path.Combine(dirAsSentinelRoot, ProfileRoot.SentinelFileName));
        AssertRefusal(ArgsFor(dirAsSentinelRoot));
        Reset();
        var (badRunIdRoot, _) = MakeRunRoot();
        WriteSentinel(badRunIdRoot, runId: "d02718bac51c43488cd8b82225a04122fd");
        AssertRefusal(ArgsFor(badRunIdRoot));
        Reset();
        var (schemaRoot, schemaRunId) = MakeRunRoot();
        WriteSentinel(schemaRoot, schema: 99, runId: schemaRunId);
        AssertRefusal(ArgsFor(schemaRoot));
        Reset();
        Assert.Empty(Directory.GetFiles(Prod, "*", SearchOption.AllDirectories));
        Assert.False(ProfileRoot.TestModeEnabled);
        Assert.Null(ProfileRoot.TestContext);
        return;

        void AssertRefusal(string[] args)
        {
            var ok = ProfileRoot.TryEnableFromCommandLine(args, out var ctx, out var diagnostic);
            Assert.False(ok, "refusal expected");
            Assert.False(string.IsNullOrWhiteSpace(diagnostic));
        }
    }

    [Fact] // D028-14
    public void NoTestModeFlag_ProductionPathSemanticsUnchanged()
    {
        var ok = ProfileRoot.TryEnableFromCommandLine(new[] { "--smoke-url", "https://example.invalid/x" }, out var ctx, out var diagnostic);
        // Not a test invocation: returns false (nothing enabled) and production stays production.
        Assert.False(ok);
        Assert.Null(ctx);
        Assert.Null(diagnostic);
        Assert.False(ProfileRoot.TestModeEnabled);
        Assert.Equal(Prod, ProfileRoot.Root, StringComparer.OrdinalIgnoreCase);
        Assert.Empty(Directory.GetFiles(Prod, "*", SearchOption.AllDirectories));
    }

    [Fact] // D028-15
    public void TestProfileFlagWithoutTestMode_DoesNotEnableTestMode()
    {
        var (flagOnlyRoot, _) = MakeRunRoot();
        var ok = ProfileRoot.TryEnableFromCommandLine(new[] { ProfileRoot.TestProfileSwitch, flagOnlyRoot }, out var ctx, out var diagnostic);
        Assert.False(ok);
        Assert.Null(ctx);
        Assert.False(ProfileRoot.TestModeEnabled);
        Assert.Equal(Prod, ProfileRoot.Root, StringComparer.OrdinalIgnoreCase);
    }

    [Fact] // D028-16
    public void ValidIsolatedProfile_EnablesTestModeAndIsolatedRoot()
    {
        var profile = IsolationGuard.CreateIsolatedProfile(Guid.NewGuid().ToString("N"), "refusal-tests-positive").ProfileRoot;
        _isolationRoots.Add(profile);
        var ok = ProfileRoot.TryEnableFromCommandLine(ArgsFor(profile), out var ctx, out var diagnostic);
        Assert.True(ok, diagnostic);
        Assert.NotNull(ctx);
        Assert.True(ProfileRoot.TestModeEnabled);
        Assert.Equal(profile, ProfileRoot.Root, StringComparer.OrdinalIgnoreCase);
    }
}
