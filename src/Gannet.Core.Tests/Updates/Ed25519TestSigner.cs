using System.Numerics;
using System.Security.Cryptography;

namespace Gannet.Core.Tests.Updates;

/// <summary>Test-only RFC 8032 signer, cross-checked against official vectors.</summary>
internal static class Ed25519TestSigner
{
    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
    private static readonly BigInteger L = BigInteger.Parse("27742317777372353535851937790883648493")
        + BigInteger.Pow(2, 252);
    private static readonly BigInteger D = Mod(-121665 * ModInverse(121666));
    private static readonly BigInteger I = BigInteger.ModPow(2, (P - 1) / 4, P);
    private static readonly Point Base = BasePoint();

    private readonly record struct Point(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);

    public static byte[] PublicKey(byte[] seed32)
    {
        var hash = SHA512.HashData(seed32);
        var scalar = Clamp(hash.AsSpan(0, 32));
        return Encode(Multiply(Base, scalar));
    }

    public static byte[] Sign(byte[] seed32, byte[] message)
    {
        var hash = SHA512.HashData(seed32);
        var a = Clamp(hash.AsSpan(0, 32));
        var prefix = hash[32..];
        var A = Encode(Multiply(Base, a));
        Span<byte> rInput = stackalloc byte[32 + message.Length];
        prefix.CopyTo(rInput[..32]);
        message.CopyTo(rInput.Slice(32));
        var r = Load(SHA512.HashData(rInput)) % L;
        var R = Encode(Multiply(Base, r));

        Span<byte> kInput = stackalloc byte[64 + message.Length];
        R.CopyTo(kInput[..32]);
        A.CopyTo(kInput.Slice(32, 32));
        message.CopyTo(kInput[64..]);
        var k = Load(SHA512.HashData(kInput)) % L;
        var s = (r + k * a) % L;
        var signature = new byte[64];
        R.CopyTo(signature, 0);
        Store(s).CopyTo(signature, 32);
        return signature;
    }

    private static BigInteger Clamp(ReadOnlySpan<byte> bytes)
    {
        var copy = bytes.ToArray();
        copy[0] &= 248;
        copy[31] &= 127;
        copy[31] |= 64;
        return Load(copy);
    }

    private static Point BasePoint()
    {
        var y = Mod(4 * ModInverse(5));
        var y2 = Mod(y * y);
        var x2 = Mod((y2 - 1) * ModInverse(Mod(D * y2 + 1)));
        var x = BigInteger.ModPow(x2, (P + 3) / 8, P);
        if (Mod(x * x - x2) != 0) x = Mod(x * I);
        if (!x.IsEven) x = Mod(-x);
        return new Point(x, y, BigInteger.One, Mod(x * y));
    }

    private static Point Add(Point p, Point q)
    {
        var a = Mod((p.Y - p.X) * (q.Y - q.X));
        var b = Mod((p.Y + p.X) * (q.Y + q.X));
        var c = Mod(2 * D * p.T * q.T);
        var d = Mod(2 * p.Z * q.Z);
        var e = Mod(b - a); var f = Mod(d - c); var g = Mod(d + c); var h = Mod(b + a);
        return new Point(Mod(e * f), Mod(g * h), Mod(f * g), Mod(e * h));
    }

    private static Point Multiply(Point point, BigInteger scalar)
    {
        var result = new Point(BigInteger.Zero, BigInteger.One, BigInteger.One, BigInteger.Zero);
        var current = point;
        while (scalar > 0)
        {
            if (!scalar.IsEven) result = Add(result, current);
            current = Add(current, current);
            scalar >>= 1;
        }
        return result;
    }

    private static byte[] Encode(Point point)
    {
        var zInv = ModInverse(point.Z);
        var x = Mod(point.X * zInv); var y = Mod(point.Y * zInv);
        var bytes = Store(y);
        bytes[31] |= (byte)((x.IsEven ? 0 : 1) << 7);
        return bytes;
    }

    private static BigInteger Load(ReadOnlySpan<byte> bytes)
    {
        var result = BigInteger.Zero;
        for (var i = bytes.Length - 1; i >= 0; i--) result = (result << 8) | bytes[i];
        return result;
    }

    private static byte[] Store(BigInteger value)
    {
        var bytes = new byte[32];
        for (var i = 0; i < 32; i++) { bytes[i] = (byte)(value & 0xFF); value >>= 8; }
        return bytes;
    }

    private static BigInteger Mod(BigInteger value)
    {
        value %= P;
        return value.Sign < 0 ? value + P : value;
    }

    private static BigInteger ModInverse(BigInteger value) => BigInteger.ModPow(Mod(value), P - 2, P);
}
