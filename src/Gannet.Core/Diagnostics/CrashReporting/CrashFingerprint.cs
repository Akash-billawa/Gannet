using System.Security.Cryptography;
using System.Text;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Stable issue fingerprint: crash kind + exception type + the first few
/// application frames. Memory addresses, IL offsets and file line numbers are
/// deliberately excluded so the same bug keeps the same fingerprint between
/// runs and rebuilds.
/// </summary>
public static class CrashFingerprint
{
    private const int MaxAppFrames = 5;

    public static string Compute(CrashReport report)
    {
        var builder = new StringBuilder();
        builder.Append(report.Kind).Append('|');
        builder.Append(report.Error?.Type ?? "unavailable").Append('|');

        var frames = report.StackTrace
            .Where(f => f.IsApp)
            .Take(MaxAppFrames)
            .Select(f => Normalize(f.Method))
            .Where(m => m.Length > 0)
            .ToArray();

        if (frames.Length == 0)
        {
            frames = report.StackTrace
                .Take(MaxAppFrames)
                .Select(f => Normalize(f.Method))
                .Where(m => m.Length > 0)
                .ToArray();
        }

        builder.Append(string.Join(';', frames));

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
    }

    internal static string Normalize(string? method)
    {
        if (string.IsNullOrWhiteSpace(method)) return "";
        var text = method.Trim();
        // Stack traces sometimes include "at " plus an address or IL offset.
        if (text.StartsWith("at ", StringComparison.OrdinalIgnoreCase)) text = text[3..];
        var at = text.IndexOf(" in ", StringComparison.OrdinalIgnoreCase);
        if (at >= 0) text = text[..at];
        var offset = text.IndexOf(" at offset ", StringComparison.OrdinalIgnoreCase);
        if (offset >= 0) text = text[..offset];
        var open = text.IndexOf('(');
        if (open >= 0) text = text[..open];
        text = text.Replace("0x", "", StringComparison.OrdinalIgnoreCase);
        return text.Trim();
    }
}
