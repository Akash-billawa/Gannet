using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Gannet.Core.Updates;

namespace Gannet.Installer
{
    public partial class MainWindow : Window
    {
        private enum WorkKind { None, Install, Uninstall }

        private static readonly Brush GreenBrush = CreateFrozenBrush(0x4A, 0xDE, 0x80);
        private static readonly Brush TealBrush = CreateFrozenBrush(0x2D, 0xD4, 0xBF);
        private static readonly Brush MutedBrush = CreateFrozenBrush(0x64, 0x74, 0x8B);
        private static readonly Brush RedBrush = CreateFrozenBrush(0xF8, 0x71, 0x71);
        private static readonly Brush WhiteBrush = CreateFrozenBrush(0xFF, 0xFF, 0xFF);
        private static readonly Brush SecondaryBrush = CreateFrozenBrush(0x9A, 0xA7, 0xB8);
        private static readonly Brush DoneLabelBrush = CreateFrozenBrush(0xCB, 0xD5, 0xE1);

        private readonly DispatcherTimer _timer;
        private readonly DispatcherTimer _autoCloseTimer;
        private readonly List<string> _log = new();
        private bool _busy;
        private WorkKind _work = WorkKind.None;
        private DateTime _startedUtc;
        private int _activeStepIndex;

        public MainWindow()
        {
            InitializeComponent();
            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _timer.Tick += (_, _) =>
            {
                var elapsed = DateTime.UtcNow - _startedUtc;
                if (elapsed < TimeSpan.Zero)
                {
                    elapsed = TimeSpan.Zero;
                }
                ElapsedText.Text = $"{(int)elapsed.TotalMinutes}:{elapsed.Seconds:D2}";
                if (_busy)
                {
                    try
                    {
                        var text = string.Join(Environment.NewLine, _log.ToArray());
                        if (!string.IsNullOrEmpty(text) && StatusBox.Text != text)
                        {
                            StatusBox.Text = text;
                        }
                    }
                    catch { }
                }
            };
            _autoCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _autoCloseTimer.Tick += (_, _) =>
            {
                _autoCloseTimer.Stop();
                Close();
            };
            Loaded += (_, _) => { if (!_busy && _work == WorkKind.None) ShowReady(); };
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            _autoCloseTimer.Stop();
            if (_busy)
            {
                e.Cancel = true;
                return;
            }
            base.OnClosing(e);
        }

        private static SolidColorBrush CreateFrozenBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private void ShowReady()
        {
            _autoCloseTimer.Stop();
            var hasVersion = InstallerOps.TryGetInstalledVersion(out var installed);
            var installPresent = Directory.Exists(InstallerOps.InstallRoot) || File.Exists(InstallerOps.ManifestPath);

            InstalledStateText.Text = hasVersion
                ? $"Gannet {installed} is already installed."
                : (installPresent ? "An existing Gannet installation was found." : "Not installed yet.");

            var isUpgradeNeeded = !SemanticVersion.TryParse(InstallerOps.VersionText, out var target)
                || target > installed;
            InstallButton.Content = !hasVersion
                ? (installPresent ? "Upgrade installation" : "Install Gannet")
                : (isUpgradeNeeded ? $"Upgrade to {InstallerOps.VersionText}" : "Repair installation");

            UninstallButton.IsEnabled = hasVersion || installPresent;
            ConnectorSetupButton.IsEnabled = Directory.Exists(ConnectorSetup.ConnectorRoot);
            SetupVersionText.Text = "Version " + InstallerOps.VersionText;

            ReadyPanel.Visibility = Visibility.Visible;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Collapsed;
            CloseButton.IsEnabled = true;
            StatusExpander.IsExpanded = false;
            if (_log.Count == 0)
            {
                StatusBox.Text = "No details yet. The installation log will appear here once an install or uninstall runs.";
            }
        }

        private void BeginWork(WorkKind kind)
        {
            _busy = true;
            _work = kind;
            _activeStepIndex = 0;
            _log.Clear();
            _startedUtc = DateTime.UtcNow;

            ReadyPanel.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Collapsed;
            ProgressPanel.Visibility = Visibility.Visible;

            InstallProgressBar.Value = 0;
            PercentText.Text = "0%";
            ActivityText.Text = kind == WorkKind.Install ? "Starting installation…" : "Starting uninstall…";
            DetailText.Text = "";
            ElapsedText.Text = "0:00";
            StatusBox.Text = "Collecting details…";
            StatusExpander.IsExpanded = false;
            CloseButton.IsEnabled = false;

            ConfigureSteps(kind);
            ResetStepGlyphs();
            _autoCloseTimer.Stop();
            _timer.Start();
        }

        private void ConfigureSteps(WorkKind kind)
        {
            if (kind == WorkKind.Install)
            {
                Step1Text.Text = "Preparing";
                Step2Text.Text = "Closing apps and backing up";
                Step3Text.Text = "Copying files";
                Step4Text.Text = "Registering browser integration";
                Step5Text.Text = "Verifying installation";
                Step5.Visibility = Visibility.Visible;
            }
            else
            {
                Step1Text.Text = "Preparing";
                Step2Text.Text = "Removing integration";
                Step3Text.Text = "Removing files";
                Step4Text.Text = "Verifying removal";
                Step5.Visibility = Visibility.Collapsed;
            }
        }

        private void ResetStepGlyphs()
        {
            var glyphs = GetStepGlyphs();
            var labels = GetStepLabels();
            for (var i = 0; i < glyphs.Length; i++)
            {
                glyphs[i].Text = "○";
                glyphs[i].Foreground = MutedBrush;
                labels[i].Foreground = SecondaryBrush;
            }
        }

        private TextBlock[] GetStepGlyphs() =>
            new[] { Step1Glyph, Step2Glyph, Step3Glyph, Step4Glyph, Step5Glyph };

        private TextBlock[] GetStepLabels() =>
            new[] { Step1Text, Step2Text, Step3Text, Step4Text, Step5Text };

        private void OnProgress(InstallerProgress p)
        {
            if (!_busy || p is null)
            {
                return;
            }

            if (p.Stage == InstallerStage.RollingBack)
            {
                ActivityText.Text = "Rolling back changes…";
            }
            else if (p.Stage != InstallerStage.Failed)
            {
                InstallProgressBar.Value = Math.Clamp(p.Percent, 0, 100);
                PercentText.Text = p.Percent + "%";
                ActivityText.Text = p.Message;
            }

            DetailText.Text = p.Detail ?? "";
            UpdateSteps(p.Stage);
        }

        private void UpdateSteps(InstallerStage stage)
        {
            var glyphs = GetStepGlyphs();
            var labels = GetStepLabels();
            var stepCount = _work == WorkKind.Uninstall ? 4 : 5;

            if (stage == InstallerStage.RollingBack)
            {
                return;
            }

            if (stage == InstallerStage.Failed)
            {
                var idx = Math.Clamp(_activeStepIndex, 0, stepCount - 1);
                glyphs[idx].Text = "!";
                glyphs[idx].Foreground = RedBrush;
                labels[idx].Foreground = WhiteBrush;
                return;
            }

            var active = _work == WorkKind.Uninstall
                ? stage switch
                {
                    InstallerStage.Uninstalling or InstallerStage.StoppingApps => 0,
                    InstallerStage.RemovingIntegration => 1,
                    InstallerStage.RemovingFiles => 2,
                    InstallerStage.VerifyingInstall or InstallerStage.Removed => 3,
                    _ => _activeStepIndex
                }
                : stage switch
                {
                    InstallerStage.Preparing or InstallerStage.VerifyingPayload => 0,
                    InstallerStage.StoppingApps or InstallerStage.BackingUpState => 1,
                    InstallerStage.CopyingFiles or InstallerStage.FinalizingFiles => 2,
                    InstallerStage.RegisteringBrowsers => 3,
                    InstallerStage.VerifyingInstall or InstallerStage.Completed => 4,
                    _ => _activeStepIndex
                };

            _activeStepIndex = Math.Clamp(active, 0, stepCount - 1);

            for (var i = 0; i < stepCount; i++)
            {
                if (i < _activeStepIndex)
                {
                    glyphs[i].Text = "✓";
                    glyphs[i].Foreground = GreenBrush;
                    labels[i].Foreground = DoneLabelBrush;
                }
                else if (i == _activeStepIndex)
                {
                    glyphs[i].Text = "●";
                    glyphs[i].Foreground = TealBrush;
                    labels[i].Foreground = WhiteBrush;
                }
                else
                {
                    glyphs[i].Text = "○";
                    glyphs[i].Foreground = MutedBrush;
                    labels[i].Foreground = SecondaryBrush;
                }
            }
        }

        private void EndWork()
        {
            _busy = false;
            _timer.Stop();
            CloseButton.IsEnabled = true;
            StatusBox.Text = string.Join(Environment.NewLine, _log);
        }

        private void ShowSuccess(WorkKind kind)
        {
            ProgressPanel.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Visible;
            ResultGlyph.Text = "✓";
            ResultGlyph.Foreground = GreenBrush;

            if (kind == WorkKind.Install)
            {
                ResultTitle.Text = "Gannet " + InstallerOps.VersionText + " is installed";
                ResultMessage.Text = "Browser integration is ready. Open Gannet to start downloading.";
                PrimaryResultButton.Content = "Open Gannet";
                SecondaryResultButton.Content = "Browser connector";
                SecondaryResultButton.Visibility = Visibility.Visible;
                CloseResultButton.Visibility = Visibility.Visible;
            }
            else
            {
                ResultTitle.Text = "Gannet was removed";
                ResultMessage.Text = "Your downloads and settings were kept.";
                PrimaryResultButton.Content = "Close";
                SecondaryResultButton.Visibility = Visibility.Collapsed;
                CloseResultButton.Visibility = Visibility.Collapsed;
            }

            if (string.IsNullOrWhiteSpace(StatusBox.Text))
            {
                StatusBox.Text = ResultMessage.Text;
            }

            StatusExpander.IsExpanded = false;
        }

        private void ShowError(string title, string message, WorkKind kind)
        {
            _ = kind;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Visible;
            ResultGlyph.Text = "!";
            ResultGlyph.Foreground = RedBrush;
            ResultTitle.Text = title;
            ResultMessage.Text = message;
            if (string.IsNullOrWhiteSpace(StatusBox.Text))
            {
                StatusBox.Text = message;
            }
            PrimaryResultButton.Content = "Try again";
            SecondaryResultButton.Visibility = Visibility.Collapsed;
            CloseResultButton.Visibility = Visibility.Visible;
            StatusExpander.IsExpanded = true;
        }

        private string FirstFailure()
        {
            return _log.FirstOrDefault(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase))?.Trim();
        }

        private void OnMinimizeClick(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void OnCloseClick(object sender, RoutedEventArgs e) => Close();

        private void OnCloseResultClick(object sender, RoutedEventArgs e) => Close();

        private void OnConnectorSetupClick(object sender, RoutedEventArgs e) => OpenConnectorSetup();

        private void OnSecondaryResultClick(object sender, RoutedEventArgs e) => OpenConnectorSetup();

        private void OpenConnectorSetup()
        {
            if (!Directory.Exists(ConnectorSetup.ConnectorRoot))
            {
                MessageBox.Show(this, "The connector files are not installed yet. Run Install first.",
                    "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new ConnectorSetupWindow { Owner = this }.ShowDialog();
        }

        private void OnPrimaryResultClick(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            var label = PrimaryResultButton.Content as string;
            if (label == "Open Gannet")
            {
                try
                {
                    var appDir = Path.Combine(InstallerOps.InstallRoot, "app");
                    var exePath = Path.Combine(appDir, "Gannet.Shell.exe");
                    Process.Start(new ProcessStartInfo(exePath)
                    {
                        UseShellExecute = true,
                        WorkingDirectory = appDir
                    });
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Could not open Gannet: " + ex.Message,
                        "Gannet Download Manager Setup", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            else if (label == "Close")
            {
                Close();
            }
            else if (label == "Try again")
            {
                ShowReady();
            }
        }

        internal async void RunUpdateInstallAsync(string fromVersion, string toVersion, bool restart, string reportPath)
        {
            if (_busy)
            {
                return;
            }

            BeginWork(WorkKind.Install);
            SemanticVersion installedOverride = InstallerOps.TryParseVersion(fromVersion, out var fv) ? fv : null;
            SemanticVersion targetOverride = InstallerOps.TryParseVersion(toVersion, out var tv) ? tv : null;
            var progress = new Progress<InstallerProgress>(OnProgress);
            bool ok;
            string finalReason = "";
            try
            {
                ok = await Task.Run(() =>
                {
                    if (!App.EnsureLayout(_log))
                    {
                        _log.Add("UPDATE-FAIL: no usable layout");
                        return false;
                    }

                    var tx = InstallerOps.InstallTransactional(
                        App.LayoutApp, App.LayoutHost, _log, progress, installedOverride, targetOverride);
                    if (!tx.Succeeded)
                    {
                        _log.Add("UPDATE-FAIL: " + tx.ErrorCode + " " + tx.Reason);
                        return false;
                    }

                    InstallerOps.VerifyInstall(_log);
                    var failed = _log.Any(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase));
                    _log.Add(failed ? "UPDATE-FAIL: verification reported failures" : "UPDATE-OK");
                    return !failed;
                });
            }
            catch (Exception ex)
            {
                ok = false;
                finalReason = ex.Message;
                _log.Add("UPDATE-FAIL: " + ex.Message);
            }

            EndWork();
            if (!string.IsNullOrWhiteSpace(reportPath))
            {
                try { File.WriteAllLines(reportPath, _log); } catch { }
            }

            if (ok)
            {
                ShowSuccess(WorkKind.Install);
                if (restart)
                {
                    try
                    {
                        var appDir = Path.Combine(InstallerOps.InstallRoot, "app");
                        var exePath = Path.Combine(appDir, "Gannet.Shell.exe");
                        Process.Start(new ProcessStartInfo(exePath)
                        {
                            UseShellExecute = true,
                            WorkingDirectory = appDir
                        });
                    }
                    catch (Exception ex)
                    {
                        _log.Add("WARN restart failed: " + ex.Message);
                    }
                }
                try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "gannet-update-log.txt"), _log); } catch { }
                Application.Current.Shutdown(0);
            }
            else
            {
                ShowError("Update failed", FirstFailure() ?? finalReason, WorkKind.Install);
                try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "gannet-update-log.txt"), _log); } catch { }
            }
        }

        private async void OnInstallClick(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            BeginWork(WorkKind.Install);
            try
            {
                var progress = new Progress<InstallerProgress>(OnProgress);
                var ok = await Task.Run(() =>
                {
                    if (!App.EnsureLayout(_log))
                    {
                        _log.Add("INSTALL-FAIL: no usable layout (see packaging\\build-installer.ps1)");
                        return false;
                    }

                    var transaction = InstallerOps.InstallTransactional(App.LayoutApp, App.LayoutHost, _log, progress);
                    if (!transaction.Succeeded)
                    {
                        _log.Add("INSTALL-FAIL: " + transaction.Reason);
                        return false;
                    }

                    InstallerOps.VerifyInstall(_log);
                    var failed = _log.Any(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase));
                    _log.Add(failed ? "INSTALL-FAIL: verification reported failures" : "INSTALL-OK");
                    return !failed;
                });

                EndWork();
                if (ok)
                {
                    ShowSuccess(WorkKind.Install);
                }
                else
                {
                    ShowError("Installation failed", FirstFailure() ?? "The installation did not complete.", WorkKind.Install);
                }
            }
            catch (Exception ex)
            {
                _log.Add("INSTALL-FAIL: " + ex.Message);
                EndWork();
                ShowError("Installation failed", ex.Message, WorkKind.Install);
            }
        }

        private async void OnUninstallClick(object sender, RoutedEventArgs e)
        {
            if (_busy)
            {
                return;
            }

            if (MessageBox.Show(this, "Uninstall Gannet?\n\nYour downloads and settings will be kept.",
                    "Uninstall Gannet", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            var selfRun = InstallerOps.RunningFromInstallRoot();
            BeginWork(WorkKind.Uninstall);
            try
            {
                var progress = new Progress<InstallerProgress>(OnProgress);
                var ok = await Task.Run(() =>
                {
                    InstallerOps.Uninstall(true, _log, progress);
                    InstallerOps.VerifyUninstall(_log);
                    var failed = _log.Any(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase));
                    _log.Add(failed ? "UNINSTALL-FAIL: verification reported failures" : "UNINSTALL-OK");
                    return !failed;
                });

                EndWork();
                if (ok)
                {
                    ShowSuccess(WorkKind.Uninstall);
                    if (selfRun)
                    {
                        ResultMessage.Text = "Your downloads and settings were kept. Setup will close so the last files can be deleted.";
                        _autoCloseTimer.Start();
                    }
                }
                else
                {
                    ShowError("Uninstall failed", FirstFailure() ?? "The uninstall did not complete.", WorkKind.Uninstall);
                }
            }
            catch (Exception ex)
            {
                _log.Add("UNINSTALL-FAIL: " + ex.Message);
                EndWork();
                ShowError("Uninstall failed", ex.Message, WorkKind.Uninstall);
            }
        }
    }
}
