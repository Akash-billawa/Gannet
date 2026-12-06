using System.Windows;
using System.Windows.Controls;

namespace Gannet.Shell;

// One home for the dialog button style lookup. The primary/secondary styles come
// from the theme dictionaries; the lookup has to run against the dialog because
// buttons are still parentless at the point they are styled, and a missing theme
// (design time, startup, High Contrast fallback) has to degrade to plain chrome
// instead of throwing.
internal static class DialogButtonStyles
{
    public static void TryApply(FrameworkElement scope, Button button, string resourceKey)
    {
        try
        {
            if (scope.FindResource(resourceKey) is Style style)
            {
                button.Style = style;
                button.SetResourceReference(FrameworkElement.StyleProperty, resourceKey);
            }
        }
        catch
        {
            // Keep plain button styling if theme resources are unavailable.
        }
    }
}
