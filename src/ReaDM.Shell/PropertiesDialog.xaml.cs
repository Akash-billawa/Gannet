using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using ReaDM.Core.Engine;

namespace ReaDM.Shell;

public partial class PropertiesDialog : Window
{
    private readonly bool _identityLocked;
    private bool _initializing = true;
    private bool _authTouched;
    private int _authAnimVersion;

    public PropertiesDialog(DownloadRow row)
    {
        InitializeComponent();
        _identityLocked = row.State is DownloadState.Running or DownloadState.Probing;
        // Long yt-dlp diagnostics can wrap to many lines; keep the auto-height
        // window inside the work area and let the body scroll instead.
        MaxHeight = Math.Max(460, SystemParameters.WorkArea.Height - 48);

        UrlBox.Text = row.Url;
        DescriptionBox.Text = row.Description ?? "";
        SavePathBox.Text = row.TargetPath;
        AuthUserBox.Text = row.AuthUser;
        AuthPassBox.Password = row.AuthPass;
        UseAuthCheck.IsChecked = row.AuthUser.Length > 0 || row.AuthPass.Length > 0;

        AuthUserBox.TextChanged += (_, _) => { if (!_initializing) _authTouched = true; };
        AuthPassBox.PasswordChanged += (_, _) => { if (!_initializing) _authTouched = true; };

        BindTelemetry(row);

        if (_identityLocked)
        {
            UrlBox.IsReadOnly = true;
            SavePathBox.IsReadOnly = true;
            BrowseButton.IsEnabled = false;
            UrlBox.ToolTip = "Stop the download to change the address.";
            SavePathBox.ToolTip = "Stop the download to change the save location.";
            NoteLabel.Text = "Stop this download to change the URL, save path, or server login.";
        }
        else
        {
            NoteLabel.Text = "Changing the URL or save path restarts the transfer.";
        }

        _initializing = false;
        UseAuthCheck.IsEnabled = !_identityLocked;
        UpdateAuthState(animate: false);
    }

    public string Url => UrlBox.Text.Trim();
    public string Description => DescriptionBox.Text.Trim();
    public string SavePath => SavePathBox.Text.Trim();
    public bool AuthEdited => _authTouched;
    public string AuthUser => UseAuthCheck.IsChecked == true ? AuthUserBox.Text.Trim() : "";
    public string AuthPass => UseAuthCheck.IsChecked == true ? AuthPassBox.Password : "";

    private void BindTelemetry(DownloadRow row)
    {
        var isError = row.State == DownloadState.Error;
        StatusBadgeText.Text = row.StateLabel;
        StatusBadge.Background = row.StateTintBrush;
        StatusBadgeText.Foreground = row.StateBrush;
        SizeText.Text = row.SizeText;

        TelemetryCard.Background = (Brush)FindResource(isError
            ? "ModalErrorSurfaceBrush" : "ModalCardBrush");
        TelemetryCard.BorderBrush = (Brush)FindResource(isError
            ? "ModalErrorBorderBrush" : "ModalCardBorderBrush");

        if (isError)
        {
            DiagnosticText.Text = row.ErrorLogText;
            DiagnosticText.Foreground = (Brush)FindResource("ErrorTextBrush");
            DiagnosticText.Visibility = Visibility.Visible;
            CopyErrorButton.Visibility = Visibility.Visible;
            CopyErrorButton.IsEnabled = true;
            return;
        }

        DiagnosticText.Text = row.StatusText;
        DiagnosticText.Foreground = (Brush)FindResource("TextSecondaryBrush");
        var informative = row.State is DownloadState.Running or DownloadState.Probing
            or DownloadState.Paused or DownloadState.Queued;
        DiagnosticText.Visibility = informative ? Visibility.Visible : Visibility.Collapsed;
        CopyErrorButton.Visibility = Visibility.Collapsed;
        CopyErrorButton.IsEnabled = false;
    }

    private async void OnCopyError(object sender, RoutedEventArgs e)
    {
        var text = DiagnosticText.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            CopyErrorButton.Content = "Copied";
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            CopyErrorButton.Content = "Copy failed";
        }
        await System.Threading.Tasks.Task.Delay(1200);
        if (IsLoaded) CopyErrorButton.Content = "Copy error";
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnAuthChanged(object sender, RoutedEventArgs e)
    {
        if (!_initializing) _authTouched = true;
        UpdateAuthState(animate: !_initializing);
    }

    private void UpdateAuthState(bool animate)
    {
        var enabled = UseAuthCheck.IsChecked == true && !_identityLocked;
        AuthUserBox.IsEnabled = enabled;
        AuthPassBox.IsEnabled = enabled;
        SetAuthExpanded(UseAuthCheck.IsChecked == true, animate);
    }

    // Progressive disclosure: Username/Password grow from 0pt with the same
    // critically damped spring Flutter would use (mass 1, stiffness 480,
    // damping 38), so SizeToContent=Height eases the window taller.
    private void SetAuthExpanded(bool expanded, bool animate)
    {
        var version = ++_authAnimVersion;
        AuthFields.BeginAnimation(HeightProperty, null);

        if (!animate)
        {
            if (expanded)
            {
                AuthFields.Visibility = Visibility.Visible;
                AuthFields.Height = double.NaN;
            }
            else
            {
                AuthFields.Visibility = Visibility.Collapsed;
                AuthFields.Height = 0;
            }
            return;
        }

        if (expanded)
        {
            AuthFields.Visibility = Visibility.Visible;
            AuthFields.Height = 0;
            AuthFields.Measure(new Size(
                AuthFields.ActualWidth > 0 ? AuthFields.ActualWidth : Math.Max(1, ActualWidth - 32),
                double.PositiveInfinity));
            var target = Math.Max(AuthFields.DesiredSize.Height, 1);
            var expand = new DoubleAnimation
            {
                From = 0,
                To = target,
                Duration = TimeSpan.FromMilliseconds(550),
                EasingFunction = new SpringEase { Mass = 1.0, Stiffness = 480.0, Damping = 38.0 }
            };
            expand.Completed += (_, _) =>
            {
                if (version != _authAnimVersion) return;
                AuthFields.BeginAnimation(HeightProperty, null);
                AuthFields.Height = double.NaN;
            };
            AuthFields.BeginAnimation(HeightProperty, expand);
        }
        else
        {
            if (AuthFields.Visibility != Visibility.Visible)
            {
                AuthFields.Height = 0;
                return;
            }
            var collapse = new DoubleAnimation
            {
                From = AuthFields.ActualHeight,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(450),
                EasingFunction = new SpringEase { Mass = 1.0, Stiffness = 480.0, Damping = 38.0 }
            };
            collapse.Completed += (_, _) =>
            {
                if (version != _authAnimVersion) return;
                AuthFields.Visibility = Visibility.Collapsed;
                AuthFields.Height = 0;
            };
            AuthFields.BeginAnimation(HeightProperty, collapse);
        }
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var current = SavePathBox.Text.Trim();
        var initial = "";
        try { initial = Path.GetDirectoryName(current) ?? ""; } catch { }
        if (!Directory.Exists(initial))
            initial = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var dialog = new OpenFolderDialog { Title = "Choose save folder", FolderName = initial };
        if (dialog.ShowDialog(this) != true) return;

        var name = "";
        try { name = Path.GetFileName(current); } catch { }
        if (string.IsNullOrWhiteSpace(name)) name = DownloadManager.ExtractFileName(UrlBox.Text.Trim());
        SavePathBox.Text = Path.Combine(dialog.FolderName, name);
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps
                && !FtpProtocol.IsFtp(uri))
            || uri.Host.Length == 0)
        {
            MessageBox.Show(this, Strings.Get("enter-valid-url-or-ftp"), Strings.Get("properties"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var savePath = SavePathBox.Text.Trim();
        if (!Path.IsPathFullyQualified(savePath))
        {
            MessageBox.Show(this, Strings.Get("enter-full-save-path"), Strings.Get("properties"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            savePath = Path.GetFullPath(savePath);
        }
        catch (Exception)
        {
            MessageBox.Show(this, Strings.Get("enter-valid-save-path"), Strings.Get("properties"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var fileName = Path.GetFileName(savePath);
        if (fileName.Length == 0 || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            MessageBox.Show(this, Strings.Get("enter-valid-file-name-in-save-path"), Strings.Get("properties"),
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        SavePathBox.Text = savePath;
        DialogResult = true;
    }
}

/// <summary>
/// Step response of a mass/spring/damper system, normalized to [0,1] over the
/// animation duration. Slightly underdamped at the dialog's tuning, which
/// gives the 0.4% overshoot Flutter's SpringSimulation shows on expansion.
/// </summary>
public sealed class SpringEase : EasingFunctionBase
{
    public double Mass { get; set; } = 1.0;
    public double Stiffness { get; set; } = 480.0;
    public double Damping { get; set; } = 38.0;
    public double DurationSeconds { get; set; } = 0.55;

    protected override double EaseInCore(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        var w0 = Math.Sqrt(Math.Max(Stiffness, 0.0001) / Math.Max(Mass, 0.0001));
        var zeta = Damping / (2 * Math.Sqrt(Math.Max(Stiffness * Mass, 0.0001)));
        var time = t * Math.Max(DurationSeconds, 0.0001);
        if (zeta < 1)
        {
            var wd = w0 * Math.Sqrt(1 - zeta * zeta);
            return 1 - Math.Exp(-zeta * w0 * time)
                * (Math.Cos(wd * time) + (zeta * w0 / wd) * Math.Sin(wd * time));
        }
        // Critically damped / overdamped: no oscillation.
        if (Math.Abs(zeta - 1) < 0.0001)
        {
            return 1 - Math.Exp(-w0 * time) * (1 + w0 * time);
        }
        var r1 = -w0 * (zeta - Math.Sqrt(zeta * zeta - 1));
        var r2 = -w0 * (zeta + Math.Sqrt(zeta * zeta - 1));
        return 1 - (r2 * Math.Exp(r1 * time) - r1 * Math.Exp(r2 * time)) / (r2 - r1);
    }

    protected override Freezable CreateInstanceCore() => new SpringEase
    {
        Mass = Mass,
        Stiffness = Stiffness,
        Damping = Damping,
        DurationSeconds = DurationSeconds
    };
}
