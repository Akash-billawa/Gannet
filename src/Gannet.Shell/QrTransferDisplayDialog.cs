using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Gannet.Core.QrTransfer;
using Microsoft.Win32;

namespace Gannet.Shell;

/// <summary>
/// Pure playback index and progress formatting helpers for multi-QR display.
/// </summary>
public static class QrPlaybackController
{
    public static int Next(int index, int count)
    {
        if (count <= 0)
        {
            return 0;
        }

        int normalized = ((index % count) + count) % count;
        return (normalized + 1) % count;
    }

    public static int Previous(int index, int count)
    {
        if (count <= 0)
        {
            return 0;
        }

        int normalized = ((index % count) + count) % count;
        return (normalized - 1 + count) % count;
    }

    public static bool ShouldAdvance(TimeSpan elapsed, int intervalMs) =>
        intervalMs > 0 && elapsed.TotalMilliseconds >= intervalMs;

    public static string FormatProgress(int index, int count)
    {
        if (count <= 0)
        {
            return "No parts";
        }

        int clamped = Math.Clamp(index, 0, count - 1);
        return $"Part {clamped + 1} of {count}";
    }
}

/// <summary>
/// Displays single or multi-part QR transfer codes with auto-advance, manual navigation, copy, and PNG export.
/// </summary>
internal sealed class QrTransferDisplayDialog : Window
{
    private static readonly int[] IntervalOptionsMs = [400, 800, 1500, 2500, 12000];

    private readonly IReadOnlyList<(int PartIndex, string Envelope)> _parts;
    private readonly Image _image;
    private readonly TextBlock _progress;
    private readonly ProgressBar _bar;
    private readonly TextBlock _intervalLabel;
    private readonly ComboBox _interval;
    private readonly ComboBox _partPicker;
    private readonly Button _prevButton;
    private readonly Button _nextButton;
    private readonly Button _pauseButton;
    private readonly Button _copyButton;
    private readonly Button _saveOneButton;
    private readonly Button _saveAllButton;
    private readonly TextBlock _status;
    private readonly DispatcherTimer _timer;

    private int _currentIndex;
    private bool _updatingPicker;

    public QrTransferDisplayDialog(IReadOnlyList<string> envelopes, string title = "Share via QR")
    {
        Title = string.IsNullOrWhiteSpace(title) ? "Share via QR" : title;
        AutomationProperties.SetAutomationId(this, "QrTransferDisplayDialog");
        AutomationProperties.SetName(this, Title);

        Width = 480;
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

        _parts = ParseAndSortEnvelopes(envelopes);

        _image = new Image
        {
            Stretch = Stretch.Uniform,
            Width = 320,
            Height = 320,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        AutomationProperties.SetAutomationId(_image, "QrDisplay_Image");
        AutomationProperties.SetName(_image, "QR code image");

        _progress = new TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 10, 0, 4)
        };
        AutomationProperties.SetAutomationId(_progress, "QrDisplay_Progress");
        AutomationProperties.SetName(_progress, "Transfer part progress");

        _bar = new ProgressBar
        {
            Minimum = 0,
            Maximum = Math.Max(1, _parts.Count),
            Height = 6,
            Margin = new Thickness(0, 0, 0, 10)
        };
        AutomationProperties.SetAutomationId(_bar, "QrDisplay_ProgressBar");
        AutomationProperties.SetName(_bar, "Transfer progress bar");

        _partPicker = new ComboBox { MinWidth = 110, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetAutomationId(_partPicker, "QrDisplay_PartPicker");
        AutomationProperties.SetName(_partPicker, "Select part");
        for (int i = 0; i < _parts.Count; i++)
        {
            _partPicker.Items.Add($"Part {i + 1}");
        }

        _intervalLabel = new TextBlock
        {
            Text = "Auto-play every 12000 ms",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        AutomationProperties.SetAutomationId(_intervalLabel, "QrDisplay_IntervalLabel");
        AutomationProperties.SetName(_intervalLabel, "Auto-play interval");

        _interval = new ComboBox { MinWidth = 90 };
        AutomationProperties.SetAutomationId(_interval, "QrDisplay_Interval");
        AutomationProperties.SetName(_interval, "Auto-play interval milliseconds");
        foreach (int ms in IntervalOptionsMs)
        {
            _interval.Items.Add(ms);
        }
        _interval.SelectedItem = 12000;

        _prevButton = MakeButton("Previous", "QrDisplay_Previous", "Previous part", "DialogSecondaryButtonStyle");
        _nextButton = MakeButton("Next", "QrDisplay_Next", "Next part", "DialogSecondaryButtonStyle");
        _pauseButton = MakeButton("Pause", "QrDisplay_Pause", "Pause or resume auto-play", "DialogSecondaryButtonStyle");
        _copyButton = MakeButton("Copy payload", "QrDisplay_Copy", "Copy payload", "DialogSecondaryButtonStyle");
        _saveOneButton = MakeButton("Save current QR", "QrDisplay_SaveOne", "Save current QR image", "DialogSecondaryButtonStyle");
        _saveAllButton = MakeButton("Save all QR images", "QrDisplay_SaveAll", "Save all QR images", "DialogSecondaryButtonStyle");
        var closeButton = MakeButton("Close", "QrDisplay_Close", "Close", "DialogPrimaryButtonStyle");
        closeButton.IsCancel = true;

        var navRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        };
        navRow.Children.Add(_partPicker);
        navRow.Children.Add(_prevButton);
        navRow.Children.Add(_pauseButton);
        navRow.Children.Add(_nextButton);

        var intervalRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10)
        };
        intervalRow.Children.Add(_intervalLabel);
        intervalRow.Children.Add(_interval);

        var exportRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 10)
        };
        exportRow.Children.Add(_copyButton);
        exportRow.Children.Add(_saveOneButton);
        exportRow.Children.Add(_saveAllButton);

        _status = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 8)
        };
        AutomationProperties.SetAutomationId(_status, "QrDisplay_Status");
        AutomationProperties.SetName(_status, "Status");

        var closeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 4, 0, 0)
        };
        closeRow.Children.Add(closeButton);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(_image);
        root.Children.Add(_progress);
        root.Children.Add(_bar);
        root.Children.Add(navRow);
        root.Children.Add(intervalRow);
        root.Children.Add(exportRow);
        root.Children.Add(_status);
        root.Children.Add(closeRow);
        CodeDialogFrame.Apply(this, root);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(12000) };
        _timer.Tick += (_, _) => ShowPart(QrPlaybackController.Next(_currentIndex, _parts.Count));

        _prevButton.Click += (_, _) => ShowPart(QrPlaybackController.Previous(_currentIndex, _parts.Count));
        _nextButton.Click += (_, _) => ShowPart(QrPlaybackController.Next(_currentIndex, _parts.Count));
        _pauseButton.Click += (_, _) => TogglePlayback();
        _copyButton.Click += (_, _) => CopyPayload();
        _saveOneButton.Click += (_, _) => SaveCurrentQr();
        _saveAllButton.Click += (_, _) => SaveAllQr();

        _partPicker.SelectionChanged += (_, _) =>
        {
            if (_updatingPicker || _partPicker.SelectedIndex < 0)
            {
                return;
            }

            StopAutoPlay();
            ShowPart(_partPicker.SelectedIndex);
        };

        _interval.SelectionChanged += (_, _) =>
        {
            if (_interval.SelectedItem is int ms && ms >= 400)
            {
                _timer.Interval = TimeSpan.FromMilliseconds(ms);
                _intervalLabel.Text = $"Auto-play every {ms} ms";
            }
        };

        Closed += (_, _) => _timer.Stop();

        InitializeDisplayState(navRow, intervalRow);
    }

    private void InitializeDisplayState(UIElement navRow, UIElement intervalRow)
    {
        if (_parts.Count == 0)
        {
            _progress.Text = QrPlaybackController.FormatProgress(0, 0);
            _status.Text = "No valid QR transfer parts were found.";
            _bar.Value = 0;
            navRow.Visibility = Visibility.Collapsed;
            intervalRow.Visibility = Visibility.Collapsed;
            _prevButton.IsEnabled = false;
            _nextButton.IsEnabled = false;
            _pauseButton.IsEnabled = false;
            _partPicker.IsEnabled = false;
            _interval.IsEnabled = false;
            _copyButton.IsEnabled = false;
            _saveOneButton.IsEnabled = false;
            _saveAllButton.IsEnabled = false;
            return;
        }

        if (_parts.Count == 1)
        {
            navRow.Visibility = Visibility.Collapsed;
            intervalRow.Visibility = Visibility.Collapsed;
            _prevButton.IsEnabled = false;
            _nextButton.IsEnabled = false;
            _pauseButton.IsEnabled = false;
            _partPicker.IsEnabled = false;
            _interval.IsEnabled = false;
            _saveAllButton.IsEnabled = false;
            ShowPart(0);
            return;
        }

        ShowPart(0);
        _timer.Start();
    }

    private void ShowPart(int index)
    {
        if (_parts.Count == 0)
        {
            return;
        }

        _currentIndex = Math.Clamp(index, 0, _parts.Count - 1);
        _progress.Text = QrPlaybackController.FormatProgress(_currentIndex, _parts.Count);
        _bar.Value = _currentIndex + 1;

        _updatingPicker = true;
        _partPicker.SelectedIndex = _currentIndex;
        _updatingPicker = false;

        _image.Source = TryRenderEnvelope(_parts[_currentIndex].Envelope, out string? error);
        if (error is not null)
        {
            _status.Text = error;
        }
    }

    private void TogglePlayback()
    {
        if (_parts.Count <= 1)
        {
            return;
        }

        if (_timer.IsEnabled)
        {
            StopAutoPlay();
        }
        else
        {
            _timer.Start();
            _pauseButton.Content = "Pause";
        }
    }

    private void StopAutoPlay()
    {
        _timer.Stop();
        _pauseButton.Content = "Resume";
    }

    private void CopyPayload()
    {
        try
        {
            string joined = string.Join(Environment.NewLine, _parts.Select(p => p.Envelope));
            Clipboard.SetText(joined);
            _status.Text = "Copied";
        }
        catch
        {
            _status.Text = "Copy failed";
        }
    }

    private void SaveCurrentQr()
    {
        if (_parts.Count == 0)
        {
            return;
        }

        try
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save current QR image",
                Filter = "PNG image (*.png)|*.png",
                DefaultExt = ".png",
                FileName = "gannet-transfer.png"
            };
            if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FileName))
            {
                return;
            }

            BitmapSource? bitmap = TryRenderEnvelope(_parts[_currentIndex].Envelope, out string? error);
            if (bitmap is null)
            {
                _status.Text = error ?? "Could not render QR image.";
                return;
            }

            QrCodeImage.SavePng(bitmap, dialog.FileName);
            _status.Text = "Saved QR image.";
        }
        catch
        {
            _status.Text = "Could not save QR image.";
        }
    }

    private void SaveAllQr()
    {
        if (_parts.Count == 0)
        {
            return;
        }

        try
        {
            var dialog = new SaveFileDialog
            {
                Title = "Save all QR images",
                Filter = "PNG image (*.png)|*.png",
                DefaultExt = ".png",
                FileName = "gannet-qr.png"
            };
            if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FileName))
            {
                return;
            }

            string dir = Path.GetDirectoryName(dialog.FileName) ?? "";
            string baseName = Path.GetFileNameWithoutExtension(dialog.FileName);
            if (string.IsNullOrWhiteSpace(baseName))
            {
                baseName = "gannet-qr";
            }

            for (int i = 0; i < _parts.Count; i++)
            {
                BitmapSource? bitmap = TryRenderEnvelope(_parts[i].Envelope, out string? error);
                if (bitmap is null)
                {
                    _status.Text = error ?? "Could not render QR image.";
                    return;
                }

                string partPath = Path.Combine(dir, $"{baseName}-{i + 1}.png");
                QrCodeImage.SavePng(bitmap, partPath);
            }

            _status.Text = $"Saved {_parts.Count} QR image(s).";
        }
        catch
        {
            _status.Text = "Could not save QR images.";
        }
    }

    private static BitmapSource? TryRenderEnvelope(string envelope, out string? error)
    {
        try
        {
            QrMatrix matrix = QrCodeMatrix.Encode(envelope);
            bool darkTheme = string.Equals(ThemeManager.CurrentTheme, "dark", StringComparison.OrdinalIgnoreCase);
            error = null;
            return QrCodeImage.Render(matrix, darkTheme);
        }
        catch
        {
            error = "Part exceeds QR symbol capacity.";
            return null;
        }
    }

    private static IReadOnlyList<(int PartIndex, string Envelope)> ParseAndSortEnvelopes(IReadOnlyList<string>? envelopes)
    {
        if (envelopes is null || envelopes.Count == 0)
        {
            return Array.Empty<(int, string)>();
        }

        var parsed = new List<(int PartIndex, string Envelope)>();
        foreach (string raw in envelopes)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            QrTransferParseResult result = QrTransferProtocol.Parse(raw);
            if (result.Success && result.Envelope is not null)
            {
                parsed.Add((result.Envelope.PartIndex, raw));
            }
        }

        parsed.Sort((a, b) => a.PartIndex.CompareTo(b.PartIndex));
        return parsed.AsReadOnly();
    }

    private Button MakeButton(string text, string automationId, string automationName, string styleKey)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 76,
            Padding = new Thickness(12, 6, 12, 6),
            Margin = new Thickness(4, 0, 4, 0)
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, automationName);
        DialogButtonStyles.TryApply(this, button, styleKey);
        return button;
    }
}
