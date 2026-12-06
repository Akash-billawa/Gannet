using System.Collections.Generic;
using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Core.Tests;

public class NativeMessagingOriginPolicyTests
{
    private static readonly IReadOnlyList<string> DefaultOrigins = new[]
    {
        "chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/",
        NativeMessagingHost.DefaultEdgeOrigin,
        "chrome-extension://abcdefghijklmnopabcdefghijklmnop/"
    };

    private static readonly IReadOnlyList<string> DefaultFirefoxIds = new[]
    {
        NativeMessagingHost.DefaultFirefoxExtensionId
    };

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyOrWhitespaceCallerIsAllowedAsNative(string? caller)
    {
        var decision = NativeMessagingOriginPolicy.Evaluate(caller, DefaultOrigins, DefaultFirefoxIds);
        Assert.True(decision.Allowed);
        Assert.Equal(NativeCallerKind.Native, decision.Kind);
    }

    [Theory]
    [InlineData("chrome-extension://" + NativeMessagingHost.DefaultEdgeExtensionId + "/")]
    [InlineData(NativeMessagingHost.DefaultEdgeExtensionId)]
    [InlineData("chrome-extension://" + NativeMessagingHost.DefaultEdgeExtensionId)]
    [InlineData("chrome-extension://" + NativeMessagingHost.DefaultChromiumExtensionId + "/")]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop/")]
    public void KnownChromiumOriginsAndBareIdsAreAllowed(string caller)
    {
        var decision = NativeMessagingOriginPolicy.Evaluate(caller, DefaultOrigins, DefaultFirefoxIds);
        Assert.True(decision.Allowed);
        Assert.Equal(NativeCallerKind.Chromium, decision.Kind);
    }

    [Theory]
    [InlineData("chrome-extension://pppppppppppppppppppppppppppppppp/")]
    [InlineData("pppppppppppppppppppppppppppppppp")]
    [InlineData("*")]
    [InlineData("chrome-extension://*")]
    [InlineData("chrome-extension://*/")]
    [InlineData("0RDCKF9Q5Q5K")]
    [InlineData("https://evil.example/")]
    [InlineData("msedge-extension://lipeffkghnaemgfdccaemgnkngoimglj/")]
    [InlineData("chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/extra")]
    [InlineData("chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/?q=1")]
    [InlineData("chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/#hash")]
    [InlineData("chrome-extension://LIPEFFKGHNAEMGFDCCAEMGNKNGOIMGLJ/")]
    [InlineData("chrome-extension://lipeffkghnaemgfdccaemgnkngoimgl/")]
    public void DisallowedOrMalformedCallersAreRejectedWithoutEchoingInput(string caller)
    {
        var decision = NativeMessagingOriginPolicy.Evaluate(caller, DefaultOrigins, DefaultFirefoxIds);
        Assert.False(decision.Allowed);
        Assert.DoesNotContain(caller, decision.Reason, System.StringComparison.OrdinalIgnoreCase);
        Assert.False(string.IsNullOrWhiteSpace(decision.Reason));
    }

    [Fact]
    public void WildcardInAllowListNeverAllowsCaller()
    {
        var decision = NativeMessagingOriginPolicy.Evaluate(
            "chrome-extension://*",
            new[] { "*" },
            new[] { "*" });
        Assert.False(decision.Allowed);
    }

    [Fact]
    public void FirefoxExtensionIdsRequireExactMatch()
    {
        var allowed = NativeMessagingOriginPolicy.Evaluate(
            NativeMessagingHost.DefaultFirefoxExtensionId,
            DefaultOrigins,
            DefaultFirefoxIds);
        Assert.True(allowed.Allowed);
        Assert.Equal(NativeCallerKind.Firefox, allowed.Kind);

        var rejected = NativeMessagingOriginPolicy.Evaluate(
            "unknown@example.com",
            DefaultOrigins,
            DefaultFirefoxIds);
        Assert.False(rejected.Allowed);
        Assert.Equal(NativeCallerKind.Firefox, rejected.Kind);
        Assert.DoesNotContain("unknown@example.com", rejected.Reason);
    }
}
