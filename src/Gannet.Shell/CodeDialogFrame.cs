using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Shell;

namespace Gannet.Shell;

internal static class CodeDialogFrame
{
    /// <summary>
    /// Applies the shared custom Liquid Glass dialog chrome and title bar around <paramref name="body"/>.
    /// </summary>
    public static void Apply(Window window, UIElement body)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(body);

        window.WindowStyle = WindowStyle.None;
        window.ResizeMode = ResizeMode.NoResize;
        window.ShowInTaskbar = false;
        window.SnapsToDevicePixels = true;
        window.UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(window, TextFormattingMode.Display);

        WindowChrome.SetWindowChrome(window, new WindowChrome
        {
            CaptionHeight = 40,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });

        var layout = new Grid();
        layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var caption = new Grid();
        caption.Children.Add(new TextBlock
        {
            Text = window.Title,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = ThemeManager.GetBrush("TextPrimaryBrush"),
            Margin = new Thickness(16, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center
        });

        var close = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Width = 28,
            Height = 28,
            Margin = new Thickness(0, 0, 6, 0),
            Focusable = true
        };

        if (Application.Current?.TryFindResource("ModalCloseButtonStyle") is Style closeStyle)
        {
            close.Style = closeStyle;
        }
        else
        {
            close.Background = Brushes.Transparent;
            close.Foreground = ThemeManager.GetBrush("TextSecondaryBrush");
            close.BorderThickness = new Thickness(0);
        }

        WindowChrome.SetIsHitTestVisibleInChrome(close, true);

        var closeGlyph = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 3,3 L 13,13 M 13,3 L 3,13"),
            StrokeThickness = 1.2,
            Width = 10,
            Height = 10,
            Stretch = Stretch.Uniform
        };
        closeGlyph.SetBinding(
            System.Windows.Shapes.Shape.StrokeProperty,
            new Binding(nameof(Control.Foreground))
            {
                RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Button), 1)
            });
        close.Content = closeGlyph;

        var closeLabel = Application.Current?.TryFindResource("loc.close") as string ?? "Close";
        close.ToolTip = closeLabel;
        AutomationProperties.SetName(close, closeLabel);
        close.Click += (_, _) => window.Close();

        caption.Children.Add(close);
        Grid.SetRow(caption, 0);
        layout.Children.Add(caption);

        Grid.SetRow(body, 1);
        layout.Children.Add(body);

        var frame = new Border
        {
            Background = ThemeManager.GetBrush("GlassCanvasGradient"),
            BorderBrush = ThemeManager.GetBrush("GlassBorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            SnapsToDevicePixels = true,
            Child = layout
        };

        window.Content = frame;
    }
}
