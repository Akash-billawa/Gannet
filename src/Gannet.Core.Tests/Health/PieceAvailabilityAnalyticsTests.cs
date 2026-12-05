using System;
using System.Text.Json;
using Gannet.Core.Health;

namespace Gannet.Core.Tests.Health;

// F12 follow-up: the on-demand inspector now decodes the bitfield already
// returned by aria2.getPeers. These tests pin the wire format (MSB-first),
// sparse storage, and the no-peer/malformed-input honesty rules. No RPC is
// involved; the caller supplies an already-completed read.
public sealed class PieceAvailabilityAnalyticsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static PieceAvailabilityResult Parse(string json, int totalPieces = 32)
    {
        using var document = JsonDocument.Parse(json);
        return PieceAvailabilityInspector.Compute("t-orion", document.RootElement, totalPieces, T0);
    }

    [Fact]
    public void Compute_MapsBitfieldMsbFirst()
    {
        var result = Parse("""
            [{"ip":"10.0.0.1","bitfield":"80000000"}]
            """);

        Assert.Equal(1, result.ObservedPeers);
        Assert.Equal(32, result.TotalPieces);
        Assert.Equal(1, result.PiecesWithAnyCopy);
        Assert.Equal(31, result.MissingPieces);
        Assert.Equal(1, result.MaxCopies);
        Assert.Equal(1, result.ObservedPieceCounts[0]);
        Assert.DoesNotContain(31, result.ObservedPieceCounts.Keys);
    }

    [Fact]
    public void Compute_LastBitMapsToLastPiece()
    {
        var result = Parse("""
            [{"ip":"10.0.0.1","bitfield":"00000001"}]
            """);

        Assert.Equal(31, Assert.Single(result.ObservedPieceCounts.Keys));
        Assert.Equal(1, result.ObservedPieceCounts[31]);
    }

    [Fact]
    public void Compute_SumsCopiesAcrossPeers()
    {
        var result = Parse("""
            [
              {"ip":"10.0.0.1","bitfield":"c0000000"},
              {"ip":"10.0.0.2","bitfield":"80000000"},
              {"ip":"10.0.0.3","bitfield":"40000000"}
            ]
            """, totalPieces: 8);

        Assert.Equal(3, result.ObservedPeers);
        Assert.Equal(2, result.ObservedPieceCounts[0]);
        Assert.Equal(2, result.ObservedPieceCounts[1]);
        Assert.Equal(6, result.MissingPieces);
        Assert.Equal(2, result.MaxCopies);
    }

    [Fact]
    public void Compute_ClampsBitsBeyondKnownPieceCount()
    {
        var result = Parse("""
            [{"ip":"10.0.0.1","bitfield":"ffffffff"}]
            """, totalPieces: 3);

        Assert.Equal(new[] { 0, 1, 2 }, result.ObservedPieceCounts.Keys);
        Assert.Equal(0, result.MissingPieces);
    }

    [Fact]
    public void Compute_NoPeersDoesNotInventAvailability()
    {
        var result = Parse("[]");

        Assert.Equal(0, result.ObservedPeers);
        Assert.Empty(result.ObservedPieceCounts);
        Assert.Equal(32, result.MissingPieces);
        Assert.Equal(0, result.MaxCopies);
    }

    [Fact]
    public void Compute_MalformedAndMissingBitfieldsAreSkipped()
    {
        var result = Parse("""
            [
              {"ip":"10.0.0.1","bitfield":"zzzz"},
              {"ip":"10.0.0.2"},
              {"bitfield":"80000000"},
              "not-an-object"
            ]
            """);

        Assert.Equal(2, result.ObservedPeers);
        Assert.Empty(result.ObservedPieceCounts);
        Assert.Equal(32, result.MissingPieces);
    }

    [Fact]
    public void Compute_InvalidByteDoesNotShiftLaterPieceIndices()
    {
        var result = Parse("""
            [{"ip":"10.0.0.1","bitfield":"zz80000000"}]
            """, totalPieces: 32);

        Assert.Equal(8, Assert.Single(result.ObservedPieceCounts.Keys));
    }

    [Fact]
    public void Compute_DoesNotMutateCallerJsonAndCarriesAsOfDisclosure()
    {
        const string json = """[{"ip":"10.0.0.1","bitfield":"80000000"}]""";
        using var document = JsonDocument.Parse(json);
        var before = document.RootElement.GetRawText();

        var result = PieceAvailabilityInspector.Compute(
            "t-orion", document.RootElement, 32, T0);

        Assert.Equal(before, document.RootElement.GetRawText());
        Assert.Equal(T0, result.AsOfUtc);
        Assert.Equal(HealthFacts.AvailabilityDisclosure, result.Disclosure);
    }
}
