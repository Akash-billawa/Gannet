using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gannet.Shell;

/// <summary>
/// Modal progress dialog shown while establishing a temporary public QR download tunnel.
/// </summary>
internal sealed class QrTunnelProgressDialog : Window
{
    private readonly CancellationTokenSource _cancellation;
    private volatile bool _taskCompleted;

    public QrTunnelProgressDialog(CancellationTokenSource cancellation)
    {
        _cancellation = cancellation ?? throw new ArgumentNullException(nameof(cancellation));

        Title = "Creating public link";
        AutomationProperties.SetAutomationId(this, "QrTunnelProgressDialog");
        AutomationProperties.SetName(this, "Creating public link");

        Width = 460;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        Brush canvasBrush = ThemeManager.GetBrush("ModalCanvasBrush");
        Background = ReferenceEquals(canvasBrush, Brushes.Gray)
            ? new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1A))
            : canvasBrush;
        Foreground = ThemeManager.GetBrush("TextPrimaryBrush");

        SourceInitialized += (_, _) => ThemeManager.ApplyWindowChrome(this, ThemeManager.CurrentTheme);

        var statusBlock = new TextBlock
        {
            Text = "Creating a temporary public download link via pinggy.io. This usually takes a few seconds.",
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(statusBlock, "QrTunnel_Status");
        AutomationProperties.SetName(statusBlock, "Public link status");

        var progressBar = new ProgressBar
        {
            IsIndeterminate = true,
            Height = 6,
            Margin = new Thickness(0, 14, 0, 0)
        };
        AutomationProperties.SetAutomationId(progressBar, "QrTunnel_Progress");
        AutomationProperties.SetName(progressBar, "Creating public link progress");

        var cancelButton = new Button
        {
            Content = "Cancel",
            IsCancel = true,
            MinWidth = 84,
            Padding = new Thickness(14, 6, 14, 6)
        };
        AutomationProperties.SetAutomationId(cancelButton, "QrTunnel_Cancel");
        AutomationProperties.SetName(cancelButton, "Cancel");
        DialogButtonStyles.TryApply(this, cancelButton, "DialogSecondaryButtonStyle");
        cancelButton.Click += (_, _) =>
        {
            if (!_taskCompleted)
            {
                CancelRequested = true;
                CancelSafely();
            }

            Close();
        };

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        buttonRow.Children.Add(cancelButton);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(statusBlock);
        root.Children.Add(progressBar);
        root.Children.Add(buttonRow);
        CodeDialogFrame.Apply(this, root);

        Loaded += (_, _) =>
        {
            if (_taskCompleted && IsVisible)
            {
                Close();
            }
        };
    }

    public bool CancelRequested { get; private set; }

    public void Track(Task task)
    {
        ArgumentNullException.ThrowIfNull(task);

        _ = task.ContinueWith(
            _ =>
            {
                _taskCompleted = true;
                try
                {
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (IsVisible)
                        {
                            Close();
                        }
                    }));
                }
                catch (InvalidOperationException)
                {
                    // Ignore if the dispatcher has already shut down.
                }
            },
            CancellationToken.None,
            TaskContinuationOptions.None,
            TaskScheduler.Default);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_taskCompleted)
        {
            CancelRequested = true;
            CancelSafely();
        }

        base.OnClosing(e);
    }

    private void CancelSafely()
    {
        try
        {
            _cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}
