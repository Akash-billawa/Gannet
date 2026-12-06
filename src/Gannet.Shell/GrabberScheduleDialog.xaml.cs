using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Gannet.Core.Grabber;

namespace Gannet.Shell;

/// <summary>
/// Edits one Grabber project's schedule: a one-time date/time or a periodic
/// synchronization window with weekday mask and repeat period. The dialog is
/// deliberately independent of the running scheduler; it only validates and
/// writes the project fields, and the caller persists settings afterwards.
/// </summary>
public partial class GrabberScheduleDialog : Window
{
    private readonly GrabberProject _project;
    private bool _loading;

    public GrabberScheduleDialog(GrabberProject project)
    {
        InitializeComponent();
        _project = project;
        ProjectTitleText.Text = project.Name;
        LoadProject();
    }

    private void LoadProject()
    {
        _loading = true;
        try
        {
            var mode = GrabberSchedule.ParseMode(_project.ScheduleMode);
            PeriodicRadio.IsChecked = mode == GrabberScheduleMode.Periodic;
            OnceRadio.IsChecked = mode != GrabberScheduleMode.Periodic;

            var action = GrabberSchedule.ActionFor(_project);
            ExploreOnlyRadio.IsChecked = action == GrabberScheduleAction.ExploreOnly;
            DownloadAllRadio.IsChecked = action == GrabberScheduleAction.ExploreAndDownload;
            DownloadCheckedRadio.IsChecked = action == GrabberScheduleAction.DownloadChecked;

            var fallback = DateTime.Now.AddHours(1);
            if (mode == GrabberScheduleMode.Once
                && GrabberSchedule.TryParseOnceStart(_project.ScheduleStart, out var onceStart))
            {
                StartCheck.IsChecked = true;
                StartDateBox.Text = onceStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                StartTimeBox.Text = onceStart.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            else if (mode == GrabberScheduleMode.Periodic
                     && GrabberSchedule.TryParseClock(_project.ScheduleStart, out var periodicStart))
            {
                StartCheck.IsChecked = true;
                StartDateBox.Text = fallback.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                StartTimeBox.Text = periodicStart.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
            }
            else
            {
                StartCheck.IsChecked = false;
                StartDateBox.Text = fallback.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                StartTimeBox.Text = fallback.ToString("HH:mm", CultureInfo.InvariantCulture);
            }

            var hasStop = GrabberSchedule.TryParseClock(_project.ScheduleStop, out var stop);
            StopCheck.IsChecked = hasStop;
            StopTimeBox.Text = hasStop
                ? stop.ToString(@"hh\:mm", CultureInfo.InvariantCulture)
                : "";

            var days = string.IsNullOrWhiteSpace(_project.ScheduleDays)
                ? null
                : _project.ScheduleDays;
            DaySun.IsChecked = days is null || GrabberSchedule.IsDaySelected(days, DayOfWeek.Sunday);
            DayMon.IsChecked = days is null || GrabberSchedule.IsDaySelected(days, DayOfWeek.Monday);
            DayTue.IsChecked = days is null || GrabberSchedule.IsDaySelected(days, DayOfWeek.Tuesday);
            DayWed.IsChecked = days is null || GrabberSchedule.IsDaySelected(days, DayOfWeek.Wednesday);
            DayThu.IsChecked = days is null || GrabberSchedule.IsDaySelected(days, DayOfWeek.Thursday);
            DayFri.IsChecked = days is null || GrabberSchedule.IsDaySelected(days, DayOfWeek.Friday);
            DaySat.IsChecked = days is null || GrabberSchedule.IsDaySelected(days, DayOfWeek.Saturday);
            PeriodBox.Text = Math.Clamp(_project.SchedulePeriodMinutes, 1, 1440)
                .ToString(CultureInfo.InvariantCulture);

            SelectAfterAction(_project.AfterAction);
            AfterActionFileBox.Text = _project.AfterActionFile;
        }
        finally
        {
            _loading = false;
        }
        UpdateTypeUi();
        UpdateStartStopUi();
        UpdateAfterActionUi();
        StatusLine.Text = DescribeProject();
    }

    /// <summary>
    /// Builds a localized one-line summary from the project fields without
    /// round-tripping through the English-only core description.
    /// </summary>
    private string DescribeProject()
    {
        var mode = GrabberSchedule.ParseMode(_project.ScheduleMode);
        if (mode == GrabberScheduleMode.None) return Strings.Get("gs-status-no-schedule");

        var action = GrabberSchedule.ActionFor(_project) switch
        {
            GrabberScheduleAction.ExploreOnly => Strings.Get("gs-action-noun-explore-only"),
            GrabberScheduleAction.DownloadChecked => Strings.Get("gs-action-noun-checked"),
            _ => Strings.Get("gs-action-noun-all")
        };

        if (mode == GrabberScheduleMode.Periodic)
        {
            if (!GrabberSchedule.TryParseClock(_project.ScheduleStart, out var start))
                return Strings.Get("gs-status-no-schedule");
            GrabberSchedule.TryParseClock(_project.ScheduleStop, out var stop);
            var hasStop = stop > TimeSpan.Zero;
            var endOfDay = Strings.Get("gs-end-of-day");
            var window = hasStop
                ? $"{start:hh\\:mm}-{stop:hh\\:mm}"
                : $"{start:hh\\:mm}-{endOfDay}";
            var days = string.IsNullOrWhiteSpace(_project.ScheduleDays)
                ? Strings.Get("gs-daily")
                : DescribeDays(_project.ScheduleDays);
            var period = Math.Clamp(_project.SchedulePeriodMinutes, 1, 1440);
            return Strings.Format("gs-status-periodic", window, period, days, action);
        }

        if (!GrabberSchedule.TryParseOnceStart(_project.ScheduleStart, out var once))
            return Strings.Get("gs-status-no-schedule");
        var stopText = GrabberSchedule.TryParseClock(_project.ScheduleStop, out var onceStop)
            ? Strings.Format("gs-status-until", $"{onceStop:hh\\:mm}")
            : "";
        return Strings.Format("gs-status-one-time",
            once.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), stopText, action);
    }

    private string DescribeDays(string storedDays)
    {
        var keys = new[] { "gs-sun", "gs-mon", "gs-tue", "gs-wed", "gs-thu", "gs-fri", "gs-sat" };
        var names = new List<string>();
        foreach (var part in storedDays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var day)
                && day is >= 0 and <= 6)
            {
                names.Add(Strings.Get(keys[day]));
            }
        }
        return names.Count == 0 ? Strings.Get("gs-daily") : string.Join(", ", names);
    }

    private bool IsPeriodic => PeriodicRadio.IsChecked == true;

    private GrabberScheduleAction SelectedAction =>
        DownloadCheckedRadio.IsChecked == true ? GrabberScheduleAction.DownloadChecked
        : ExploreOnlyRadio.IsChecked == true ? GrabberScheduleAction.ExploreOnly
        : GrabberScheduleAction.ExploreAndDownload;

    private void OnScheduleTypeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdateTypeUi();
    }

    private void UpdateTypeUi()
    {
        if (PeriodicOptions is null) return;
        var periodic = IsPeriodic;
        PeriodicOptions.Visibility = periodic ? Visibility.Visible : Visibility.Collapsed;
        StartDateBox.Visibility = periodic ? Visibility.Collapsed : Visibility.Visible;
        StartFormatHint.Text = periodic ? Strings.Get("gs-time-only") : Strings.Get("gs-time-format-note");
        StartCheck.Content = periodic ? Strings.Get("gs-start-sync-at") : Strings.Get("gs-start-at");
        ExploreOnlyRadio.IsEnabled = !periodic;
        if (periodic && ExploreOnlyRadio.IsChecked == true)
        {
            DownloadAllRadio.IsChecked = true;
        }
    }

    private void OnStartStopChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdateStartStopUi();
    }

    private void UpdateStartStopUi()
    {
        if (StartTimeBox is null) return;
        var start = StartCheck.IsChecked == true;
        var stop = StopCheck.IsChecked == true;
        StartDateBox.IsEnabled = start;
        StartTimeBox.IsEnabled = start;
        StopTimeBox.IsEnabled = stop;
    }

    private void OnAfterActionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) UpdateAfterActionUi();
    }

    private void UpdateAfterActionUi()
    {
        if (AfterActionFileRow is null) return;
        var action = SelectedAfterAction();
        var fileEnabled = action == "open-file";
        AfterActionFileRow.Visibility = fileEnabled ? Visibility.Visible : Visibility.Collapsed;
        AfterActionFileRow.IsEnabled = fileEnabled;
        AfterActionFileBox.IsEnabled = fileEnabled;
        BrowseAfterActionButton.IsEnabled = fileEnabled;
    }

    private string SelectedAfterAction()
        => AfterActionBox.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : "none";

    private void SelectAfterAction(string action)
    {
        foreach (var item in AfterActionBox.Items)
        {
            if (item is ComboBoxItem { Tag: string tag }
                && string.Equals(tag, action, StringComparison.Ordinal))
            {
                AfterActionBox.SelectedItem = item;
                return;
            }
        }
        AfterActionBox.SelectedIndex = 0;
    }

    private void OnBrowseAfterActionFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Strings.Get("gs-browse-open-title"),
            Filter = Strings.Get("file-dialog-all-files")
        };
        if (dialog.ShowDialog(this) == true) AfterActionFileBox.Text = dialog.FileName;
    }

    private bool Fail(string message)
    {
        StatusLine.Text = message;
        return false;
    }

    /// <summary>
    /// Validates the fields and writes them to the project. Returns false and
    /// leaves the project untouched when a value is malformed.
    /// </summary>
    internal bool TryCommit()
    {
        var periodic = IsPeriodic;
        var action = SelectedAction;

        var startEnabled = StartCheck.IsChecked == true;
        var stopEnabled = StopCheck.IsChecked == true;
        if (startEnabled && string.IsNullOrWhiteSpace(StartTimeBox.Text))
            return Fail(Strings.Get("gs-err-start-time"));
        if (stopEnabled && string.IsNullOrWhiteSpace(StopTimeBox.Text))
            return Fail(Strings.Get("gs-err-stop-time"));
        var timeValid = GrabberSchedule.TryParseClock(StartTimeBox.Text, out var start);
        if (periodic && !startEnabled)
            return Fail(Strings.Get("gs-err-period-start"));
        if (startEnabled && !timeValid)
            return Fail(Strings.Get("gs-err-start-time"));

        var dateText = (StartDateBox.Text ?? "").Trim();
        var dateValid = DateTime.TryParseExact(dateText, "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var startDate);
        if (!periodic && startEnabled && dateText.Length > 0 && !dateValid)
            return Fail(Strings.Get("gs-err-start-date"));
        if (!periodic && startEnabled)
        {
            var dateForSchedule = dateValid ? startDate.Date : DateTime.Today;
            var scheduled = dateForSchedule + start;
            if (scheduled < DateTime.Now.AddMinutes(-1))
                return Fail(Strings.Get("gs-err-one-time-past"));
        }

        var stopValid = GrabberSchedule.TryParseClock(StopTimeBox.Text, out var stop);
        if (stopEnabled && !stopValid)
            return Fail(Strings.Get("gs-err-stop-time"));
        if (periodic && startEnabled && stopEnabled && stop == start)
            return Fail(Strings.Get("gs-err-times-differ"));

        var period = Math.Clamp(_project.SchedulePeriodMinutes, 1, 1440);
        if (periodic && (!int.TryParse(PeriodBox.Text.Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out period) || period < 1 || period > 1440))
        {
            return Fail(Strings.Get("gs-err-repeat-range"));
        }

        var days = SelectedDays();
        if (periodic && days.Count == 0)
            return Fail(Strings.Get("gs-err-weekday"));

        var previousMode = GrabberSchedule.ParseMode(_project.ScheduleMode);
        if (periodic)
        {
            _project.ScheduleMode = GrabberSchedule.ModeKey(GrabberScheduleMode.Periodic);
            _project.ScheduleStart = start.ToString(@"hh\:mm", CultureInfo.InvariantCulture);
            _project.ScheduleStop = stopEnabled
                ? stop.ToString(@"hh\:mm", CultureInfo.InvariantCulture)
                : "";
            _project.ScheduleDays = days.Count == 7 ? "" : GrabberSchedule.FormatDays(days);
            _project.SchedulePeriodMinutes = period;
            // Documented behavior: periodic synchronization turns overwrite on.
            _project.OverwriteExisting = true;
            if (action == GrabberScheduleAction.ExploreOnly)
                action = GrabberScheduleAction.ExploreAndDownload;
        }
        else if (!startEnabled)
        {
            _project.ScheduleMode = GrabberSchedule.ModeKey(GrabberScheduleMode.None);
            _project.ScheduleStart = "";
            _project.ScheduleStop = "";
        }
        else
        {
            var date = startEnabled && dateValid ? startDate.Date : DateTime.Today;
            _project.ScheduleMode = GrabberSchedule.ModeKey(GrabberScheduleMode.Once);
            _project.ScheduleStart = GrabberSchedule.FormatOnceStart(date + start);
            _project.ScheduleStop = stopEnabled
                ? stop.ToString(@"hh\:mm", CultureInfo.InvariantCulture)
                : "";
        }

        GrabberSchedule.ApplyAction(_project, action);
        _project.AfterAction = SelectedAfterAction();
        _project.AfterActionFile = AfterActionFileBox.Text.Trim();

        var newMode = GrabberSchedule.ParseMode(_project.ScheduleMode);
        if (previousMode != newMode) _project.ScheduleLastRun = "";

        StatusLine.Text = DescribeProject();
        return true;
    }

    private List<DayOfWeek> SelectedDays()
    {
        var days = new List<DayOfWeek>();
        if (DaySun.IsChecked == true) days.Add(DayOfWeek.Sunday);
        if (DayMon.IsChecked == true) days.Add(DayOfWeek.Monday);
        if (DayTue.IsChecked == true) days.Add(DayOfWeek.Tuesday);
        if (DayWed.IsChecked == true) days.Add(DayOfWeek.Wednesday);
        if (DayThu.IsChecked == true) days.Add(DayOfWeek.Thursday);
        if (DayFri.IsChecked == true) days.Add(DayOfWeek.Friday);
        if (DaySat.IsChecked == true) days.Add(DayOfWeek.Saturday);
        return days;
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (!TryCommit()) return;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // Scripted verification: fill deterministic values without touching the
    // user's settings, then commit into the caller's project clone.
    internal void SmokeConfigure(string mode, string start, string stop, string days,
        int period, GrabberScheduleAction action, string afterAction)
    {
        var periodic = string.Equals(mode, "periodic", StringComparison.OrdinalIgnoreCase);
        PeriodicRadio.IsChecked = periodic;
        OnceRadio.IsChecked = !periodic;
        StartCheck.IsChecked = true;
        if (GrabberSchedule.TryParseOnceStart(start, out var onceStart))
        {
            StartDateBox.Text = onceStart.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            StartTimeBox.Text = onceStart.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
        else
        {
            StartTimeBox.Text = start;
        }
        StopCheck.IsChecked = !string.IsNullOrWhiteSpace(stop);
        StopTimeBox.Text = stop;
        DaySun.IsChecked = GrabberSchedule.IsDaySelected(days, DayOfWeek.Sunday);
        DayMon.IsChecked = GrabberSchedule.IsDaySelected(days, DayOfWeek.Monday);
        DayTue.IsChecked = GrabberSchedule.IsDaySelected(days, DayOfWeek.Tuesday);
        DayWed.IsChecked = GrabberSchedule.IsDaySelected(days, DayOfWeek.Wednesday);
        DayThu.IsChecked = GrabberSchedule.IsDaySelected(days, DayOfWeek.Thursday);
        DayFri.IsChecked = GrabberSchedule.IsDaySelected(days, DayOfWeek.Friday);
        DaySat.IsChecked = GrabberSchedule.IsDaySelected(days, DayOfWeek.Saturday);
        PeriodBox.Text = Math.Clamp(period, 1, 1440).ToString(CultureInfo.InvariantCulture);
        ExploreOnlyRadio.IsChecked = action == GrabberScheduleAction.ExploreOnly;
        DownloadAllRadio.IsChecked = action == GrabberScheduleAction.ExploreAndDownload;
        DownloadCheckedRadio.IsChecked = action == GrabberScheduleAction.DownloadChecked;
        SelectAfterAction(afterAction);
        UpdateTypeUi();
        UpdateStartStopUi();
        UpdateAfterActionUi();
    }
}
