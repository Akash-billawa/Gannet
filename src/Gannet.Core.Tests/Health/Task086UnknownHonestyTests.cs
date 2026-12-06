using System;
using System.IO;
using System.Linq;
using Gannet.Core.Health;
using Gannet.Core.Tests;

namespace Gannet.Core.Tests.Health;

// TASK 0.86 (F12 / CR-86-01): frozen-boundary regression locks proving tracker
// health and swarm age stay Unknown (null normalized values) on narrow keys and
// no scrape/getPeers call runs on the background path.
public sealed class Task086UnknownHonestyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 12, 0, 0, TimeSpan.Zero);

    [SkippableFact]
    public void HealthEvaluator_NarrowKeySnapshot_ReturnsNullForTrackerAndSwarmAge()
    {
        var snapshot = HealthSnapshotBuilder.Build(
            torrentId: "t-narrow",
            builtAtUtc: T0,
            maxFactAge: HealthSnapshotBuilder.DefaultMaxFactAge,
            numSeeders: 10,
            connections: 25,
            downloadSpeed: 32768,
            uploadSpeed: 8192,
            completedLength: 500,
            totalLength: 1000,
            status: "active",
            seeder: false);

        var result = HealthEvaluator.Evaluate(snapshot, HealthConfig.Default, T0);

        var tracker = result.Factor(HealthFactorNames.Tracker);
        Assert.NotNull(tracker);
        Assert.Null(tracker.NormalizedValue);
        Assert.Equal(0.0, tracker.Contribution);
        Assert.True(tracker.IsUnknown);

        var swarmAge = result.Factor(HealthFactorNames.SwarmAge);
        Assert.NotNull(swarmAge);
        Assert.Null(swarmAge.NormalizedValue);
        Assert.Equal(0.0, swarmAge.Contribution);
        Assert.True(swarmAge.IsUnknown);

        Assert.Contains(HealthFactorNames.Tracker, result.UnknownFactors);
        Assert.Contains(HealthFactorNames.SwarmAge, result.UnknownFactors);
        Assert.Equal(Confidence.Partial, result.Confidence);
    }

    [SkippableFact]
    public void HealthFacts_HonestLimitsDisclosure_StatesTrackerAndSwarmAgeUnknown()
    {
        Assert.Contains("Tracker health and swarm age are Unknown",
            HealthFacts.HonestLimitsDisclosure, StringComparison.Ordinal);
        Assert.Contains("No scrape RPC, no background bitfield/getPeers",
            HealthFacts.HonestLimitsDisclosure, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void HealthBackgroundPath_ContainsNoScrapeOrGetPeersCall()
    {
        var healthServiceSource = ReadRepoFile("src", "Gannet.Core", "Health", "HealthService.cs");
        Assert.DoesNotContain("aria2.scrape", healthServiceSource, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ScrapeAsync", healthServiceSource, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("GetPeersAsync", healthServiceSource, StringComparison.OrdinalIgnoreCase);

        var serviceStart = healthServiceSource.IndexOf("public sealed class HealthService",
            StringComparison.Ordinal);
        var serviceClassEnd = healthServiceSource.IndexOf("public static class HealthNarrowKeys",
            StringComparison.Ordinal);
        Assert.True(serviceStart > 0 && serviceClassEnd > serviceStart,
            "Expected HealthService and HealthNarrowKeys markers in HealthService.cs");
        var serviceCode = StripLineComments(healthServiceSource[serviceStart..serviceClassEnd]);
        Assert.DoesNotContain("getPeers", serviceCode, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bitfield", serviceCode, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("scrape", serviceCode, StringComparison.OrdinalIgnoreCase);

        var healthHostSource = ReadRepoFile("src", "Gannet.Shell", "HealthHost.cs");
        Assert.DoesNotContain("aria2.scrape", healthHostSource, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ScrapeAsync", healthHostSource, StringComparison.OrdinalIgnoreCase);

        var pollStart = healthHostSource.IndexOf("public void OnEnginePoll(", StringComparison.Ordinal);
        var disposeStart = healthHostSource.IndexOf("public void Dispose()", StringComparison.Ordinal);
        Assert.True(pollStart > 0 && disposeStart > pollStart,
            "Expected OnEnginePoll and Dispose markers in HealthHost.cs");

        var onEnginePollBody = StripLineComments(healthHostSource[pollStart..disposeStart]);
        Assert.Contains("HealthSnapshotBuilder.Build", onEnginePollBody, StringComparison.Ordinal);
        Assert.DoesNotContain("GetPeersAsync", onEnginePollBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("getPeers", onEnginePollBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("scrape", onEnginePollBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ReadPieceAvailabilityAsync", onEnginePollBody, StringComparison.Ordinal);
        Assert.DoesNotContain("PieceAvailabilityInspector", onEnginePollBody, StringComparison.Ordinal);
    }

    private static string StripLineComments(string source) =>
        string.Join("\n", source.Split('\n').Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));

    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        if (parts.Length > 0 && parts[0] == "docs")
            throw Xunit.Sdk.SkipException.ForSkip("Internal documentation not present in this checkout: " + string.Join("/", parts));
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }
}
