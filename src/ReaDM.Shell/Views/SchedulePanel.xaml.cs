using System;
using System.Linq;
using System.Windows;
using ReaDM.Core.Caps;
using ReaDM.Core.Scheduling;
using ReaDM.Shell.ViewModels;

namespace ReaDM.Shell.Views;

// TASK 0.82 (F19 / PANEL-SCHED): schedule management surface.
public partial class SchedulePanel : Window
{
    private readonly SchedulePanelViewModel _vm = new();
    private readonly ScheduleEngine? _engine;
    private readonly ScheduleStore? _store;
    private readonly TimeZoneInfo _timeZone;
    private readonly Action? _openCaps;

    public SchedulePanel(ScheduleEngine? engine = null, Action? openCaps = null,
        ScheduleStore? store = null, TimeZoneInfo? timeZone = null)
    {
        InitializeComponent();
        _engine = engine;
        _store = store;
        _timeZone = timeZone ?? TimeZoneInfo.Local;
        _openCaps = openCaps;
        HelpText.Text = _vm.HelpText;
        WindowGrid.ItemsSource = _vm.Rows;
        Load();
        if (_engine is not null)
        {
            _engine.Evaluate("panel_open");
            Load();
        }
    }

    private void Load()
    {
        if (_engine is null || _store is null)
        {
            HelpText.Text = _vm.HelpText;
            NextBoundaryText.Text = "Scheduler not running";
            return;
        }
        var doc = _store.Load();
        var contribution = _engine.CurrentContribution;
        var next = _engine.ComputeNextBoundary(DateTimeOffset.UtcNow);
        var dstSkipped = doc.Windows.Where(w => ScheduleEvaluator.IsWhollyInDstGap(
            w, TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _timeZone).Date, _timeZone)).Select(w => w.Id).ToList();
        _vm.Load(doc, contribution, DateTimeOffset.UtcNow, _timeZone, next, dstSkipped, _engine);
        WindowGrid.ItemsSource = null;
        WindowGrid.ItemsSource = _vm.Rows;
        NextBoundaryText.Text = _vm.NextBoundaryText;
        EffectiveSummaryText.Text = _vm.EffectiveSummary;
        var errors = ScheduleValidator.Validate(doc);
        ValidationText.Text = errors.Count == 0 ? "" : string.Join(" | ", errors.Select(e => e.Message));
    }

    private void OnAddWindow(object sender, RoutedEventArgs e)
    {
        ValidationText.Text = "Editor: add window (create/edit affordance - use store to persist).";
    }
    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_engine is null || _store is null) return;
        var doc = _store.Load();
        doc.MasterEnabled = !doc.MasterEnabled;
        _store.TrySave(doc);
        _engine.Evaluate("master_toggle");
        Load();
    }
    private void OnEffective(object sender, RoutedEventArgs e) => _openCaps?.Invoke();
}

