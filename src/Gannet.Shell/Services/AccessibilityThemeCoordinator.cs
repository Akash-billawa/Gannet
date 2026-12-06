using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Gannet.Shell.Services;

/// <summary>
/// WP-M4 / REQ-A11Y-001: Windows High Contrast + Reduced Motion awareness.
/// Exposes system-safe brushes and zero-duration animations without custom
/// overlays that would become unreadable in High Contrast mode.
/// </summary>
public sealed class AccessibilityThemeCoordinator
{
    public static bool IsHighContrast => SystemParameters.HighContrast;
    public static bool IsReducedMotion => !SystemParameters.ClientAreaAnimation;

    public static Brush SafeBackgroundBrush
        => IsHighContrast ? SystemColors.WindowBrush : Brushes.Transparent;

    public static Brush SafeForegroundBrush
        => IsHighContrast ? SystemColors.WindowTextBrush : SystemColors.ControlTextBrush;

    public static Duration SafeDuration(Duration requested)
        => IsReducedMotion ? new Duration(TimeSpan.Zero) : requested;

    public event EventHandler? AccessibilitySettingsChanged;

    public AccessibilityThemeCoordinator()
    {
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(SystemParameters.HighContrast)
            or nameof(SystemParameters.ClientAreaAnimation))
        {
            AccessibilitySettingsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Apply(Control root)
    {
        if (root is null) return;
        if (IsHighContrast)
        {
            root.Background = SafeBackgroundBrush;
            root.Foreground = SafeForegroundBrush;
        }
        if (root is DispatcherObject dispatcher && dispatcher.CheckAccess() is false)
            return;
    }
}
