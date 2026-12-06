using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using Gannet.Core.Schedules;

namespace Gannet.Shell.Views;

// TASK 0.82 (F19 / SLICE 3): modal editor for a single ScheduleWindow.
public partial class ScheduleWindowEditor : Window
{
    private readonly string _windowId;

    public ScheduleWindow? Result { get; private set; }

    public ScheduleWindowEditor(ScheduleWindow? initial = null)
    {
        InitializeComponent();
        var src = initial ?? CreateDefaultWindow();
        _windowId = string.IsNullOrWhiteSpace(src.Id) ? Guid.NewGuid().ToString("N") : src.Id;

        NameBox.Text = src.Name ?? "";
        EnabledCheck.IsChecked = src.Enabled;
        AllDayCheck.IsChecked = src.AllDay;
        StartLocalBox.Text = string.IsNullOrWhiteSpace(src.StartLocal) ? "09:00" : src.StartLocal;
        EndLocalBox.Text = string.IsNullOrWhiteSpace(src.EndLocal) ? "17:00" : src.EndLocal;
        DownloadLimitBox.Text = src.DownloadLimit.ToString(CultureInfo.InvariantCulture);
        UploadLimitBox.Text = src.UploadLimit.ToString(CultureInfo.InvariantCulture);
        MaxConcurrentBox.Text = src.MaxConcurrent.ToString(CultureInfo.InvariantCulture);

        var days = src.Days;
        MonCheck.IsChecked = days.Includes(DayOfWeek.Monday);
        TueCheck.IsChecked = days.Includes(DayOfWeek.Tuesday);
        WedCheck.IsChecked = days.Includes(DayOfWeek.Wednesday);
        ThuCheck.IsChecked = days.Includes(DayOfWeek.Thursday);
        FriCheck.IsChecked = days.Includes(DayOfWeek.Friday);
        SatCheck.IsChecked = days.Includes(DayOfWeek.Saturday);
        SunCheck.IsChecked = days.Includes(DayOfWeek.Sunday);

        UpdateTimeInputsEnabled();
    }

    private static ScheduleWindow CreateDefaultWindow()
        => new()
        {
            Id = Guid.NewGuid().ToString("N"),
            Enabled = true,
            StartLocal = "09:00",
            EndLocal = "17:00",
            Days = DateTime.Now.DayOfWeek.ToMask()
        };

    private void OnAllDayChanged(object sender, RoutedEventArgs e) => UpdateTimeInputsEnabled();

    private void UpdateTimeInputsEnabled()
    {
        var timeEnabled = AllDayCheck.IsChecked != true;
        StartLocalBox.IsEnabled = timeEnabled;
        EndLocalBox.IsEnabled = timeEnabled;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var dlText = DownloadLimitBox.Text?.Trim() ?? "";
        if (dlText.Length == 0) dlText = "0";
        if (!long.TryParse(dlText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var downloadLimit))
        {
            ValidationText.Text = "Download limit must be a non-negative integer (bytes/s).";
            return;
        }

        var ulText = UploadLimitBox.Text?.Trim() ?? "";
        if (ulText.Length == 0) ulText = "0";
        if (!long.TryParse(ulText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var uploadLimit))
        {
            ValidationText.Text = "Upload limit must be a non-negative integer (bytes/s).";
            return;
        }

        var mcText = MaxConcurrentBox.Text?.Trim() ?? "";
        if (mcText.Length == 0) mcText = "0";
        if (!int.TryParse(mcText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maxConcurrent))
        {
            ValidationText.Text = "Max concurrent must be a non-negative integer.";
            return;
        }

        var allDay = AllDayCheck.IsChecked == true;
        var days = CollectDays();
        if (allDay && days == ScheduleDays.None) days = ScheduleDays.EveryDay;

        var startLocal = StartLocalBox.Text?.Trim() ?? "";
        var endLocal = EndLocalBox.Text?.Trim() ?? "";
        if (allDay && string.IsNullOrEmpty(startLocal)) startLocal = "00:00";
        if (allDay && string.IsNullOrEmpty(endLocal)) endLocal = "00:00";

        var candidate = new ScheduleWindow
        {
            Id = _windowId,
            Name = NameBox.Text?.Trim() ?? "",
            Enabled = EnabledCheck.IsChecked == true,
            AllDay = allDay,
            Days = days,
            StartLocal = startLocal,
            EndLocal = endLocal,
            DownloadLimit = downloadLimit,
            UploadLimit = uploadLimit,
            MaxConcurrent = maxConcurrent
        };

        var tempDoc = new ScheduleDocument { Windows = { candidate } };
        var errors = ScheduleValidator.Validate(tempDoc);
        if (errors.Count > 0)
        {
            ValidationText.Text = string.Join(" | ", errors.Select(err => err.Message));
            return;
        }

        ValidationText.Text = "";
        Result = candidate;
        try
        {
            DialogResult = true;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }

    private ScheduleDays CollectDays()
    {
        var days = ScheduleDays.None;
        if (MonCheck.IsChecked == true) days |= ScheduleDays.Monday;
        if (TueCheck.IsChecked == true) days |= ScheduleDays.Tuesday;
        if (WedCheck.IsChecked == true) days |= ScheduleDays.Wednesday;
        if (ThuCheck.IsChecked == true) days |= ScheduleDays.Thursday;
        if (FriCheck.IsChecked == true) days |= ScheduleDays.Friday;
        if (SatCheck.IsChecked == true) days |= ScheduleDays.Saturday;
        if (SunCheck.IsChecked == true) days |= ScheduleDays.Sunday;
        return days;
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        Result = null;
        if (!System.Windows.Interop.ComponentDispatcher.IsThreadModal)
            Close();
    }
}
