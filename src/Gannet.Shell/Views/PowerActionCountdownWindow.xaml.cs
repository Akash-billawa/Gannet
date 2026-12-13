using System.Windows;
using Gannet.Core.I18n;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;

namespace Gannet.Shell.Views;

/// <summary>WP-M3b: 60-second cancellable, accessible power-action countdown.</summary>
public sealed partial class PowerActionCountdownWindow : Window
{
    private readonly IPowerActionGuard _guard;

    public PowerActionCountdownWindow(IPowerActionGuard guard, ILocalizationService? localization = null)
    {
        InitializeComponent();
        _guard = guard;
        if (localization?.IsRightToLeft == true) FlowDirection = FlowDirection.RightToLeft;
    }

    public void Begin(PostQueueActionKind action, int remainingSeconds)
    {
        var (titleKey, fallbackTitle, verbKey, fallbackVerb) = action switch
        {
            PostQueueActionKind.ShutdownSystem => (
                "power-countdown-title-shutdown",
                "Gannet will shut down your computer",
                "power-countdown-verb-shutdown",
                "Shutting down"),
            PostQueueActionKind.SleepSystem => (
                "power-countdown-title-sleep",
                "Gannet will put your computer to sleep",
                "power-countdown-verb-sleep",
                "Going to sleep"),
            PostQueueActionKind.HibernateSystem => (
                "power-countdown-title-hibernate",
                "Gannet will hibernate your computer",
                "power-countdown-verb-hibernate",
                "Hibernating"),
            _ => ("gannet", "Gannet", string.Empty, "Closing Gannet")
        };

        var title = Strings.GetOr(titleKey, fallbackTitle);
        CaptionText.Text = title;
        Title = title;

        var reason = _guard.ActiveReason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            reason = Strings.GetOr("power-countdown-reason-downloads", "All downloads are finished.");
        }
        else if (!reason.EndsWith('.'))
        {
            reason += ".";
        }

        var verb = string.IsNullOrEmpty(verbKey)
            ? fallbackVerb
            : Strings.GetOr(verbKey, fallbackVerb);
        var seconds = Math.Max(0, remainingSeconds);
        ActionText.Text = $"{reason} {verb} in {seconds} s";
        CountdownBar.Value = Math.Clamp(remainingSeconds, 0, 60);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        _guard.CancelCountdown("CanceledByUser");
        Close();
    }

    private async void Proceed_Click(object sender, RoutedEventArgs e)
    {
        await _guard.ExecuteImmediatelyAsync().ConfigureAwait(true);
        Close();
    }
}
