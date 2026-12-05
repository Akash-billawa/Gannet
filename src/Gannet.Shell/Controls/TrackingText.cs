using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Documents;
using System.Windows.Media;

namespace Gannet.Shell.Controls;

// WPF TextBlock has no letter-spacing property; the rail headings need a
// small fixed tracking to read as section labels. This draws each glyph with
// that extra advance and is intentionally limited to short static headings.
public sealed class TrackingText : FrameworkElement
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(TrackingText),
        new FrameworkPropertyMetadata(string.Empty,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontFamilyProperty = TextElement.FontFamilyProperty.AddOwner(
        typeof(TrackingText),
        new FrameworkPropertyMetadata(new FontFamily("Segoe UI"),
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(
        typeof(TrackingText),
        new FrameworkPropertyMetadata(11d,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FontWeightProperty = TextElement.FontWeightProperty.AddOwner(
        typeof(TrackingText),
        new FrameworkPropertyMetadata(FontWeights.Normal,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(
        typeof(TrackingText),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LetterSpacingProperty = DependencyProperty.Register(
        nameof(LetterSpacing), typeof(double), typeof(TrackingText),
        new FrameworkPropertyMetadata(0.8d,
            FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public TrackingText()
    {
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public FontFamily FontFamily
    {
        get => (FontFamily)GetValue(FontFamilyProperty);
        set => SetValue(FontFamilyProperty, value);
    }

    public double FontSize
    {
        get => (double)GetValue(FontSizeProperty);
        set => SetValue(FontSizeProperty, value);
    }

    public FontWeight FontWeight
    {
        get => (FontWeight)GetValue(FontWeightProperty);
        set => SetValue(FontWeightProperty, value);
    }

    public Brush Foreground
    {
        get => (Brush)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double LetterSpacing
    {
        get => (double)GetValue(LetterSpacingProperty);
        set => SetValue(LetterSpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var text = Text ?? string.Empty;
        if (text.Length == 0) return new Size(0, 0);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var width = Math.Max(0, text.Length - 1) * LetterSpacing;
        var height = 0d;
        foreach (var ch in text)
        {
            var glyph = CreateGlyph(ch, dpi);
            width += glyph.WidthIncludingTrailingWhitespace;
            height = Math.Max(height, glyph.Height);
        }
        return new Size(Math.Ceiling(width), Math.Ceiling(height));
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var text = Text ?? string.Empty;
        if (text.Length == 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var x = 0d;
        foreach (var ch in text)
        {
            var glyph = CreateGlyph(ch, dpi);
            drawingContext.DrawText(glyph, new Point(x, 0));
            x += glyph.WidthIncludingTrailingWhitespace + LetterSpacing;
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new TrackingTextPeer(this);

    private FormattedText CreateGlyph(char ch, double dpi) => new(
        ch.ToString(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(FontFamily, FontStyles.Normal, FontWeight, FontStretches.Normal),
        FontSize, Foreground ?? Brushes.Gray, dpi);

    private sealed class TrackingTextPeer(TrackingText owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() => ((TrackingText)Owner).Text ?? string.Empty;
    }
}
