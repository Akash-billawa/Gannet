using System;
using System.Globalization;
using System.Windows;
using Gannet.Core.SoakHarness;

namespace Gannet.Shell.Views;

// TASK 0.98 (F28 / PANEL-SOAK): user-initiated, ADDITIVE final-soak affordance.
// No action on load — the constructor only displays the persisted config and the
// frozen honest-limits disclosure. It never calls StartSoak / ProcessEvent /
// Complete. Start/Stop publish through the SHIPPED SoakHost; all counters come
// from measured readback of the frozen Core service. No new engine, no polling,
// no native OS toast, no rebind of existing AutomationIds (AT-13 — every id on
// this dialog is new).
public partial class SoakPanel : Window
{
    private const string PanelSource = "soak-panel";
    private readonly SoakHost? _host;
    private bool _ready;
    private string? _currentRunId;

    public SoakPanel(SoakHost? host)
    {
        InitializeComponent();
        _host = host;
        var config = host?.Config ?? SoakConfig.Default;
        SoakMasterToggle.IsChecked = config.MasterEnabled;
        // §0 honest-limits disclosure VERBATIM from the frozen Core fact.
        SoakHonestLimits.Text = SoakFacts.HonestLimitsDisclosure;
        SoakExistingUINote.Text =
            "This is a bounded, harness-controlled validation surface. It does not replace or rebind any " +
            "existing panel, download row, toast or progress indicator (AT-13). No action is taken on load: " +
            "the matrix fills only after a user-initiated bounded run. RES-97-02 (native OS toast) is " +
            "explicitly EXCLUDED for owner decision and is not a matrix row. All new state is confined to " +
            "the disposable test profile; the production profile is never touched. Owner acceptance pending.";
        RefreshDashboard();
        if (host is not null)
            host.Service.CompletionPublished += OnCompletionPublished;
        _ready = true;
    }

    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _host is null) return;
        var enabled = SoakMasterToggle.IsChecked == true;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabled });
        RefreshDashboard();
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        if (!_ready || _host is null) return;
        if (!int.TryParse(SoakWorkloadBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var workload)
            || workload <= 0)
        {
            SoakDashboard.Text = "Workload must be a positive integer (bounded by the harness).";
            return;
        }
        var runId = "soak-panel:" + Guid.NewGuid().ToString("N");
        var started = _host.StartSoak(runId, workload, PanelSource);
        if (!started)
        {
            SoakDashboard.Text = "Start unavailable — master off, invalid config, or a run is already active.";
            return;
        }
        _currentRunId = runId;
        RefreshDashboard();
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        if (!_ready || _host is null || string.IsNullOrEmpty(_currentRunId)) return;
        // The frozen Core API records a bounded stop as duration_reached or
        // workload_completed; a user Stop is a bounded stop (no third reason).
        var completion = _host.Complete(_currentRunId, SoakFacts.StopDuration);
        _currentRunId = null;
        RefreshDashboard();
        if (completion is not null)
            SoakDashboard.Text += $" Last run stopped at the bound ({completion.StopReason}), " +
                $"{completion.EventsProcessed} event(s) processed.";
    }

    // Called by MainWindow through the shipped static edge. Only updates this
    // panel's own status — no second start implementation, no new engine.
    public void OnInvocationObserved(string runId)
    {
        if (!_ready || string.IsNullOrEmpty(runId)) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnInvocationObserved(runId)));
            return;
        }
        RefreshDashboard();
    }

    private void OnCompletionPublished(object? sender, SoakCompletion completion)
    {
        if (!_ready) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnCompletionPublished(sender, completion)));
            return;
        }
        _currentRunId = null;
        RefreshDashboard();
    }

    private void RefreshDashboard()
    {
        var config = _host?.Config ?? SoakConfig.Default;
        var svc = _host?.Service;
        var state = svc is null ? "not wired" : svc.IsRunning ? "running (bounded)" : "idle";
        var target = svc?.WorkloadTarget ?? 0;
        var events = svc?.EventCount ?? 0;
        SoakDashboard.Text =
            $"State: {state}. Max duration: {config.MaxDurationMinutes} min (bounded). " +
            $"Workload target: {target}. Events processed: {events}. " +
            $"Matrix rows: {svc?.MatrixRowCount ?? 0}. Master: {(config.MasterEnabled ? "on" : "off")}.";
        RefreshMatrix();
    }

    private void RefreshMatrix()
    {
        SoakMatrixReport.Items.Clear();
        if (_host is null) return;
        foreach (var row in _host.MatrixSnapshot())
            SoakMatrixReport.Items.Add($"{row.ResId}  |  {row.Disposition}  |  {row.Reason}");
        if (SoakMatrixReport.Items.Count == 0)
            SoakMatrixReport.Items.Add("No matrix rows yet — run a bounded soak to generate the aggregate report.");
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosed(EventArgs e)
    {
        if (_host is not null) _host.Service.CompletionPublished -= OnCompletionPublished;
        base.OnClosed(e);
    }
}
