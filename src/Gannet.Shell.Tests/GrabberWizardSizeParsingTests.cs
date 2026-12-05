using System.Globalization;
using System.IO;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Regression tests for BUG-004: Site Grabber step 4 min/max size defaults and KB parsing/validation.
/// </summary>
public class GrabberWizardSizeParsingTests
{
    private static readonly XName XamlName = XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static string ShellSourcePath(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    [Fact]
    public void GrabberWizardDialogXaml_DefaultsMinAndMaxSizeBoxesToZero_NotLocKeys()
    {
        var doc = XDocument.Load(ShellSourcePath("GrabberWizardDialog.xaml"));
        var namedBoxes = doc.Descendants()
            .Where(e => e.Name.LocalName == "TextBox" && e.Attribute(XamlName) is not null)
            .ToList();

        var minSizeBox = Assert.Single(namedBoxes, e => (string?)e.Attribute(XamlName) == "MinSizeBox");
        var maxSizeBox = Assert.Single(namedBoxes, e => (string?)e.Attribute(XamlName) == "MaxSizeBox");

        Assert.Equal("0", (string?)minSizeBox.Attribute("Text"));
        Assert.Equal("0", (string?)maxSizeBox.Attribute("Text"));
        Assert.DoesNotContain("loc.Keys", (string?)minSizeBox.Attribute("Text") ?? "", StringComparison.Ordinal);
        Assert.DoesNotContain("loc.Keys", (string?)maxSizeBox.Attribute("Text") ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public void GrabberWizardDialogCodeBehind_DefensivelySetsDefaultSizeBoxesAfterInitializeComponent()
    {
        var source = File.ReadAllText(ShellSourcePath("GrabberWizardDialog.xaml.cs"));
        var ctorIndex = source.IndexOf("public GrabberWizardDialog(AppSettings settings)", StringComparison.Ordinal);
        Assert.True(ctorIndex >= 0);

        var nextMethodIndex = source.IndexOf("internal void SmokeConfigure", ctorIndex, StringComparison.Ordinal);
        Assert.True(nextMethodIndex > ctorIndex);

        var ctorBody = source[ctorIndex..nextMethodIndex];
        var initIndex = ctorBody.IndexOf("InitializeComponent();", StringComparison.Ordinal);
        var minSetIndex = ctorBody.IndexOf("MinSizeBox.Text = \"0\";", StringComparison.Ordinal);
        var maxSetIndex = ctorBody.IndexOf("MaxSizeBox.Text = \"0\";", StringComparison.Ordinal);

        Assert.True(initIndex >= 0);
        Assert.True(minSetIndex > initIndex, "MinSizeBox.Text = \"0\" must follow InitializeComponent().");
        Assert.True(maxSetIndex > initIndex, "MaxSizeBox.Text = \"0\" must follow InitializeComponent().");
    }

    [Theory]
    [InlineData(null, true, 0L)]
    [InlineData("", true, 0L)]
    [InlineData("   ", true, 0L)]
    [InlineData("0", true, 0L)]
    [InlineData("1", true, 1024L)]
    [InlineData("12", true, 12288L)]
    [InlineData(" 12 ", true, 12288L)]
    [InlineData("-1", false, 0L)]
    [InlineData("-100", false, 0L)]
    [InlineData("Keys", false, 0L)]
    [InlineData("Touches", false, 0L)]
    [InlineData("Claves", false, 0L)]
    [InlineData("abc", false, 0L)]
    [InlineData("12kb", false, 0L)]
    [InlineData("1.5", false, 0L)]
    [InlineData("99999999999999999999", false, 0L)]
    public void TryParseKb_ParsesValidInputsAndRejectsInvalidOrNonNumeric(string? input, bool expectedOk, long expectedBytes)
    {
        var ok = GrabberWizardDialog.TryParseKb(input, out var bytes);

        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedBytes, bytes);
    }

    [Fact]
    public void TryParseKb_RejectsOverflowAboveMaxLongDividedBy1024()
    {
        long maxKilobytes = long.MaxValue / 1024;
        var validBoundary = maxKilobytes.ToString(CultureInfo.InvariantCulture);
        var overflowValue = (maxKilobytes + 1).ToString(CultureInfo.InvariantCulture);

        Assert.True(GrabberWizardDialog.TryParseKb(validBoundary, out var validBytes));
        Assert.Equal(maxKilobytes * 1024, validBytes);

        Assert.False(GrabberWizardDialog.TryParseKb(overflowValue, out var overflowBytes));
        Assert.Equal(0L, overflowBytes);
    }

    [Theory]
    [InlineData(null, 0L)]
    [InlineData("", 0L)]
    [InlineData("   ", 0L)]
    [InlineData("0", 0L)]
    [InlineData("1", 1024L)]
    [InlineData("12", 12288L)]
    [InlineData("-1", 0L)]
    [InlineData("Keys", 0L)]
    [InlineData("Touches", 0L)]
    [InlineData("Claves", 0L)]
    [InlineData("invalid", 0L)]
    [InlineData("99999999999999999999", 0L)]
    public void ParseKb_MapsValidKbToBytesAndInvalidOrUnsetToZero(string? input, long expectedBytes)
    {
        Assert.Equal(expectedBytes, GrabberWizardDialog.ParseKb(input));
    }

    [Fact]
    public void TryValidateSizeRange_FreshStep4DefaultZeroZeroPasses_WhileLocKeysFails()
    {
        var defaultOk = GrabberWizardDialog.TryValidateSizeRange("0", "0", out var defaultErr, out var defaultFocus);
        Assert.True(defaultOk);
        Assert.Null(defaultErr);
        Assert.Equal(GrabberWizardDialog.SizeRangeField.None, defaultFocus);

        var keysOk = GrabberWizardDialog.TryValidateSizeRange("Keys", "Keys", out var keysErr, out var keysFocus);
        Assert.False(keysOk);
        Assert.Equal("gw-err-min-size", keysErr);
        Assert.Equal(GrabberWizardDialog.SizeRangeField.Min, keysFocus);

        var maxKeysOk = GrabberWizardDialog.TryValidateSizeRange("0", "Keys", out var maxKeysErr, out var maxKeysFocus);
        Assert.False(maxKeysOk);
        Assert.Equal("gw-err-max-size", maxKeysErr);
        Assert.Equal(GrabberWizardDialog.SizeRangeField.Max, maxKeysFocus);
    }

    [Theory]
    [InlineData("", "", true, null, "None")]
    [InlineData("10", "0", true, null, "None")]
    [InlineData("0", "10", true, null, "None")]
    [InlineData("10", "10", true, null, "None")]
    [InlineData("10", "20", true, null, "None")]
    [InlineData("-1", "0", false, "gw-err-min-size", "Min")]
    [InlineData("0", "-1", false, "gw-err-max-size", "Max")]
    [InlineData("Touches", "0", false, "gw-err-min-size", "Min")]
    [InlineData("0", "Claves", false, "gw-err-max-size", "Max")]
    [InlineData("20", "10", false, "gw-err-min-gt-max", "Min")]
    public void TryValidateSizeRange_HandlesValidRangesAndValidationErrors(
        string minText,
        string maxText,
        bool expectedOk,
        string? expectedErrorKey,
        string expectedFocusName)
    {
        var expectedFocus = Enum.Parse<GrabberWizardDialog.SizeRangeField>(expectedFocusName);
        var ok = GrabberWizardDialog.TryValidateSizeRange(minText, maxText, out var errorKey, out var focusField);

        Assert.Equal(expectedOk, ok);
        Assert.Equal(expectedErrorKey, errorKey);
        Assert.Equal(expectedFocus, focusField);
    }
}
