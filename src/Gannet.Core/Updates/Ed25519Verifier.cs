using System.Numerics;
using System.Security.Cryptography;

namespace Gannet.Core.Updates;

/// <summary>Self-contained RFC 8032 PureEd25519 verifier (zero new NuGet dependencies).</summary>
public static class Ed25519Verifier
{
    private static readonly BigInteger P = BigInteger.Pow(2, 255) - 19;
    private static readonly BigInteger L = BigInteger.Parse("27742317777372353535851937790883648493")
        + BigInteger.Pow(2, 252);
    private static readonly BigInteger D = Mod(-121665 * ModInverse(121666));
    private static readonly BigInteger I = BigInteger.ModPow(2, (P - 1) / 4, P);
    private static readonly Point Base = DecodeBasePoint();

    private readonly record struct Point(BigInteger X, BigInteger Y, BigInteger Z, BigInteger T);

    public static bool Verify(ReadOnlySpan<byte> publicKey32, ReadOnlySpan<byte> message,
        ReadOnlySpan<byte> signature64)
    {
        if (publicKey32.Length != 32 || signature64.Length != 64) return false;
        if (!TryDecode(publicKey32, out var A, checkSmallOrder: true)) return false;
        if (!Encode(A).AsSpan().SequenceEqual(publicKey32)) return false;

        var sBytes = signature64[32..];
        var s = LoadScalar(sBytes);
        if (s >= L) return false; // canonical S required (anti-malleability)

        if (!TryDecode(signature64[..32], out var R, checkSmallOrder: false)) return false;

        Span<byte> hashInput = stackalloc byte[64 + message.Length];
        signature64[..32].CopyTo(hashInput[..32]);
        publicKey32.CopyTo(hashInput.Slice(32, 32));
        message.CopyTo(hashInput[64..]);
        var h = LoadScalar(SHA512.HashData(hashInput)) % L;
        if (h.IsZero) return false;

        var left = Multiply(Base, s);
        var right = Add(left, Multiply(A, (L - h) % L));
        return CryptographicOperations.FixedTimeEquals(Encode(right), signature64[..32].ToArray());
    }

    private static bool TryDecode(ReadOnlySpan<byte> encoded, out Point point, bool checkSmallOrder)
    {
        point = default;
        var bytes = encoded.ToArray();
        var sign = (bytes[31] >> 7) & 1;
        bytes[31] &= 0x7F;
        var y = Load(bytes);
        if (y >= P) return false;
        var y2 = Mod(y * y);
        var denominator = Mod(D * y2 + 1);
        if (denominator.IsZero) return false;
        var x2 = Mod((y2 - 1) * ModInverse(denominator));
        if (x2.IsZero && sign == 1) return false;

        var x = BigInteger.ModPow(x2, (P + 3) / 8, P);
        if (Mod(x * x - x2) != 0) x = Mod(x * I);
        if (Mod(x * x - x2) != 0) return false;
        if ((x.IsEven ? 0 : 1) != sign) x = Mod(-x);
        if (!OnCurve(x, y)) return false;

        point = new Point(x, y, BigInteger.One, Mod(x * y));
        if (checkSmallOrder)
        {
            var small = Multiply(point, 8);
            if (small.X.IsZero && Mod(small.Y - small.Z).IsZero) return false;
        }
        return true;
    }

    private static Point DecodeBasePoint()
    {
        var y = Mod(4 * ModInverse(5));
        var y2 = Mod(y * y);
        var x2 = Mod((y2 - 1) * ModInverse(Mod(D * y2 + 1)));
        var x = BigInteger.ModPow(x2, (P + 3) / 8, P);
        if (Mod(x * x - x2) != 0) x = Mod(x * I);
        if (!x.IsEven) x = Mod(-x); // RFC 8032 base point has even x
        return new Point(x, y, BigInteger.One, Mod(x * y));
    }

    private static bool OnCurve(BigInteger x, BigInteger y)
    {
        var x2 = Mod(x * x);
        var y2 = Mod(y * y);
        return Mod(-x2 + y2 - 1 - D * x2 * y2).IsZero;
    }

    private static Point Add(Point p, Point q)
    {
        var a = Mod((p.Y - p.X) * (q.Y - q.X));
        var b = Mod((p.Y + p.X) * (q.Y + q.X));
        var c = Mod(2 * D * p.T * q.T);
        var d = Mod(2 * p.Z * q.Z);
        var e = Mod(b - a);
        var f = Mod(d - c);
        var g = Mod(d + c);
        var h = Mod(b + a);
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
        var x = Mod(point.X * zInv);
        var y = Mod(point.Y * zInv);
        var bytes = Store(y);
        bytes[31] |= (byte)((x.IsEven ? 0 : 1) << 7);
        return bytes;
    }

    private static BigInteger Load(byte[] bytes)
    {
        var value = BigInteger.Zero;
        for (var i = bytes.Length - 1; i >= 0; i--) value = (value << 8) | bytes[i];
        return value;
    }

    private static BigInteger LoadScalar(ReadOnlySpan<byte> bytes)
    {
        var value = BigInteger.Zero;
        for (var i = bytes.Length - 1; i >= 0; i--) value = (value << 8) | bytes[i];
        return value;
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

    private static BigInteger ModInverse(BigInteger value)
        => BigInteger.ModPow(Mod(value), P - 2, P);
}
