namespace Gannet.Core.Tests.Updates;

using Gannet.Core.Updates;
using Xunit;

public sealed class UpdateKeysTests
{
    [Fact]
    public void Load_NullOrEmptyOrMalformed_ReturnsEmpty()
    {
        Assert.Empty(UpdateKeys.Load(null));
        Assert.Empty(UpdateKeys.Load(""));
        Assert.Empty(UpdateKeys.Load("not json"));
        Assert.Empty(UpdateKeys.Load("{}"));
    }

    [Fact]
    public void Load_Valid32ByteKey_LoadsEntry()
    {
        var keyBytes = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        var json = "{\"keys\":{\"stable\":\"" + Convert.ToBase64String(keyBytes) + "\"}}";

        var loaded = UpdateKeys.Load(json);

        var entry = Assert.Single(loaded);
        Assert.Equal("stable", entry.Key);
        Assert.Equal(32, entry.Value.Length);
        Assert.Equal(keyBytes, entry.Value);
    }

    [Fact]
    public void Load_SkipsInvalidLengthEntries()
    {
        var shortKey = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        var validKey = Enumerable.Range(100, 32).Select(i => (byte)i).ToArray();
        var json = $$"""
            {
              "keys": {
                "bad": "{{Convert.ToBase64String(shortKey)}}",
                "stable": "{{Convert.ToBase64String(validKey)}}"
              }
            }
            """;

        var loaded = UpdateKeys.Load(json);

        var entry = Assert.Single(loaded);
        Assert.Equal("stable", entry.Key);
        Assert.Equal(validKey, entry.Value);
    }

    [Fact]
    public void ToJson_RoundTripsThroughLoad_SortedByKeyIdOrdinal()
    {
        var keyA = Enumerable.Repeat((byte)0xAA, 32).ToArray();
        var keyB = Enumerable.Repeat((byte)0xBB, 32).ToArray();
        var input = new Dictionary<string, byte[]>
        {
            ["zeta"] = keyB,
            ["alpha"] = keyA
        };

        var json = UpdateKeys.ToJson(input);
        var roundTripped = UpdateKeys.Load(json);

        Assert.Equal(2, roundTripped.Count);
        Assert.Equal(keyA, roundTripped["alpha"]);
        Assert.Equal(keyB, roundTripped["zeta"]);
        Assert.True(json.IndexOf("\"alpha\"", StringComparison.Ordinal) < json.IndexOf("\"zeta\"", StringComparison.Ordinal));
    }
}
