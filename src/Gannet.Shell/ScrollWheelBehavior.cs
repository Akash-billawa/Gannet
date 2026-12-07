using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Gannet.Shell;

public static class ScrollWheelBehavior
{
    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(ScrollWheelBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ScrollViewer sv) return;
        sv.PreviewMouseWheel -= OnPreviewMouseWheel;
        if (e.NewValue is true)
        {
            sv.PreviewMouseWheel += OnPreviewMouseWheel;
        }
    }

    public static double WheelPixels(int delta) => -delta * 0.45;

    public static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer sv) return;
        if (sv.ScrollableHeight <= 0) return;
        if (!ReferenceEquals(FindAncestor<ScrollViewer>(e.OriginalSource as DependencyObject), sv)) return;
        var target = Math.Clamp(sv.VerticalOffset + WheelPixels(e.Delta), 0, sv.ScrollableHeight);
        if (target == sv.VerticalOffset) return;
        sv.ScrollToVerticalOffset(target);
        e.Handled = true;
    }

    private static DependencyObject? GetParentSafe(DependencyObject dep)
    {
        try
        {
            if (dep is ContentElement contentElement)
                return ContentOperations.GetParent(contentElement)
                    ?? LogicalTreeHelper.GetParent(contentElement);
            if (dep is Visual visual)
                return (DependencyObject?)VisualTreeHelper.GetParent(visual)
                    ?? LogicalTreeHelper.GetParent(visual);
            return LogicalTreeHelper.GetParent(dep);
        }
        catch
        {
            return null;
        }
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        var dep = source;
        while (dep is not null && dep is not T)
        {
            dep = GetParentSafe(dep);
        }
        return dep as T;
    }
}
