using System.Globalization;
using Gannet.Core.I18n;
using Xunit;

namespace Gannet.Core.Tests.Localization;

public class CultureFormattingServiceTests
{
    private readonly CultureFormattingService _service = new();
    private static CultureInfo En => CultureInfo.GetCultureInfo("en-US");
    private static CultureInfo De => CultureInfo.GetCultureInfo("de-DE");
    private static CultureInfo Fr => CultureInfo.GetCultureInfo("fr-FR");

    [Fact]
    public void Bytes_UseBinaryUnitsAndCultureDecimalSeparator()
    {
        Assert.Equal("1.50 GiB", _service.FormatBytes(1_610_612_736L, En));
        Assert.Equal("1,50 GiB", _service.FormatBytes(1_610_612_736L, De));
        Assert.Equal("1,50 GiB", _service.FormatBytes(1_610_612_736L, Fr));
        Assert.Equal("1,024.00 KiB", _service.FormatBytes(1_048_576L, En));
        Assert.Equal("512 B", _service.FormatBytes(512, En));
    }

    [Fact]
    public void Bytes_HandleTerabyteScaleWithoutOverflow()
    {
        // The exact TiB boundary normalizes to 1,024.00 GiB; values above it use TiB.
        var boundary = _service.FormatBytes(1_099_511_627_776L, En);
        Assert.Contains("GiB", boundary);
        var large = _service.FormatBytes(2_500_000_000_000L, En);
        Assert.Contains("TiB", large);
        Assert.DoesNotContain("EiB", large);
        Assert.DoesNotContain("-", large);
    }

    [Fact]
    public void SpeedEtaPercentageAndDateTime_AreCultureAware()
    {
        Assert.Equal("1.50 KiB/s", _service.FormatSpeed(1536, En));
        Assert.Equal("1,50 KiB/s", _service.FormatSpeed(1536, De));
        Assert.Equal("Calculating…", _service.FormatEta(null, En));
        Assert.Equal("5 s", _service.FormatEta(TimeSpan.FromSeconds(5), En));
        Assert.Equal("1 min 35 s", _service.FormatEta(TimeSpan.FromSeconds(95), En));
        Assert.Equal("1 h 6 min", _service.FormatEta(TimeSpan.FromSeconds(4000), En));
        Assert.Equal("50.0%", _service.FormatPercentage(0.5, En));
        Assert.Equal("50,0%", _service.FormatPercentage(0.5, De));

        var stamp = new DateTimeOffset(2026, 11, 26, 14, 30, 0, TimeSpan.Zero);
        Assert.Contains("2026", _service.FormatLocalDateTime(stamp, En, TimeZoneInfo.Utc));
    }
}
