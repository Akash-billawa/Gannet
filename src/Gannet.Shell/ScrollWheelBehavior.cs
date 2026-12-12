using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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
        if (d is ScrollViewer sv)
        {
            sv.PreviewMouseWheel -= OnPreviewMouseWheel;
            if (e.NewValue is true)
            {
                sv.PreviewMouseWheel += OnPreviewMouseWheel;
            }
        }
        else if (d is TextBoxBase tb)
        {
            tb.PreviewMouseWheel -= OnTextBoxPreviewMouseWheel;
            if (e.NewValue is true)
            {
                tb.PreviewMouseWheel += OnTextBoxPreviewMouseWheel;
            }
        }
    }

    public static double WheelPixels(int delta) => -delta * 0.45;

    public static double ClampWheelTarget(double offset, int delta, double scrollableHeight)
        => Math.Clamp(offset + WheelPixels(delta), 0, Math.Max(0, scrollableHeight));

    public static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        if (sender is not ScrollViewer sv) return;
        if (sv.ScrollableHeight <= 0) return;
        var source = e.OriginalSource as DependencyObject;
        if (!ReferenceEquals(FindAncestor<ScrollViewer>(source), sv))
        {
            var tb = FindAncestor<TextBoxBase>(source);
            if (tb is null || !IsDescendantOf(sv, tb)) return;
        }
        var target = ClampWheelTarget(sv.VerticalOffset, e.Delta, sv.ScrollableHeight);
        if (target == sv.VerticalOffset) return;
        sv.ScrollToVerticalOffset(target);
        e.Handled = true;
    }

    public static void OnTextBoxPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled) return;
        if (sender is not TextBoxBase tb) return;

        var sv = FindContentScrollViewer(tb);
        if (sv is not null && sv.ScrollableHeight > 0)
        {
            var t = ClampWheelTarget(sv.VerticalOffset, e.Delta, sv.ScrollableHeight);
            if (t != sv.VerticalOffset)
            {
                sv.ScrollToVerticalOffset(t);
                e.Handled = true;
                return;
            }
        }

        var outer = FindAncestor<ScrollViewer>(tb);
        if (outer is not null && outer.ScrollableHeight > 0)
        {
            var t2 = ClampWheelTarget(outer.VerticalOffset, e.Delta, outer.ScrollableHeight);
            if (t2 != outer.VerticalOffset)
            {
                outer.ScrollToVerticalOffset(t2);
                e.Handled = true;
            }
        }
    }

    private static ScrollViewer? FindContentScrollViewer(TextBoxBase tb)
    {
        if (tb.Template?.FindName("PART_ContentHost", tb) is ScrollViewer host)
        {
            return host;
        }

        var stack = new Stack<DependencyObject>();
        stack.Push(tb);
        var visited = 0;
        while (stack.Count > 0 && visited < 1000)
        {
            var current = stack.Pop();
            visited++;
            if (!ReferenceEquals(current, tb) && current is ScrollViewer sv)
            {
                return sv;
            }

            if (current is Visual visual)
            {
                var count = VisualTreeHelper.GetChildrenCount(visual);
                for (var i = count - 1; i >= 0; i--)
                {
                    stack.Push(VisualTreeHelper.GetChild(visual, i));
                }
            }
        }

        return null;
    }

    private static bool IsDescendantOf(DependencyObject child, DependencyObject ancestor)
    {
        var dep = GetParentSafe(child);
        while (dep is not null)
        {
            if (ReferenceEquals(dep, ancestor)) return true;
            dep = GetParentSafe(dep);
        }
        return false;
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
