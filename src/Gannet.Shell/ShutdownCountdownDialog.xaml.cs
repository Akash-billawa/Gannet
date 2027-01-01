using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Gannet.Core.Processes;

namespace Gannet.Shell;

// Final confirmation before the OS shutdown. Visible for the whole countdown;
// closing it, pressing Abort, or Esc (handled as Cancel via the default
// IsCancel behavior) stops the scheduled shutdown. Only if the countdown
// reaches zero does Gannet exec `shutdown /s /t 1`.
public enum ShutdownArmScope
{
    PerDownload,
    AllDownloads
}

public partial class ShutdownCountdownDialog : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private int _secondsLeft = 120;
    private bool _aborted;

    // Returns true when the countdown ran to completion and the OS shutdown
    // was requested; false when the user aborted.
    public static bool ShowShutdownCountdown(Window? owner, ShutdownArmScope scope)
    {
        var dialog = new ShutdownCountdownDialog { Owner = owner };
        dialog.HeaderText.Text = scope == ShutdownArmScope.PerDownload
            ? "Shutdown after this download"
            : Strings.GetOr("power-countdown-title-shutdown", "Gannet will shut down your computer");
        dialog.BodyText.Text = scope == ShutdownArmScope.PerDownload
            ? "The download is finished. The computer will shut down in 120 seconds unless you stop it."
            : "Every download is finished. The computer will shut down in 120 seconds unless you stop it.";
        var result = dialog.ShowDialog();
        return result == true;
    }

    public ShutdownCountdownDialog()
    {
        InitializeComponent();
        SecondsText.Text = _secondsLeft.ToString();
        Closed += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) =>
        {
            _secondsLeft--;
            if (_secondsLeft <= 0)
            {
                _timer.Stop();
                TriggerShutdown();
                DialogResult = true;
                return;
            }
            SecondsText.Text = _secondsLeft.ToString();
            CountdownBar.Value = _secondsLeft;
        };
        _timer.Start();
    }

    private void OnAbort(object sender, RoutedEventArgs e)
    {
        _aborted = true;
        _timer.Stop();
        DialogResult = false;
    }

    private void TriggerShutdown()
    {
        if (_aborted) return;
        try
        {
            // Same mechanism Windows itself uses for a forced sign-off; the
            // abort path (user pressed Abort) simply never gets here.
            Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo("shutdown.exe", "/s /t 1")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            }));
        }
        catch (Exception ex)
        {
            // The countdown ran out but the shutdown could not be requested;
            // surface it instead of dying silently.
            MessageBox.Show(this, Strings.Format("shutdown-schedule-failed", ex.Message),
                Strings.Get("gannet"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
