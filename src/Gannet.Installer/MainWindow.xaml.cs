using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Gannet.Installer
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            ConnectorSetupButton.IsEnabled = Directory.Exists(ConnectorSetup.ConnectorRoot);
        }

        void OnMinimizeClick(object sender, RoutedEventArgs e) { WindowState = System.Windows.WindowState.Minimized; }

        void OnCloseClick(object sender, RoutedEventArgs e) => Close();

        void OnConnectorSetupClick(object sender, RoutedEventArgs e) => OpenConnectorSetup();

        void OpenConnectorSetup()
        {
            if (!Directory.Exists(ConnectorSetup.ConnectorRoot))
            {
                MessageBox.Show(this, "The connector files are not installed yet. Run Install first.",
                    "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            new ConnectorSetupWindow { Owner = this }.ShowDialog();
        }

        void OnInstallClick(object sender, RoutedEventArgs e)
        {
            InstallButton.IsEnabled = false;
            UninstallButton.IsEnabled = false;
            StatusBox.Text = "";
            var log = new List<string>();
            try
            {
                if (!App.EnsureLayout(log))
                {
                    log.Add("INSTALL-FAIL: no usable layout (see packaging\\build-installer.ps1)");
                }
                else
                {
                    var transaction = InstallerOps.InstallTransactional(App.LayoutApp, App.LayoutHost, log);
                    if (!transaction.Succeeded)
                    {
                        log.Add("INSTALL-FAIL: " + transaction.Reason);
                    }
                    else
                    {
                        InstallerOps.VerifyInstall(log);
                        log.Add("INSTALL-OK");
                        ConnectorSetupButton.IsEnabled = Directory.Exists(ConnectorSetup.ConnectorRoot);
                        Dispatcher.BeginInvoke(new Action(OpenConnectorSetup), DispatcherPriority.ApplicationIdle);
                    }
                }
            }
            catch (Exception ex) { log.Add("INSTALL-FAIL: " + ex.Message); }
            StatusBox.Text = string.Join(Environment.NewLine, log);
            InstallButton.IsEnabled = true;
            UninstallButton.IsEnabled = true;
        }

        void OnUninstallClick(object sender, RoutedEventArgs e)
        {
            InstallButton.IsEnabled = false;
            UninstallButton.IsEnabled = false;
            StatusBox.Text = "";
            var log = new List<string>();
            try
            {
                InstallerOps.Uninstall(true, log);
                InstallerOps.VerifyUninstall(log);
                log.Add("UNINSTALL-OK");
            }
            catch (Exception ex) { log.Add("UNINSTALL-FAIL: " + ex.Message); }
            StatusBox.Text = string.Join(Environment.NewLine, log);
            InstallButton.IsEnabled = true;
            UninstallButton.IsEnabled = true;
        }
    }
}
