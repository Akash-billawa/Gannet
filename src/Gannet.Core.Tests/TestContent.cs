using System.Security.Cryptography;

namespace Gannet.Core.Tests;

public static class TestContent
{
    private const uint Multiplier = 1664525u;
    private const uint Increment = 1013904223u;

    /// <summary>Byte at position p (0-based) is (f^(p+1)(state0)) >> 24 where f(x)=1664525x+1013904223 mod 2^32.</summary>
    public static byte[] MakeContent(long length, int seed)
    {
        var result = new byte[length];
        var state = SeedState(seed);
        for (var i = 0L; i < length; i++)
        {
            state = Next(state);
            result[i] = (byte)(state >> 24);
        }
        return result;
    }

    /// <summary>Advances the LCG by <paramref name="steps"/> steps from the seed state in O(log steps) — affine compose doubling.</summary>
    public static uint Jump(int seed, long steps)
    {
        var a = 1u;
        var b = 0u;                       // value = a*state + b, i.e. F^0
        var fa = Multiplier;
        var fb = Increment;               // currently represents one application of f
        while (steps > 0)
        {
            if ((steps & 1L) != 0)
            {
                b = a * fb + b;
                a = a * fa;
            }
            fb = fa * fb + fb;
            fa = fa * fa;
            steps >>= 1;
        }
        return a * SeedState(seed) + b;
    }

    /// <summary>Fills buffer[offset..offset+count) with the deterministic content starting at global byte position.</summary>
    public static void Fill(byte[] buffer, int offset, int count, int seed, long globalStart)
    {
        var state = Jump(seed, globalStart);
        for (var i = 0; i < count; i++)
        {
            state = Next(state);
            buffer[offset + i] = (byte)(state >> 24);
        }
    }

    /// <summary>Streaming SHA-256 of the deterministic content without materializing it.</summary>
    public static string Sha256Of(long length, int seed)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var block = new byte[64 << 10];
        var pos = 0L;
        var remaining = length;
        while (remaining > 0)
        {
            var chunk = (int)Math.Min(block.Length, remaining);
            Fill(block, 0, chunk, seed, pos);
            hash.AppendData(block, 0, chunk);
            pos += chunk;
            remaining -= chunk;
        }
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }

    private static uint SeedState(int seed) => unchecked((uint)seed * 2654435761u + 1u);

    private static uint Next(uint state) => state * Multiplier + Increment;
}
