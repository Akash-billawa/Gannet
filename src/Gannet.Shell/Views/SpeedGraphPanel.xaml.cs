using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Gannet.Core.SpeedGraph;

namespace Gannet.Shell.Views;

// TASK 0.96 (F26 / PANEL-SPEED-GRAPH): user-initiated, additive speed-graph
// affordance. No action on load beyond display state; the constructor only sets
// what is shown and subscribes to the SHIPPED SamplePublished event. The canvas
// draws a built-in WPF Polyline from the bounded Snapshot() — no charting engine,
// no DispatcherTimer, no periodic read of SpeedText. Existing download-row
// progress bars are untouched (no AT-13 rebind).
public partial class SpeedGraphPanel : Window
{
    private const string DisplaySource = "speed-graph-panel";
    private readonly SpeedGraphHost? _host;
    private bool _ready;
    private bool _suppressToggle;

    public SpeedGraphPanel(SpeedGraphHost? host)
    {
        InitializeComponent();
        _host = host;
        var config = host?.Config ?? SpeedGraphConfig.Default;
        SpeedMasterToggle.IsChecked = config.MasterEnabled;
        SpeedDisplayToggle.IsChecked = config.ShowSpeedGraph;
        SpeedGraphCanvas.Visibility = config.ShowSpeedGraph ? Visibility.Visible : Visibility.Collapsed;
        SpeedHonestLimits.Text = SpeedFacts.HonestLimitsDisclosure;
        SpeedProgressBarsNote.Text =
            "Progress bars in the download list are the shipped per-row progress indicators; this panel " +
            "does not replace, restyle or rebind them. It only plots the bounded speed history the " +
            "existing pipeline reports through SpeedText, using built-in WPF shapes (Polyline/Canvas) " +
            "— no charting engine and no new progress-bar control.";
        if (host is not null)
            host.Service.SamplePublished += OnSamplePublished;
        _ready = true;
    }

    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _host is null) return;
        var enabled = SpeedMasterToggle.IsChecked == true;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabled });
        SpeedGraphStatus.Text = enabled
            ? "Speed graph features enabled. Samples arrive only from existing SpeedText events."
            : "Speed graph features inert — existing behavior applies.";
    }

    private void OnDisplayToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _host is null || _suppressToggle) return;
        var visible = SpeedDisplayToggle.IsChecked == true;
        var request = _host.RequestDisplay(visible, DisplaySource);
        if (request is null)
        {
            SpeedGraphStatus.Text = "Display change unavailable — master off, invalid config, or non-user source.";
            _suppressToggle = true;
            SpeedDisplayToggle.IsChecked = !visible;
            _suppressToggle = false;
            return;
        }
        SpeedGraphStatus.Text = "Display request published on the shipped static edge.";
        SpeedGraphHost.DisplayToggleRequested?.Invoke(request);
    }

    // Called by MainWindow through the shipped static edge. The panel owns its
    // own graph visibility; no second toggle state and no existing UI state is
    // changed by this method.
    public void SetGraphVisible(bool visible)
    {
        if (!_ready) return;
        SpeedGraphCanvas.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (SpeedDisplayToggle.IsChecked != visible)
        {
            _suppressToggle = true;
            SpeedDisplayToggle.IsChecked = visible;
            _suppressToggle = false;
        }
    }

    private void OnSamplePublished(object? sender, SpeedSampleRecord record)
    {
        // Render on SamplePublished only — no timer, no polling, no read-on-load.
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(Render));
            return;
        }
        Render();
    }

    private void Render()
    {
        if (_host is null) return;
        var samples = _host.Snapshot(); // bounded HistoryWindowSeconds window only
        SpeedPolyline.Points.Clear();
        if (samples.Count == 0)
        {
            SpeedGraphStatus.Text = "No samples yet — the graph fills from existing SpeedText events only.";
            return;
        }
        var width = Math.Max(1d, SpeedGraphCanvas.ActualWidth);
        var height = Math.Max(1d, SpeedGraphCanvas.ActualHeight);
        var max = samples.Max(s => s.BytesPerSecond);
        if (max <= 0d) max = 1d;
        var step = samples.Count > 1 ? width / (samples.Count - 1) : 0d;
        for (var i = 0; i < samples.Count; i++)
        {
            var x = i * step;
            var y = height - (samples[i].BytesPerSecond / max) * (height - 8d) - 4d;
            SpeedPolyline.Points.Add(new Point(x, y));
        }
        SpeedGraphStatus.Text = $"{samples.Count} sample(s) in the bounded window; last " +
            $"{FormatRate(samples[^1].BytesPerSecond)}. Source: PropertyChanged(SpeedText), no polling.";
    }

    private static string FormatRate(double bytesPerSecond) => bytesPerSecond >= 1024d * 1024d
        ? $"{bytesPerSecond / (1024d * 1024d):F1} MB/s"
        : bytesPerSecond >= 1024d ? $"{bytesPerSecond / 1024d:F1} KB/s"
        : $"{bytesPerSecond:F0} B/s";

    protected override void OnClosed(EventArgs e)
    {
        if (_host is not null) _host.Service.SamplePublished -= OnSamplePublished;
        base.OnClosed(e);
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
