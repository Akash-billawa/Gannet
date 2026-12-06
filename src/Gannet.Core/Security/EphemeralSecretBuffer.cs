using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Gannet.Core.Security;

/// <summary>
/// WP-1.2: a runtime secret that lives in a managed byte[] and is scrubbed
/// deterministically with CryptographicOperations.ZeroMemory. Never a string.
/// Serialization is structurally forbidden (THR-006).
/// </summary>
[DebuggerDisplay("[REDACTED, Length={Length}]")]
[JsonConverter(typeof(ForbiddenSecretJsonConverter))]
public sealed class EphemeralSecretBuffer : IDisposable
{
    private byte[] _buffer;
    private bool _disposed;

    public int Length => _buffer.Length;
    public bool IsDisposed => _disposed;

    private EphemeralSecretBuffer(byte[] buffer) => _buffer = buffer;

    public static EphemeralSecretBuffer FromBytes(ReadOnlySpan<byte> secretBytes)
        => new(secretBytes.ToArray());

    public static EphemeralSecretBuffer FromUtf8Chars(ReadOnlySpan<char> secretChars)
    {
        var bytes = new byte[Encoding.UTF8.GetByteCount(secretChars)];
        Encoding.UTF8.GetBytes(secretChars, bytes);
        return new EphemeralSecretBuffer(bytes);
    }

    private byte[] Checked()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(EphemeralSecretBuffer));
        return _buffer;
    }

    public TResult Expose<TResult>(SecretReader<TResult> reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        return reader(Checked());
    }

    public void Expose(SecretAction reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        reader(Checked());
    }

    public bool FixedTimeEquals(EphemeralSecretBuffer other)
    {
        ArgumentNullException.ThrowIfNull(other);
        var a = Checked();
        var b = other.Checked();
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    public override string ToString() => "[REDACTED]";

    public void Dispose()
    {
        if (_disposed) return;
        CryptographicOperations.ZeroMemory(_buffer);
        _buffer = Array.Empty<byte>();
        _disposed = true;
        GC.SuppressFinalize(this);
    }

    ~EphemeralSecretBuffer()
    {
        if (!_disposed) CryptographicOperations.ZeroMemory(_buffer);
    }
}

/// <summary>Fails closed if any code attempts to persist a secret buffer.</summary>
public sealed class ForbiddenSecretJsonConverter : JsonConverter<EphemeralSecretBuffer>
{
    public override EphemeralSecretBuffer Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => throw new InvalidOperationException("Secrets cannot be serialized to JSON.");

    public override void Write(Utf8JsonWriter writer, EphemeralSecretBuffer value, JsonSerializerOptions options)
        => throw new InvalidOperationException("Secrets cannot be serialized to JSON.");
}
