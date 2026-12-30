using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Gannet.Shell;

public partial class RescheduleDialog : Window
{
    // Test seams (same idea as FileInfoDialog.ScheduleNowLocal / ScheduleTimeZone).
    internal static DateTime? NowOverrideLocal;
    internal static TimeZoneInfo? TimeZoneOverride;

    internal DateTime? ScheduledStartUtc { get; private set; }

    private DateTime? _suggestionUtc;
    private ScheduleOptions.SchedulePreset _preset = ScheduleOptions.SchedulePreset.Custom;
    private bool _suppressPresetEvents;

    public RescheduleDialog(DownloadRow row, DateTime currentUtc)
    {
        InitializeComponent();
        var source = NormalizeUtc(row.ScheduledStartUtc ?? currentUtc);
        FileNameText.Text = row.FileNameText;
        var local = TimeZoneInfo.ConvertTimeFromUtc(source, TimeZone);
        DateBox.SelectedDate = local.Date;
        TimeBox.Text = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        RefreshPresetLabels();
        RefreshValidation();
    }

    internal DateTime NowLocal() => NowOverrideLocal ?? DateTime.Now;
    internal TimeZoneInfo TimeZone => TimeZoneOverride ?? TimeZoneInfo.Local;

    internal bool TryValidate(out DateTime utc, out string errorKey, out DateTime? suggestionUtc)
    {
        if (_preset != ScheduleOptions.SchedulePreset.Custom)
        {
            utc = ScheduleOptions.ResolvePresetUtc(_preset, NowLocal(), TimeZone);
            errorKey = "";
            suggestionUtc = null;
            return true;
        }
        var date = DateBox.SelectedDate is { } selected ? DateOnly.FromDateTime(selected) : (DateOnly?)null;
        return ScheduleOptions.TryResolveCustom(date, TimeBox.Text, NowLocal(), TimeZone, out utc, out errorKey, out suggestionUtc);
    }

    private void RefreshPresetLabels()
    {
        if (PresetTonightRadio is null) return;
        var key = ScheduleOptions.PresetLabelKey(ScheduleOptions.SchedulePreset.Tonight, NowLocal());
        var label = Strings.IsReady ? Strings.Get(key) : "Tonight 22:00";
        PresetTonightRadio.Content = label;
        System.Windows.Automation.AutomationProperties.SetName(PresetTonightRadio, label);
    }

    internal void RefreshValidation()
    {
        if (DateBox is null
            || TimeBox is null
            || SaveButton is null
            || SummaryText is null
            || ErrorText is null
            || SuggestionPanel is null)
        {
            return;
        }

        RefreshPresetLabels();
        var ok = TryValidate(out var utc, out var errorKey, out var suggestionUtc);
        _suggestionUtc = suggestionUtc;
        if (ok)
        {
            ErrorText.Visibility = Visibility.Collapsed;
            SuggestionPanel.Visibility = Visibility.Collapsed;
            SummaryText.Text = ScheduleOptions.SummaryText(utc, NowLocal(), TimeZone);
            SaveButton.IsEnabled = true;
            return;
        }
        SummaryText.Text = "";
        ErrorText.Text = Strings.Get(errorKey);
        ErrorText.Visibility = Visibility.Visible;
        if (suggestionUtc is { } suggestion)
        {
            SuggestionText.Text = Strings.Format("schedule-next-valid-format", ScheduleTimeFormat.DayDateTime(suggestion));
            SuggestionPanel.Visibility = Visibility.Visible;
        }
        else
        {
            SuggestionPanel.Visibility = Visibility.Collapsed;
        }
        SaveButton.IsEnabled = false;
    }

    internal bool TryAccept(out DateTime utc)
    {
        if (!TryValidate(out var resolved, out _, out _))
        {
            RefreshValidation();
            utc = default;
            return false;
        }
        utc = NormalizeUtc(resolved);
        return true;
    }

    private static DateTime NormalizeUtc(DateTime value) => value.Kind == DateTimeKind.Local
        ? value.ToUniversalTime()
        : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        TimeBox.Focus();
        TimeBox.SelectAll();
    }

    private void SwitchToCustomFromEdit()
    {
        if (_suppressPresetEvents || _preset == ScheduleOptions.SchedulePreset.Custom) return;
        _preset = ScheduleOptions.SchedulePreset.Custom;
        _suppressPresetEvents = true;
        try
        {
            if (PresetCustomRadio is not null)
                PresetCustomRadio.IsChecked = true;
        }
        finally
        {
            _suppressPresetEvents = false;
        }
    }

    private void OnPresetChanged(object sender, RoutedEventArgs e)
    {
        if (_suppressPresetEvents) return;
        if (DateBox is null || TimeBox is null || SaveButton is null) return;
        if (sender is not RadioButton { Tag: string tag }
            || !Enum.TryParse<ScheduleOptions.SchedulePreset>(tag, out var preset))
        {
            return;
        }

        _preset = preset;
        try
        {
            if (preset != ScheduleOptions.SchedulePreset.Custom)
            {
                var utc = ScheduleOptions.ResolvePresetUtc(preset, NowLocal(), TimeZone);
                _suppressPresetEvents = true;
                try
                {
                    var local = TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZone);
                    DateBox.SelectedDate = local.Date;
                    TimeBox.Text = local.ToString("HH:mm", CultureInfo.InvariantCulture);
                }
                finally
                {
                    _suppressPresetEvents = false;
                }
            }
        }
        finally
        {
            RefreshValidation();
        }
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        SwitchToCustomFromEdit();
        RefreshValidation();
    }

    private void OnDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        SwitchToCustomFromEdit();
        RefreshValidation();
    }

    private void OnUseSuggestion(object sender, RoutedEventArgs e)
    {
        if (_suggestionUtc is not { } suggestion) return;
        _preset = ScheduleOptions.SchedulePreset.Custom;
        _suppressPresetEvents = true;
        try
        {
            if (PresetCustomRadio is not null)
                PresetCustomRadio.IsChecked = true;
            var local = TimeZoneInfo.ConvertTimeFromUtc(suggestion, TimeZone);
            DateBox.SelectedDate = local.Date;
            TimeBox.Text = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
        finally
        {
            _suppressPresetEvents = false;
        }
        RefreshValidation();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!TryAccept(out var utc)) return;
        ScheduledStartUtc = utc;
        DialogResult = true;
    }
}
