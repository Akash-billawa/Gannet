using System;
using System.Linq;
using System.Reflection;
using Gannet.Core.Balance;
using Gannet.Core.Observer;

namespace Gannet.Core.Tests.Balance;

// TASK 0.85 (F4 / AD-85-01): frozen-boundary regression locks proving no peer-level
// control (ban, forced choke, RTT, per-torrent writes) or forbidden cadence key exists.
public sealed class Task085NoPeerControlTests
{
    [Fact]
    public void BalanceFacts_HonestLimitsDisclosure_StatesFrozenLimits()
    {
        var disclosure = BalanceFacts.HonestLimitsDisclosure;

        Assert.Contains("no peer ban", disclosure, StringComparison.Ordinal);
        Assert.Contains("no forced choke", disclosure, StringComparison.Ordinal);
        Assert.Contains("no RTT", disclosure, StringComparison.Ordinal);
        Assert.Contains("no per-torrent writes", disclosure, StringComparison.Ordinal);
    }

    [Fact]
    public void BalanceConfig_HasNoPerPeerField()
    {
        var forbiddenTokens = new[]
        {
            "peer", "ban", "choke", "rtt", "slot", "bitfield", "pieceavailability"
        };

        var instanceProps = typeof(BalanceConfig)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.Name)
            .ToArray();

        Assert.NotEmpty(instanceProps);
        foreach (var prop in instanceProps)
        {
            foreach (var token in forbiddenTokens)
            {
                Assert.DoesNotContain(token, prop, StringComparison.OrdinalIgnoreCase);
            }
        }

        var expectedInstanceProps = new[]
        {
            nameof(BalanceConfig.Version),
            nameof(BalanceConfig.MasterEnabled),
            nameof(BalanceConfig.GoodSeedRatio),
            nameof(BalanceConfig.PoorSeedRatio),
            nameof(BalanceConfig.EngageDwellMs),
            nameof(BalanceConfig.ReleaseDwellMs),
            nameof(BalanceConfig.CautiousMaxConcurrent),
            nameof(BalanceConfig.RestrictedMaxConcurrent),
            nameof(BalanceConfig.StaleHoldMs),
            nameof(BalanceConfig.ContributionExpiryMs),
            nameof(BalanceConfig.IsValid)
        };

        Assert.Equal(
            expectedInstanceProps.OrderBy(n => n, StringComparer.Ordinal),
            instanceProps.OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void ObserverNarrowKeys_ExcludeGetPeersBitfieldAndFiles()
    {
        var scheduler = new ObserverPollScheduler();
        var forbidden = new[] { "getPeers", "bitfield", "files" };

        foreach (var key in forbidden)
        {
            Assert.DoesNotContain(scheduler.NarrowKeys,
                k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase));
            Assert.True(scheduler.RequestsForbiddenKey(key));
            Assert.True(BalanceNarrowKeys.IsForbidden(key));
            Assert.DoesNotContain(BalanceNarrowKeys.Consumed,
                c => string.Equals(c, key, StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(BalanceConfig.RequiredSignals,
                s => string.Equals(s, key, StringComparison.OrdinalIgnoreCase));
        }
    }
}
