using System.Globalization;

namespace Gannet.Core.I18n;

/// <summary>
/// Culture-aware formatting for every user-visible number, date and transfer
/// metric (REQ-I18N-001). Uses only invariant unit symbols plus CultureInfo
/// grouping/decimal rules, so no value ever depends on the process locale.
/// </summary>
public sealed class CultureFormattingService
{
    private static readonly string[] Units = { "B", "KiB", "MiB", "GiB", "TiB", "PiB", "EiB" };

    public string FormatBytes(long bytes, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var sign = bytes < 0 ? "-" : string.Empty;
        var value = Math.Abs((double)bytes);
        var index = 0;
        while (value > 1024 && index < Units.Length - 1)
        {
            value /= 1024;
            index++;
        }
        var digits = index == 0 ? "N0" : "N2";
        return sign + value.ToString(digits, culture) + " " + Units[index];
    }

    public string FormatSpeed(double bytesPerSecond, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var bounded = double.IsNaN(bytesPerSecond) || bytesPerSecond < 0 ? 0 : bytesPerSecond;
        return FormatBytes((long)Math.Round(bounded), culture) + "/s";
    }

    public string FormatEta(TimeSpan? eta, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        if (eta is null) return CoreStringCatalog.GetString("Format.Calculating");

        var seconds = (long)Math.Ceiling(Math.Max(0, eta.Value.TotalSeconds));
        if (seconds < 60)
            return seconds.ToString(culture) + " s";
        if (seconds < 3600)
        {
            var minutes = seconds / 60;
            var rest = seconds % 60;
            return rest == 0
                ? minutes.ToString(culture) + " min"
                : minutes.ToString(culture) + " min " + rest.ToString(culture) + " s";
        }
        var hours = seconds / 3600;
        var minutePart = (seconds % 3600) / 60;
        return minutePart == 0
            ? hours.ToString(culture) + " h"
            : hours.ToString(culture) + " h " + minutePart.ToString(culture) + " min";
    }

    public string FormatPercentage(double ratio, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var safe = double.IsNaN(ratio) ? 0 : ratio;
        return (safe * 100).ToString("N1", culture) + "%";
    }

    public string FormatLocalDateTime(DateTimeOffset value, CultureInfo? culture = null, TimeZoneInfo? tz = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var local = tz is null ? value.LocalDateTime : TimeZoneInfo.ConvertTime(value, tz).DateTime;
        return local.ToString("g", culture);
    }
}
