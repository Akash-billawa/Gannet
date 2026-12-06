using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using Gannet.Core.Caps;
using Gannet.Core.Schedules;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.82 (F19 / PANEL-SCHED): schedule management surface.
public partial class SchedulePanel : Window
{
    private readonly SchedulePanelViewModel _vm = new();
    private readonly ScheduleWindowEngine? _engine;
    private readonly ScheduleStore? _store;
    private readonly TimeZoneInfo _timeZone;
    private readonly Action? _openCaps;

    public SchedulePanel(ScheduleWindowEngine? engine = null, Action? openCaps = null,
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
        if (_engine is null || _store is null)
        {
            ValidationText.Text = "Scheduler is not running.";
            return;
        }
        var initial = new ScheduleWindow
        {
            Id = Guid.NewGuid().ToString("N"),
            Enabled = true,
            StartLocal = "09:00",
            EndLocal = "17:00",
            Days = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, _timeZone).DayOfWeek.ToMask(),
            DownloadLimit = 0,
            UploadLimit = 0,
            MaxConcurrent = 0
        };
        var editor = new ScheduleWindowEditor(initial);
        if (IsVisible) editor.Owner = this;
        if (editor.ShowDialog() != true || editor.Result is null) return;

        var doc = _store.Load();
        doc.Windows.Add(editor.Result);
        if (!_store.TrySave(doc))
        {
            ValidationText.Text = "Could not save schedule window.";
            return;
        }
        _engine.Evaluate("panel_edit");
        Load();
    }

    private void OnEditWindow(object sender, RoutedEventArgs e)
    {
        if (_engine is null || _store is null)
        {
            ValidationText.Text = "Scheduler is not running.";
            return;
        }
        if (WindowGrid.SelectedItem is not ScheduleWindowRow row)
        {
            ValidationText.Text = "Select a schedule window first.";
            return;
        }
        var doc = _store.Load();
        var index = doc.Windows.FindIndex(w => string.Equals(w.Id, row.Id, StringComparison.Ordinal));
        if (index < 0)
        {
            ValidationText.Text = "Selected schedule window was not found.";
            return;
        }
        var editor = new ScheduleWindowEditor(doc.Windows[index].Clone());
        if (IsVisible) editor.Owner = this;
        if (editor.ShowDialog() != true || editor.Result is null) return;

        doc = _store.Load();
        index = doc.Windows.FindIndex(w => string.Equals(w.Id, row.Id, StringComparison.Ordinal));
        if (index < 0) doc.Windows.Add(editor.Result);
        else doc.Windows[index] = editor.Result;

        if (!_store.TrySave(doc))
        {
            ValidationText.Text = "Could not save schedule window.";
            return;
        }
        _engine.Evaluate("panel_edit");
        Load();
    }

    private void OnDeleteWindow(object sender, RoutedEventArgs e)
    {
        if (_engine is null || _store is null)
        {
            ValidationText.Text = "Scheduler is not running.";
            return;
        }
        if (WindowGrid.SelectedItem is not ScheduleWindowRow row)
        {
            ValidationText.Text = "Select a schedule window first.";
            return;
        }
        var doc = _store.Load();
        var removed = doc.Windows.RemoveAll(w => string.Equals(w.Id, row.Id, StringComparison.Ordinal));
        if (removed == 0)
        {
            ValidationText.Text = "Selected schedule window was not found.";
            return;
        }
        if (!_store.TrySave(doc))
        {
            ValidationText.Text = "Could not save schedule changes.";
            return;
        }
        _engine.Evaluate("panel_edit");
        Load();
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

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}

