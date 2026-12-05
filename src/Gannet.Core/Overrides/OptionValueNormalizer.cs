using System;
using System.Globalization;

namespace Gannet.Core.Overrides;

// TASK 0.75 (P0): aria2 deliberately normalizes unit suffixes on changeOption
// read-back (e.g. bt-request-peer-speed-limit 50K -> 51200). That is NOT drift.
// This detector recognizes numeric normalizations so the receipt can classify
// them as applied_normalized.
public static class OptionValueNormalizer
{
    public static double? ParseBytes(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim();
        var multiplier = 1.0;
        if (s.Length > 1)
        {
            var suffix = char.ToUpperInvariant(s[^1]);
            if (suffix is 'K' or 'M' or 'G' or 'T')
            {
                multiplier = suffix switch { 'K' => 1024.0, 'M' => 1024.0 * 1024,
                    'G' => 1024.0 * 1024 * 1024, _ => 1024.0 * 1024 * 1024 * 1024 };
                s = s[..^1];
            }
        }
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
            ? v * multiplier : null;
    }

    public static bool IsNormalization(string requested, string? readBack, out string? canonical)
    {
        canonical = readBack;
        if (string.Equals(requested, readBack, StringComparison.Ordinal)) return false;
        var a = ParseBytes(requested);
        var b = ParseBytes(readBack);
        if (a is null || b is null || a.Value <= 0) return false;
        var ratio = Math.Abs(a.Value - b.Value) / a.Value;
        return ratio < 1e-6; // exact numeric equivalence after unit expansion
    }
}
