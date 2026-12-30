using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Gannet.Shell;

public partial class FileInfoDialog
{
    internal Func<DateTime> ScheduleNowLocal { get; set; } = () => DateTime.Now;
    internal TimeZoneInfo ScheduleTimeZone { get; set; } = TimeZoneInfo.Local;
    internal Action<string>? EditQueuesRequested { get; set; }

    private bool _schedulePanelOpen;
    private bool _suppressScheduleEvents;
    private ScheduleSelection _confirmedScheduleSelection = ScheduleSelection.None;
    private DateTime? _confirmedScheduleUtc;
    private string? _confirmedQueueKey;
    private DateTime? _scheduleSuggestionUtc;
    private ScheduleOptions.SchedulePreset _schedulePreset = ScheduleOptions.SchedulePreset.Tonight;
    private object? _savedStartContent;
    private object? _savedStartTooltip;
    private bool _savedStartMenuEnabled;

    internal void OpenSchedulePanel()
    {
        if (!_schedulePanelOpen)
        {
            _savedStartContent = StartButton.Content;
            _savedStartTooltip = StartButton.ToolTip;
            _savedStartMenuEnabled = StartMenuButton?.IsEnabled ?? false;
        }

        _confirmedScheduleSelection = ScheduleSelection.None;
        _confirmedScheduleUtc = null;
        _confirmedQueueKey = null;
        _scheduleSuggestionUtc = null;
        _schedulePanelOpen = true;

        var nowLocal = ScheduleNowLocal();
        var nextHour = new DateTime(nowLocal.Year, nowLocal.Month, nowLocal.Day, nowLocal.Hour, 0, 0).AddHours(1);
        var tonightLabel = Strings.Get(ScheduleOptions.PresetLabelKey(ScheduleOptions.SchedulePreset.Tonight, nowLocal));

        _suppressScheduleEvents = true;
        try
        {
            SchedulePanel.Visibility = Visibility.Visible;
            SchedulePresetTonightRadio.Content = tonightLabel;
            AutomationProperties.SetName(SchedulePresetTonightRadio, tonightLabel);

            ScheduleStartAtRadio.IsChecked = true;
            ScheduleQueueRadio.IsChecked = false;
            ScheduleStartAtPanel.Visibility = Visibility.Visible;
            ScheduleQueuePanel.Visibility = Visibility.Collapsed;

            _schedulePreset = ScheduleOptions.SchedulePreset.Tonight;
            SchedulePresetTonightRadio.IsChecked = true;
            ScheduleCustomPanel.Visibility = Visibility.Collapsed;

            ScheduleDatePicker.DisplayDateStart = nowLocal.Date;
            ScheduleDatePicker.SelectedDate = nowLocal.Date;
            ScheduleTimeBox.Text = nextHour.ToString("HH:mm", CultureInfo.InvariantCulture);

            ScheduleAutostartWarning.Visibility = !_settings.AutoStartWithWindows
                ? Visibility.Visible
                : Visibility.Collapsed;
            ScheduleEditQueuesButton.Visibility = EditQueuesRequested is not null && !IsStandaloneModeless
                ? Visibility.Visible
                : Visibility.Collapsed;

            var initialQueueKey = (QueueBox.SelectedValue as string)
                ?? (QueueBox.SelectedItem as QueueLaneOption)?.Key
                ?? QueueNames.MainQueueKey;
            RefreshScheduleQueues();
            if (ScheduleQueueBox.Items.Cast<QueueLaneOption>()
                .Any(o => string.Equals(o.Key, initialQueueKey, StringComparison.Ordinal)))
            {
                ScheduleQueueBox.SelectedValue = initialQueueKey;
            }
        }
        finally
        {
            _suppressScheduleEvents = false;
        }

        ClearScheduleError();
        RefreshScheduleView();
        ApplyScheduleFooter(ScheduleSummaryText.Text);
        ScheduleStartAtRadio.Focus();
    }

    internal void CloseSchedulePanel()
    {
        if (!_schedulePanelOpen) return;

        _schedulePanelOpen = false;
        _confirmedScheduleSelection = ScheduleSelection.None;
        _confirmedScheduleUtc = null;
        _confirmedQueueKey = null;

        SchedulePanel.Visibility = Visibility.Collapsed;
        ClearScheduleError();

        StartButton.Content = _savedStartContent;
        StartButton.ToolTip = _savedStartTooltip;
        if (StartMenuButton is not null)
            StartMenuButton.IsEnabled = _savedStartMenuEnabled;

        StartButton.Focus();
    }

    internal void ResetConfirmedSchedule()
    {
        _confirmedScheduleSelection = ScheduleSelection.None;
        _confirmedScheduleUtc = null;
        _confirmedQueueKey = null;
        if (_schedulePanelOpen)
            CloseSchedulePanel();
    }

    internal void RefreshScheduleQueues()
    {
        var currentKey = ScheduleQueueBox.SelectedValue as string;
        var items = new List<QueueLaneOption>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var defs = _settings.Queues ?? new List<QueueDefinition>();

        var ordered = defs
            .Where(d => d is not null && !string.IsNullOrWhiteSpace(d.Name))
            .OrderBy(d => string.Equals(QueueNames.NormalizeKey(d.Name), QueueNames.MainQueueKey, StringComparison.Ordinal) ? 0 : 1);

        foreach (var def in ordered)
        {
            var key = QueueNames.NormalizeKey(def.Name);
            if (seen.Add(key))
                items.Add(new QueueLaneOption(key, QueueNames.DisplayName(def.Name)));
        }

        if (items.Count == 0)
            items.Add(new QueueLaneOption(QueueNames.MainQueueKey, QueueNames.DisplayName(QueueNames.MainQueueKey)));

        var previousSuppress = _suppressScheduleEvents;
        _suppressScheduleEvents = true;
        try
        {
            ScheduleQueueBox.ItemsSource = items;
            if (!string.IsNullOrWhiteSpace(currentKey)
                && items.Any(i => string.Equals(i.Key, currentKey, StringComparison.Ordinal)))
            {
                ScheduleQueueBox.SelectedValue = currentKey;
            }
            else
            {
                ScheduleQueueBox.SelectedValue = items[0].Key;
            }
        }
        finally
        {
            _suppressScheduleEvents = previousSuppress;
        }
    }

    internal static bool ShouldShowScheduleRefreshNote(IReadOnlyList<BrowserCookie>? cookies, string? referrer)
        => cookies is { Count: > 0 } || !string.IsNullOrWhiteSpace(referrer);

    private void RefreshScheduleRefreshNote()
    {
        if (ScheduleRefreshNote is null) return;
        ScheduleRefreshNote.Visibility = ShouldShowScheduleRefreshNote(_browserCookies, _browserReferrer)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    internal void RefreshScheduleView()
    {
        if (ScheduleStartAtRadio is null || ScheduleQueueRadio is null
            || ScheduleSummaryText is null || ScheduleQueueNoteText is null)
            return;

        RefreshScheduleRefreshNote();

        var nowLocal = ScheduleNowLocal();
        var tz = ScheduleTimeZone;

        if (ScheduleQueueRadio.IsChecked == true)
        {
            var selectedKey = SelectedScheduleQueueKey();
            var def = FindQueueDefinition(selectedKey)
                ?? new QueueDefinition { Name = QueueNames.DisplayName(selectedKey) };
            var note = ScheduleOptions.QueueNoteText(def, ScheduleOptions.NowUtc(nowLocal, tz), tz);
            ScheduleQueueNoteText.Text = note;
            ScheduleSummaryText.Text = note;
            ClearScheduleError();
            StartButton.ToolTip = string.IsNullOrWhiteSpace(note) ? null : note;
            return;
        }

        if (_schedulePreset == ScheduleOptions.SchedulePreset.Custom)
        {
            DateOnly? date = ScheduleDatePicker.SelectedDate is { } dt
                ? DateOnly.FromDateTime(dt)
                : null;
            if (ScheduleOptions.TryResolveCustom(date, ScheduleTimeBox.Text, nowLocal, tz, out var customUtc, out var errorKey, out var suggestionUtc))
            {
                var summary = ScheduleOptions.SummaryText(customUtc, nowLocal, tz);
                ScheduleSummaryText.Text = summary;
                ClearScheduleError();
                StartButton.ToolTip = summary;
            }
            else
            {
                ScheduleSummaryText.Text = "";
                ShowScheduleError(errorKey, suggestionUtc);
                StartButton.ToolTip = null;
            }
            return;
        }

        var presetUtc = ScheduleOptions.ResolvePresetUtc(_schedulePreset, nowLocal, tz);
        var presetSummary = ScheduleOptions.SummaryText(presetUtc, nowLocal, tz);
        ScheduleSummaryText.Text = presetSummary;
        ClearScheduleError();
        StartButton.ToolTip = presetSummary;
    }

    private void ApplyScheduleFooter(string? summary)
    {
        StartButton.Content = Strings.Get("schedule-confirm");
        if (StartMenuButton is not null)
            StartMenuButton.IsEnabled = false;
        StartButton.ToolTip = string.IsNullOrWhiteSpace(summary) ? null : summary;
    }

    private void ClearScheduleError()
    {
        _scheduleSuggestionUtc = null;
        if (ScheduleErrorText is not null)
        {
            ScheduleErrorText.Text = "";
            ScheduleErrorText.Visibility = Visibility.Collapsed;
        }
        if (ScheduleSuggestionPanel is not null)
            ScheduleSuggestionPanel.Visibility = Visibility.Collapsed;
        if (ScheduleSuggestionText is not null)
            ScheduleSuggestionText.Text = "";
    }

    private void ShowScheduleError(string errorKey, DateTime? suggestionUtc)
    {
        if (ScheduleErrorText is not null)
        {
            ScheduleErrorText.Text = Strings.Get(errorKey);
            ScheduleErrorText.Visibility = Visibility.Visible;
        }

        _scheduleSuggestionUtc = suggestionUtc;
        if (suggestionUtc is { } sug)
        {
            ScheduleSuggestionText.Text = Strings.Format("schedule-next-valid-format", ScheduleTimeFormat.DayDateTime(sug));
            ScheduleSuggestionPanel.Visibility = Visibility.Visible;
        }
        else
        {
            ScheduleSuggestionText.Text = "";
            ScheduleSuggestionPanel.Visibility = Visibility.Collapsed;
        }
    }

    private string SelectedScheduleQueueKey()
        => (ScheduleQueueBox?.SelectedValue as string)
           ?? (ScheduleQueueBox?.SelectedItem as QueueLaneOption)?.Key
           ?? QueueNames.MainQueueKey;

    private QueueDefinition? FindQueueDefinition(string key)
        => (_settings.Queues ?? new List<QueueDefinition>())
            .FirstOrDefault(d => d is not null
                && !string.IsNullOrWhiteSpace(d.Name)
                && string.Equals(QueueNames.NormalizeKey(d.Name), key, StringComparison.Ordinal));

    private void OnScheduleModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_schedulePanelOpen || _suppressScheduleEvents) return;
        var isQueue = ScheduleQueueRadio?.IsChecked == true;
        if (ScheduleStartAtPanel is not null)
            ScheduleStartAtPanel.Visibility = isQueue ? Visibility.Collapsed : Visibility.Visible;
        if (ScheduleQueuePanel is not null)
            ScheduleQueuePanel.Visibility = isQueue ? Visibility.Visible : Visibility.Collapsed;
        RefreshScheduleView();
    }

    private void OnSchedulePresetChanged(object sender, RoutedEventArgs e)
    {
        if (!_schedulePanelOpen || _suppressScheduleEvents) return;
        if (sender is RadioButton { Tag: string tag }
            && Enum.TryParse<ScheduleOptions.SchedulePreset>(tag, out var parsed))
        {
            _schedulePreset = parsed;
        }
        if (ScheduleCustomPanel is not null)
            ScheduleCustomPanel.Visibility = _schedulePreset == ScheduleOptions.SchedulePreset.Custom
                ? Visibility.Visible
                : Visibility.Collapsed;
        ClearScheduleError();
        RefreshScheduleView();
    }

    private void OnScheduleFieldChanged(object sender, EventArgs e)
    {
        if (!_schedulePanelOpen || _suppressScheduleEvents) return;
        RefreshScheduleView();
    }

    private void OnScheduleQueueChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_schedulePanelOpen || _suppressScheduleEvents) return;
        ClearScheduleError();
        RefreshScheduleView();
    }

    private void OnScheduleBackClick(object sender, RoutedEventArgs e)
        => CloseSchedulePanel();

    private void OnScheduleUseSuggestionClick(object sender, RoutedEventArgs e)
    {
        if (_scheduleSuggestionUtc is not { } sug) return;
        var local = TimeZoneInfo.ConvertTimeFromUtc(sug, ScheduleTimeZone);

        _suppressScheduleEvents = true;
        try
        {
            _schedulePreset = ScheduleOptions.SchedulePreset.Custom;
            SchedulePresetCustomRadio.IsChecked = true;
            ScheduleCustomPanel.Visibility = Visibility.Visible;
            ScheduleDatePicker.SelectedDate = local.Date;
            ScheduleTimeBox.Text = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        }
        finally
        {
            _suppressScheduleEvents = false;
        }

        ClearScheduleError();
        RefreshScheduleView();
    }

    private void OnScheduleEditQueuesClick(object sender, RoutedEventArgs e)
    {
        if (EditQueuesRequested is not { } hook) return;
        var key = SelectedScheduleQueueKey();
        if (string.IsNullOrWhiteSpace(key)) return;
        hook(key);
        RefreshScheduleQueues();
        RefreshScheduleView();
    }

    private void OnScheduleConfirm()
    {
        var nowLocal = ScheduleNowLocal();
        var tz = ScheduleTimeZone;

        if (ScheduleQueueRadio.IsChecked == true)
        {
            _confirmedScheduleSelection = ScheduleSelection.Queue;
            _confirmedScheduleUtc = null;
            _confirmedQueueKey = SelectedScheduleQueueKey();
            CloseWithMode(false);
            return;
        }

        DateTime scheduledUtc;
        if (_schedulePreset == ScheduleOptions.SchedulePreset.Custom)
        {
            DateOnly? date = ScheduleDatePicker.SelectedDate is { } dt
                ? DateOnly.FromDateTime(dt)
                : null;
            if (!ScheduleOptions.TryResolveCustom(date, ScheduleTimeBox.Text, nowLocal, tz, out scheduledUtc, out var errorKey, out var suggestionUtc))
            {
                RefreshScheduleView();
                if (errorKey == "schedule-error-pick-date")
                    ScheduleDatePicker.Focus();
                else if (errorKey == "schedule-error-invalid-time")
                    ScheduleTimeBox.Focus();
                else if (errorKey == "schedule-error-past" && suggestionUtc.HasValue)
                    ScheduleUseSuggestionButton.Focus();
                else
                    ScheduleTimeBox.Focus();
                return;
            }
        }
        else
        {
            scheduledUtc = ScheduleOptions.ResolvePresetUtc(_schedulePreset, nowLocal, tz);
        }

        _confirmedScheduleSelection = ScheduleSelection.StartAt;
        _confirmedScheduleUtc = scheduledUtc;
        _confirmedQueueKey = null;
        CloseWithMode(false);
    }
}
