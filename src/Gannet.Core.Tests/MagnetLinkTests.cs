using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class MagnetLinkTests
{
    [Theory]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794")]
    [InlineData("magnet:?xt=urn:btih:DEE309C89C2D38FC8FB4611F32EEE5F5CB1A1794")]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=Ubuntu.iso")]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&xl=746586112")]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=https%3A%2F%2Fexample.com&xl=746586112&tr=udp%3A%2F%2Ftracker.example.com%3A6969")]
    public void ValidMagnetLinksParse(string magnet)
    {
        var ok = MagnetLink.TryParse(magnet, out var info, out var error);
        Assert.True(ok, error);
        Assert.Equal("dee309c89c2d38fc8fb4611f32eee5f5cb1a1794", info.InfoHash);
        Assert.Null(error);
    }

    [Theory]
    [InlineData("magnet:?xt=urn:btih:AAAA")]
    [InlineData("magnet:?xt=urn:ed2k:c1e0dbb622122c9d21a2f46098dcfdaa125f2dc5")]
    [InlineData("magnet:?xt=urn:btmh:1220dee309c89c2d38fc8fb4611f32eee5f5cb1a1794")]
    [InlineData("magnet:?xt=urn:btih:")]
    [InlineData("magnet:?dn=x.iso")]
    [InlineData("")]
    [InlineData("magnet:")]
    [InlineData("file:///C:\\tmp\\file.iso")]
    public void InvalidMagnetLinksReject(string magnet)
    {
        var ok = MagnetLink.TryParse(magnet, out _, out var error);
        Assert.False(ok);
        Assert.NotEmpty(error ?? string.Empty);
    }

    [Theory]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=EVA%2FHQ%key.iso", "HQ%key.iso")]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=Kali%20Linux%202026.3.iso", "Kali Linux 2026.3.iso")]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=Encode%2BPlus.iso", "Encode+Plus.iso")]
    public void DnDecodingAndPathSanitization(string magnet, string expectedFileName)
    {
        var ok = MagnetLink.TryParse(magnet, out var info, out var error);
        Assert.True(ok);
        Assert.Equal(expectedFileName, info.DisplayName);
    }

    [Theory]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794", "magnet-dee309c89c2d")]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=Kali.iso", "Kali.iso")]
    public void PayloadNameFallback(string magnet, string expected)
    {
        Assert.True(MagnetLink.TryParse(magnet, out var info, out _));
        Assert.Equal(expected, MagnetLink.PayloadNameFor(info));
    }

    [Fact]
    public void ExactLengthParsesWhenPresent()
    {
        Assert.True(MagnetLink.TryParse(
            "magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&xl=746586112",
            out var info, out _));
        Assert.Equal(746_586_112L, info.ExactLength);
    }

    [Fact]
    public void ExactLengthAbsentWhenMissing()
    {
        Assert.True(MagnetLink.TryParse(
            "magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794",
            out var info, out _));
        Assert.Null(info.ExactLength);
    }

    [Theory]
    [InlineData("magnet:?xt=urn:btih:dee309c89c2d38fc8fb4611f32eee5f5cb1a1794&dn=Foo", true)]
    [InlineData("", false)]
    [InlineData("file:///path", false)]
    public void IsMagnetGate(string text, bool expected)
        => Assert.Equal(expected, MagnetLink.IsMagnet(text));
}
