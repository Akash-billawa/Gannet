using System.Windows.Media;
using Xunit;
using Xunit.Abstractions;

namespace Gannet.Shell.Tests;

[Collection("WpfApplication")]
public sealed class SchedulerDialogContrastTests
{
    private readonly WpfApplicationFixture _wpf;
    private readonly ITestOutputHelper _output;

    public SchedulerDialogContrastTests(WpfApplicationFixture wpf, ITestOutputHelper output)
    {
        _wpf = wpf;
        _output = output;
    }

    private static Color GetSolidColor(string key, string theme)
    {
        var brush = ThemeManager.GetBrush(key);
        if (brush is not SolidColorBrush solid)
        {
            throw new Xunit.Sdk.XunitException(
                $"Expected '{key}' in '{theme}' theme to be a SolidColorBrush, but got {brush.GetType().Name}.");
        }
        return solid.Color;
    }

    private static double LinearizeChannel(byte channel)
    {
        var srgb = channel / 255.0;
        return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
    }

    private static double RelativeLuminance(Color color)
        => 0.2126 * LinearizeChannel(color.R)
           + 0.7152 * LinearizeChannel(color.G)
           + 0.0722 * LinearizeChannel(color.B);

    private static double ContrastRatio(Color foreground, Color background)
    {
        var l1 = RelativeLuminance(foreground);
        var l2 = RelativeLuminance(background);
        var lighter = Math.Max(l1, l2);
        var darker = Math.Min(l1, l2);
        return (lighter + 0.05) / (darker + 0.05);
    }

    [Fact]
    public void WarningAndErrorText_MeetWcagAaContrast_InBothThemes()
    {
        _wpf.Run(() =>
        {
            var previousTheme = ThemeManager.CurrentTheme;
            try
            {
                var warningLuminances = new Dictionary<string, double>(StringComparer.Ordinal);

                foreach (var theme in new[] { "dark", "light" })
                {
                    ThemeManager.Apply(theme);

                    var warning = GetSolidColor("WarningTextBrush", theme);
                    var error = GetSolidColor("ErrorTextBrush", theme);
                    var card = GetSolidColor("InvertedCardBrush", theme);
                    var footer = GetSolidColor("ModalFooterBrush", theme);

                    warningLuminances[theme] = RelativeLuminance(warning);

                    var warningOnCard = ContrastRatio(warning, card);
                    var errorOnCard = ContrastRatio(error, card);
                    var warningOnFooter = ContrastRatio(warning, footer);

                    _output.WriteLine(
                        $"{theme}: warning-on-card={warningOnCard:F2}:1, error-on-card={errorOnCard:F2}:1, warning-on-footer={warningOnFooter:F2}:1");

                    Assert.True(warningOnCard >= 4.5, $"warning on card ({theme}): {warningOnCard:F2}:1");
                    Assert.True(errorOnCard >= 4.5, $"error on card ({theme}): {errorOnCard:F2}:1");
                    Assert.True(warningOnFooter >= 4.5, $"warning on footer ({theme}): {warningOnFooter:F2}:1");
                }

                Assert.True(
                    warningLuminances["light"] < warningLuminances["dark"],
                    $"Expected light WarningTextBrush to be darker than dark WarningTextBrush " +
                    $"(light luminance={warningLuminances["light"]:F4}, dark luminance={warningLuminances["dark"]:F4}).");
            }
            finally
            {
                ThemeManager.Apply(previousTheme);
            }

            return Task.CompletedTask;
        });
    }
}
