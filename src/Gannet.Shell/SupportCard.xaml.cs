using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Gannet.Shell.Services;

namespace Gannet.Shell;

public partial class SupportCard : UserControl
{
    private static readonly Color BrandNormalColor = Color.FromRgb(0xFF, 0xDD, 0x00);
    private static readonly Color BrandHoverColor = Color.FromRgb(0xF2, 0xD2, 0x00);
    private static readonly Color BrandPressedColor = Color.FromRgb(0xE8, 0xC7, 0x00);

    private readonly IUrlLauncher _launcher;
    private readonly SolidColorBrush _brandBrush;

    public SupportCard() : this(new SystemUrlLauncher())
    {
    }

    public SupportCard(IUrlLauncher launcher)
    {
        ArgumentNullException.ThrowIfNull(launcher);
        _launcher = launcher;
        _brandBrush = new SolidColorBrush(BrandNormalColor);

        InitializeComponent();
        SupportButton.Background = _brandBrush;
    }

    private void TryOpen(string url)
    {
        OpenFailedText.Visibility = Visibility.Collapsed;
        if (_launcher.Open(url))
            return;

        try
        {
            Clipboard.SetText(url);
        }
        catch
        {
            // Clipboard access can fail if another process holds it; still show fallback hint.
        }

        OpenFailedText.Visibility = Visibility.Visible;
    }

    private void AnimateBrandColor(Color target)
    {
        if (!SystemParameters.ClientAreaAnimation)
        {
            _brandBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _brandBrush.Color = target;
            return;
        }

        var animation = new ColorAnimation(target, TimeSpan.FromMilliseconds(120));
        _brandBrush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
    }

    private void OnSupportMouseEnter(object sender, MouseEventArgs e)
        => AnimateBrandColor(BrandHoverColor);

    private void OnSupportMouseLeave(object sender, MouseEventArgs e)
        => AnimateBrandColor(BrandNormalColor);

    private void OnSupportPreviewMouseDown(object sender, MouseButtonEventArgs e)
        => AnimateBrandColor(BrandPressedColor);

    private void OnSupportPreviewMouseUp(object sender, MouseButtonEventArgs e)
        => AnimateBrandColor(SupportButton.IsMouseOver ? BrandHoverColor : BrandNormalColor);

    private void OnSupportClick(object sender, RoutedEventArgs e)
        => TryOpen(SupportUrls.BuyMeACoffee);

    private void OnGitHubMouseEnter(object sender, MouseEventArgs e)
        => GitHubText.TextDecorations = TextDecorations.Underline;

    private void OnGitHubMouseLeave(object sender, MouseEventArgs e)
        => GitHubText.TextDecorations = null;

    private void OnGitHubClick(object sender, RoutedEventArgs e)
        => TryOpen(SupportUrls.GitHubRepo);

    internal void SimulateSupportClick() => OnSupportClick(this, new RoutedEventArgs());

    internal void SimulateGitHubClick() => OnGitHubClick(this, new RoutedEventArgs());
}
