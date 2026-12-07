using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Gannet.Installer
{
    public partial class InstallerProgressWindow : Window
    {
        private bool _autoCloseAllowed;

        public InstallerProgressWindow()
        {
            InitializeComponent();
            var light = false;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                light = Convert.ToInt32(key?.GetValue("AppsUseLightTheme", 0)) != 0;
            }
            catch
            {
            }

            static SolidColorBrush Brush(string value) =>
                new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));

            Background = Brush(light ? "#FFF7F8FA" : "#FF101216");
            StageText.Foreground = Brush(light ? "#FF191C20" : "#FFFFFFFF");
            DetailText.Foreground = Brush(light ? "#FF5B6263" : "#FFA7AFBC");
            Title = "Installing Gannet";
        }

        public void SetProgress(InstallerProgress p)
        {
            if (p == null)
                return;

            StageText.Text = string.IsNullOrWhiteSpace(p.Message) ? "Installing Gannet..." : p.Message;
            DetailText.Text = p.Detail ?? "";
            if (p.Percent <= 0)
            {
                InstallProgressBar.IsIndeterminate = true;
            }
            else
            {
                InstallProgressBar.IsIndeterminate = false;
                InstallProgressBar.Value = Math.Clamp(p.Percent, 0, 100);
            }
        }

        internal string StageMessage => StageText.Text;
        internal double ProgressPercent => InstallProgressBar.Value;
        internal bool ProgressIsIndeterminate => InstallProgressBar.IsIndeterminate;

        protected override void OnClosing(CancelEventArgs e)
        {
            if (!_autoCloseAllowed)
                e.Cancel = true;
            base.OnClosing(e);
        }

        public void CompleteAndClose()
        {
            _autoCloseAllowed = true;
            Close();
        }
    }
}
