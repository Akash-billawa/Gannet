using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using Gannet.Core.GrabberUi;

namespace Gannet.Shell.Views;

// TASK 0.94 (F22 / PANEL-GRABBER): bounded, USER-INITIATED crawl over the
// SHIPPED GrabberCrawler engine. No automatic action on load, no mid-crawl
// mutation, no polling loop and no new download path. The click records one
// pre-crawl intent through the shipped host, then publishes the request on the
// static UI edge MainWindow consumes to drive the shipped crawl + add path.
public partial class GrabberUiPanel : Window
{
    private const string CrawlSource = "grabber-crawl-button";

    private readonly GrabberUiHost? _host;
    private readonly ObservableCollection<string> _results = new();
    private string? _activeId;
    private int _discovered;

    public GrabberUiPanel(GrabberUiHost? host = null)
    {
        InitializeComponent();
        _host = host;
        ResultsList.ItemsSource = _results;

        // No crawl starts here — the panel only prepares user intent.
        MasterToggle.IsChecked = _host?.Config.MasterEnabled ?? true;
        // Honest limits, shown VERBATIM from the shipped fact record.
        HonestLimitsText.Text = GrabberFacts.HonestLimitsDisclosure;

        if (_host is not null)
        {
            _host.Service.CrawlPublished += OnCrawlPublished;
            Closed += (_, _) => _host.Service.CrawlPublished -= OnCrawlPublished;
        }
    }

    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabled = MasterToggle.IsChecked == true;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabled });
        StatusDisplay.Text = enabled
            ? "Site Grabber UI integration enabled."
            : "Site Grabber UI integration disabled — existing default behavior applies.";
    }

    private void OnCrawl(object sender, RoutedEventArgs e)
    {
        var seed = SeedUrlInput.Text?.Trim() ?? "";
        if (!int.TryParse(DepthInput.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var depth))
        {
            StatusDisplay.Text = "Enter a whole-number current-site depth.";
            return;
        }
        if (!int.TryParse(BreadthInput.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var breadth))
        {
            StatusDisplay.Text = "Enter a whole-number breadth limit.";
            return;
        }
        if (_host is null)
        {
            StatusDisplay.Text = "Site Grabber UI integration is unavailable (host not wired).";
            return;
        }
        if (!_host.Service.IsValidScope(seed, depth, breadth))
        {
            StatusDisplay.Text = "Crawl refused — seed must be an http/https/ftp URL and depth/breadth must be positive.";
            return;
        }

        var respectRobots = RespectRobotsToggle.IsChecked == true;
        var sameDomain = SameDomainToggle.IsChecked == true;
        var request = _host.StartCrawl(seed, depth, breadth, respectRobots, sameDomain, CrawlSource);
        if (request is null)
        {
            StatusDisplay.Text = "Crawl refused — the integration is disabled or its configuration is invalid. No crawl was started.";
            return;
        }

        _activeId = request.ProjectId;
        _discovered = 0;
        _results.Clear();
        StatusDisplay.Text = "Crawl requested — driving the shipped GrabberCrawler over the bounded scope.";

        // Publish on the static UI edge; MainWindow builds the shipped project
        // and drives CrawlAsync -> GrabberProjectStore -> AddDownloadAsync.
        GrabberUiHost.GrabberCrawlRequested?.Invoke(request);
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        if (_activeId is null)
        {
            StatusDisplay.Text = "No active crawl to stop.";
            return;
        }
        var id = _activeId;
        _activeId = null;
        var result = _host?.StopCrawl(id, GrabberFacts.StopUser, _discovered);
        StatusDisplay.Text = "Crawl stopped (" + (result?.StopReason ?? GrabberFacts.StopUser)
            + "). Scope exhaustion is never reported as an in-progress crawl.";
    }

    private void OnCrawlPublished(object? sender, GrabberCrawlResult result)
    {
        if (_activeId is null || !string.Equals(result.ProjectId, _activeId, StringComparison.Ordinal)) return;
        try
        {
            Dispatcher.Invoke(() =>
            {
                _discovered = result.DiscoveredCount;
                StatusDisplay.Text = result.Status + " — " + result.StopReason
                    + " (" + result.DiscoveredCount + " discovered).";
                _activeId = null;
            });
        }
        catch { /* a closed panel must never fault the crawl handler */ }
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
