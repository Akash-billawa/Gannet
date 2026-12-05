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
        var verb = action switch
        {
            PostQueueActionKind.ShutdownSystem => "Shutting down",
            PostQueueActionKind.SleepSystem => "Putting the PC to sleep",
            PostQueueActionKind.HibernateSystem => "Hibernating",
            _ => "Closing Gannet"
        };
        ActionText.Text = $"{verb} in {Math.Max(0, remainingSeconds)} seconds…";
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
