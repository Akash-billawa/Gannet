using System;
using System.IO;
using Xunit;

namespace Gannet.Core.Tests.Seeding;

// TASK 0.80 §5 — Flake pin (P-80-06 / R-79-03).
public sealed class Task080FlakeTests
{
    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 12 && dir is not null; i++, dir = dir.Parent)
            if (Directory.Exists(Path.Combine(dir.FullName, "docs", "evidence", "TASK-0.80")))
                return dir.FullName;
        return null;
    }

    [SkippableFact]
    public void Flake_ClassificationCapturedAndDocumented()
    {
        var root = FindRepoRoot();
        if (root is null) throw Xunit.Sdk.SkipException.ForSkip("Internal evidence docs/evidence/TASK-0.80 not present in this checkout.");
        var flake = Path.Combine(root!, "docs", "evidence", "TASK-0.80", "flake");
        Assert.True(File.Exists(Path.Combine(flake, "capability-probe-fail.trx")));
        Assert.True(File.Exists(Path.Combine(flake, "capability-probe-fail.console.txt")));

        var doc = File.ReadAllText(Path.Combine(flake, "CLASSIFICATION.md"));
        Assert.Contains("non-deterministic test", doc, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("environment-dependent", doc, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("race in probe", doc, StringComparison.OrdinalIgnoreCase);

        // The category-(a) fix must be present in the test source.
        var src = File.ReadAllText(Path.Combine(root!, "src", "Gannet.Core.Tests", "Aria2CapabilityProbeTests.cs"));
        Assert.Contains("R-79-03 / P-80-06", src);
        Assert.Contains("catch (IOException)", src);
    }
}
