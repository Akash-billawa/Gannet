using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Gannet.Installer
{
    public partial class ConnectorSetupWindow : Window
    {
        private static readonly Dictionary<string, string> StoreLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["chromium"] = "Add to Chrome",
            ["edge"] = "Add to Edge",
            ["firefox"] = "Add to Firefox",
        };

        public ConnectorSetupWindow()
        {
            InitializeComponent();
            Populate();
        }

        private void Populate()
        {
            var chromiumDir = ConnectorSetup.ChromiumFolder;
            var firefoxDir = ConnectorSetup.FirefoxFolder;
            ChromiumPath.Text = chromiumDir;
            FirefoxPath.Text = firefoxDir;

            bool chromiumExists = Directory.Exists(chromiumDir);
            CopyChromiumButton.IsEnabled = chromiumExists;
            OpenChromiumButton.IsEnabled = chromiumExists;

            bool firefoxExists = Directory.Exists(firefoxDir);
            CopyFirefoxButton.IsEnabled = firefoxExists;
            OpenFirefoxButton.IsEnabled = firefoxExists;

            BrowserRows.Children.Clear();
            var browsers = ConnectorSetup.DetectBrowsers();
            if (browsers.Count == 0)
            {
                BrowserRows.Children.Add(new TextBlock
                {
                    Text = "No supported browsers detected automatically. Use the connector folders below to load manually.",
                    TextWrapping = TextWrapping.Wrap,
                    Foreground = TryFindResource("TextSecondaryBrush") as Brush,
                    Margin = new Thickness(0, 0, 0, 8)
                });
            }
            else
            {
                foreach (var browser in browsers)
                {
                    BrowserRows.Children.Add(BuildBrowserCard(browser));
                }
            }

            StorePanel.Children.Clear();
            var storeLinks = ConnectorSetup.ReadStoreLinks();
            if (storeLinks.Count == 0)
            {
                StorePanel.Visibility = Visibility.Collapsed;
            }
            else
            {
                StorePanel.Visibility = Visibility.Visible;
                foreach (var pair in storeLinks)
                {
                    var label = StoreLabels.TryGetValue(pair.Key, out var text) ? text : "Open store listing";
                    var btn = new Button
                    {
                        Content = label,
                        Tag = pair.Value,
                        Margin = new Thickness(0, 0, 8, 0)
                    };
                    btn.Click += OnStoreButtonClick;
                    StorePanel.Children.Add(btn);
                }
            }
        }

        private Border BuildBrowserCard(ConnectorSetup.ConnectorBrowser browser)
        {
            var card = new Border
            {
                Background = TryFindResource("GlassCardBrush") as Brush,
                BorderBrush = TryFindResource("GlassBorderBrush") as Brush,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };

            var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 3) };
            header.Children.Add(new TextBlock
            {
                Text = browser.Name,
                FontWeight = FontWeights.SemiBold,
                Foreground = TryFindResource("TextPrimaryBrush") as Brush
            });
            header.Children.Add(new TextBlock
            {
                Text = "Detected",
                FontSize = 11,
                Foreground = TryFindResource("TextMutedBrush") as Brush,
                Margin = new Thickness(8, 1, 0, 0)
            });

            var instruction = new TextBlock
            {
                Text = browser.Chromium
                    ? "Developer mode -> Load unpacked -> select the chromium folder."
                    : @"Load Temporary Add-on -> select firefox\manifest.json (unsigned; lasts until restart).",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 11,
                Foreground = TryFindResource("TextSecondaryBrush") as Brush
            };

            info.Children.Add(header);
            info.Children.Add(instruction);
            Grid.SetColumn(info, 0);
            grid.Children.Add(info);

            var button = new Button
            {
                Content = "Set up",
                MinWidth = 90,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = browser
            };
            if (TryFindResource("PrimaryButtonStyle") is Style primaryStyle)
                button.Style = primaryStyle;
            AutomationProperties.SetAutomationId(button, "ConnectorSetUp_" + browser.Id);
            button.Click += OnBrowserSetUpClick;
            Grid.SetColumn(button, 1);
            grid.Children.Add(button);

            card.Child = grid;
            return card;
        }

        private void OnBrowserSetUpClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ConnectorSetup.ConnectorBrowser browser)
            {
                if (!ConnectorSetup.SetUpBrowser(browser))
                {
                    MessageBox.Show(this,
                        $"Could not launch {browser.Name}. You can still open the connector folder below and load it manually.",
                        "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void OnStoreButtonClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string url)
            {
                if (!ConnectorSetup.OpenUrl(url))
                {
                    MessageBox.Show(this, "Could not open the store listing URL.",
                        "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
        }

        private void OnCopyChromiumClick(object sender, RoutedEventArgs e)
        {
            if (!ConnectorSetup.CopyPath(ConnectorSetup.ChromiumFolder))
                MessageBox.Show(this, "Could not copy the Chromium connector path to the clipboard.",
                    "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void OnOpenChromiumClick(object sender, RoutedEventArgs e)
        {
            if (!ConnectorSetup.OpenFolder(ConnectorSetup.ChromiumFolder))
                MessageBox.Show(this, "Could not open the Chromium connector folder.",
                    "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void OnCopyFirefoxClick(object sender, RoutedEventArgs e)
        {
            if (!ConnectorSetup.CopyPath(ConnectorSetup.FirefoxFolder))
                MessageBox.Show(this, "Could not copy the Firefox connector path to the clipboard.",
                    "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void OnOpenFirefoxClick(object sender, RoutedEventArgs e)
        {
            if (!ConnectorSetup.OpenFolder(ConnectorSetup.FirefoxFolder))
                MessageBox.Show(this, "Could not open the Firefox connector folder.",
                    "Gannet browser connector", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void OnCloseClick(object sender, RoutedEventArgs e) => Close();
    }
}
