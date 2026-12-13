using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Gannet.Core.Schedules;

namespace Gannet.Shell;

public partial class SchedulerDialog : Window
{
    private enum UnsavedChoice { Save, Discard, Cancel }

    private sealed class QueueListItem : INotifyPropertyChanged
    {
        public QueueDefinition Def { get; }
        public string DisplayName => MainWindow.QueueDisplayName(Def.Name);
        public Brush DotBrush { get; private set; } = Brushes.Gray;
        public string DetailText { get; private set; } = "";
        public string ChipText { get; private set; } = "";
        public Brush ChipBackground { get; private set; } = Brushes.Transparent;
        public Brush ChipForeground { get; private set; } = Brushes.Gray;

        public QueueListItem(QueueDefinition def) => Def = def;

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Update(Brush dotBrush, string detailText, string chipText, Brush chipBackground, Brush chipForeground)
        {
            DotBrush = dotBrush;
            DetailText = detailText;
            ChipText = chipText;
            ChipBackground = chipBackground;
            ChipForeground = chipForeground;
            Refresh();
        }

        public void Refresh()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisplayName)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DotBrush)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DetailText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChipText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChipBackground)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ChipForeground)));
        }
    }

    private sealed class FileRowVm : INotifyPropertyChanged
    {
        private int _number;

        public DownloadRow Row { get; }

        public int Number
        {
            get => _number;
            set
            {
                if (_number == value) return;
                _number = value;
                OnPropertyChanged(nameof(Number));
            }
        }

        public string FullName => Row.FileNameText;
        public string FileName => MiddleEllipsis(Row.FileNameText, 42);
        public string Status => Strings.IsReady && !string.IsNullOrWhiteSpace(Row.StateLabel)
            ? Row.StateLabel
            : Row.StatusText;
        public string SizeText => Row.SizeText;
        public double Percent => Row.Percent;
        public string TimeLeftText => Row.TimeLeftText;
        public bool IsActive => Row.State is DownloadState.Running or DownloadState.Probing or DownloadState.Seeding;

        public FileRowVm(DownloadRow row, int number)
        {
            Row = row;
            _number = number;
            Row.PropertyChanged += OnRowPropertyChanged;
        }

        public void Detach() => Row.PropertyChanged -= OnRowPropertyChanged;

        private void OnRowPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            OnPropertyChanged(nameof(FileName));
            OnPropertyChanged(nameof(FullName));
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(SizeText));
            OnPropertyChanged(nameof(Percent));
            OnPropertyChanged(nameof(TimeLeftText));
            OnPropertyChanged(nameof(IsActive));
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged(string propertyName)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    private static readonly (DayOfWeek Day, ScheduleDays Mask)[] OrderedDays =
    {
        (DayOfWeek.Monday, ScheduleDays.Monday),
        (DayOfWeek.Tuesday, ScheduleDays.Tuesday),
        (DayOfWeek.Wednesday, ScheduleDays.Wednesday),
        (DayOfWeek.Thursday, ScheduleDays.Thursday),
        (DayOfWeek.Friday, ScheduleDays.Friday),
        (DayOfWeek.Saturday, ScheduleDays.Saturday),
        (DayOfWeek.Sunday, ScheduleDays.Sunday)
    };

    private readonly AppSettings _settings;
    private readonly DownloadManager _manager;
    private readonly Action<string> _startNow;
    private readonly Action<string, bool> _stopNow;
    private readonly Func<string, bool> _isRunning;
    private readonly Func<string, bool> _isPaused;
    private readonly Action<string, bool>? _setPaused;
    private readonly List<QueueDefinition> _working;
    private readonly Dictionary<QueueDefinition, string> _originalNames = new();
    private readonly ObservableCollection<QueueListItem> _items;
    private readonly ObservableCollection<FileRowVm> _fileVms = new();
    private readonly List<ToggleButton> _dayButtons = new();
    private readonly DispatcherTimer _timer;
    private readonly string _snapshotJson;
    private QueueListItem? _loadedItem;
    private FileRowVm? _dragCandidateVm;
    private Point _dragStartPoint;
    private bool _loading;
    private bool _startTimeTouched;
    private bool _stopTimeTouched;
    private bool _saveAttempted;
    private Control? _firstInvalidControl;
    private bool _suppressSwitchGuard;
    private bool _suppressFilesSelectionChanged;
    private bool _forceClose;
    private bool _suppressNextCancelClose;
    private bool? _wakeTimerSupported;

    public SchedulerDialog(
        AppSettings settings,
        DownloadManager manager,
        string initialQueue,
        Action<string> startNow,
        Action<string, bool> stopNow,
        Func<string, bool>? isRunning = null,
        Func<string, bool>? isPaused = null,
        Action<string, bool>? setPaused = null)
    {
        InitializeComponent();
        _settings = settings;
        _manager = manager;
        _startNow = startNow;
        _stopNow = stopNow;
        _isRunning = isRunning ?? (_ => false);
        _isPaused = isPaused ?? (_ => false);
        _setPaused = setPaused;

        ApplyWindowBounds(settings);
        BuildDayButtons();
        PopulateTimeCombo(StartTimeBox);
        PopulateTimeCombo(StopTimeBox);
        StartTimeBox.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (_loading) return;
            _startTimeTouched = true;
            OnPaneEdited();
        }));
        StopTimeBox.AddHandler(TextBoxBase.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (_loading) return;
            _stopTimeTouched = true;
            OnPaneEdited();
        }));

        _working = new List<QueueDefinition>();
        foreach (var q in settings.Queues)
        {
            var copy = q.Clone();
            copy.Name = QueueNames.NormalizeKey(copy.Name);
            if (_working.Any(existing => string.Equals(existing.Name, copy.Name, StringComparison.Ordinal))) continue;
            if (isPaused is not null) copy.SchedulePaused = isPaused(copy.Name);
            _working.Add(copy);
            _originalNames[copy] = copy.Name;
        }
        if (!_working.Any(q => q.Name == QueueNames.MainQueueKey))
        {
            var main = new QueueDefinition { Name = QueueNames.MainQueueKey };
            if (isPaused is not null) main.SchedulePaused = isPaused(main.Name);
            _working.Insert(0, main);
            _originalNames[main] = main.Name;
        }

        _snapshotJson = SerializeWorkingForDirtyCheck();
        _items = new ObservableCollection<QueueListItem>(_working.Select(q => new QueueListItem(q)));
        QueueList.ItemsSource = _items;
        FilesList.ItemsSource = _fileVms;

        var initialKey = QueueNames.NormalizeKey(initialQueue);
        var selected = _items.FirstOrDefault(i => string.Equals(i.Def.Name, initialKey, StringComparison.Ordinal))
                       ?? _items.FirstOrDefault();
        _loading = true;
        QueueList.SelectedItem = selected;
        _loading = false;

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTimerTick;
        _timer.Start();

        ApplyPane();
        RefreshQueueItems();
        LoadSelected();
    }

    internal static int RetryLimitFromMode(string mode, int count) => mode switch
    {
        "none" => -1,
        "until" => 0,
        _ => Math.Clamp(count, 1, 10)
    };

    internal static (string Mode, int Count) RetryModeFromLimit(int limit) =>
        limit < 0 ? ("none", 1) : limit == 0 ? ("until", 1) : ("count", Math.Clamp(limit, 1, 10));

    internal static string FileCategory(DownloadState state) => state switch
    {
        DownloadState.Running or DownloadState.Probing or DownloadState.Seeding => "active",
        DownloadState.Error or DownloadState.Stalled => "failed",
        DownloadState.Completed => "completed",
        _ => "waiting"
    };

    internal static string MiddleEllipsis(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text) || maxChars <= 0) return "";
        if (text.Length <= maxChars) return text;
        if (maxChars < 4) return text[..maxChars];
        var available = maxChars - 1;
        var headLen = (available + 1) / 2;
        var tailLen = available - headLen;
        return string.Concat(text.AsSpan(0, headLen), "\u2026", text.AsSpan(text.Length - tailLen));
    }

    internal static void ApplyPreset(QueueDefinition def, string preset)
    {
        switch (preset)
        {
            case "overnight":
                def.Days = (int)ScheduleDays.EveryDay;
                def.StartTime = "22:00";
                def.StopTime = "06:00";
                def.IsPeriodic = false;
                break;
            case "weekdays":
                def.Days = (int)ScheduleDays.Weekdays;
                if (string.IsNullOrWhiteSpace(def.StartTime))
                {
                    def.StartTime = "22:00";
                    def.StopTime = "06:00";
                }
                break;
            case "weekends":
                def.Days = (int)ScheduleDays.Weekends;
                if (string.IsNullOrWhiteSpace(def.StartTime))
                {
                    def.StartTime = "22:00";
                    def.StopTime = "06:00";
                }
                break;
            case "everyhour":
                def.Days = (int)ScheduleDays.EveryDay;
                def.IsPeriodic = true;
                def.PeriodMinutes = 60;
                if (string.IsNullOrWhiteSpace(def.StartTime))
                {
                    def.StartTime = "22:00";
                    def.StopTime = "06:00";
                }
                break;
        }
    }

    private void ApplyWindowBounds(AppSettings settings)
    {
        var workArea = SystemParameters.WorkArea;
        var areaW = workArea.Width > 0 ? workArea.Width : 1280;
        var areaH = workArea.Height > 0 ? workArea.Height : 800;

        Width = settings.SchedulerDialogWidth is { } savedW && !double.IsNaN(savedW) && !double.IsInfinity(savedW)
            ? Math.Clamp(savedW, MinWidth, Math.Max(MinWidth, areaW))
            : Math.Min(760, Math.Max(MinWidth, areaW - 16));
        Height = settings.SchedulerDialogHeight is { } savedH && !double.IsNaN(savedH) && !double.IsInfinity(savedH)
            ? Math.Clamp(savedH, MinHeight, Math.Max(MinHeight, areaH))
            : Math.Min(560, Math.Max(MinHeight, areaH - 16));
    }

    private void BuildDayButtons()
    {
        var dtf = CultureInfo.CurrentCulture.DateTimeFormat;
        var chipStyle = TryFindResource("DayChipStyle") as Style;
        foreach (var (day, mask) in OrderedDays)
        {
            var fullName = dtf.GetDayName(day);
            var abbr = dtf.GetAbbreviatedDayName(day);
            var label = abbr.Length >= 2
                ? abbr[..2]
                : (dtf.GetShortestDayName(day) is { Length: >= 2 } s ? s[..2] : abbr);
            var btn = new ToggleButton
            {
                Content = label,
                Tag = mask,
                ToolTip = fullName,
                Margin = new Thickness(4)
            };
            if (chipStyle is not null) btn.Style = chipStyle;
            AutomationProperties.SetName(btn, fullName);
            btn.Checked += OnPaneEditedControl;
            btn.Unchecked += OnPaneEditedControl;
            _dayButtons.Add(btn);
            DaysPanel.Children.Add(btn);
        }
    }

    private static void PopulateTimeCombo(ComboBox box)
    {
        box.Items.Clear();
        for (var hour = 0; hour < 24; hour++)
        {
            for (var minute = 0; minute < 60; minute += 30)
            {
                box.Items.Add(FormatTimeValue(new TimeOnly(hour, minute)));
            }
        }
    }

    private static void SetTimeComboText(ComboBox box, string text)
    {
        box.Text = text;
        var match = string.IsNullOrEmpty(text)
            ? null
            : box.Items.Cast<object>().FirstOrDefault(i => string.Equals(i.ToString(), text, StringComparison.Ordinal));
        box.SelectedItem = match;
        box.Text = text;
    }

    private static string FormatTimeValue(TimeOnly time)
        => time.ToString("t", CultureInfo.CurrentCulture);

    internal static bool TryParseTimeValue(string? text, out TimeOnly value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var trimmed = text.Trim();
        if (TimeOnly.TryParse(trimmed, CultureInfo.CurrentCulture, DateTimeStyles.None, out value))
            return true;
        return TimeOnly.TryParseExact(trimmed, new[] { "HH:mm", "H:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out value);
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        RefreshFiles();
        RefreshQueueItems();
        RefreshRuntimeButtons();
        if (ScheduledPanel.Visibility == Visibility.Visible)
        {
            RefreshPreview();
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        _timer.Stop();
        foreach (var vm in _fileVms) vm.Detach();
        try
        {
            if (ActualWidth >= MinWidth && ActualHeight >= MinHeight)
            {
                _settings.SchedulerDialogWidth = ActualWidth;
                _settings.SchedulerDialogHeight = ActualHeight;
                _settings.Save();
            }
        }
        catch
        {
        }
        base.OnClosed(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_forceClose)
        {
            base.OnClosing(e);
            return;
        }
        if (_suppressNextCancelClose)
        {
            _suppressNextCancelClose = false;
            e.Cancel = true;
            return;
        }
        if (HasUnsavedChanges())
        {
            e.Cancel = true;
            Dispatcher.BeginInvoke(RequestClose);
            return;
        }
        base.OnClosing(e);
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
        {
            e.Handled = true;
            OnSaveClick(sender, e);
        }
    }

    // Segment switch: two visibility-switched panes replace the legacy
    // TabControl, so the dialog keeps the root foreground inheritance.
    private void OnPaneChanged(object sender, RoutedEventArgs e) => ApplyPane();

    private void ApplyPane()
    {
        if (SchedulePane is null || FilesPane is null) return;
        var files = FilesTab?.IsChecked == true;
        SchedulePane.Visibility = files ? Visibility.Collapsed : Visibility.Visible;
        FilesPane.Visibility = files ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Commit(AppSettings settings)
    {
        settings.Queues = _working.Select(q => q.Clone()).ToList();
        if (!settings.Queues.Any(q => q.Name == QueueNames.MainQueueKey))
        {
            settings.Queues.Insert(0, new QueueDefinition { Name = QueueNames.MainQueueKey });
        }
        if (ActualWidth >= MinWidth && ActualHeight >= MinHeight)
        {
            settings.SchedulerDialogWidth = ActualWidth;
            settings.SchedulerDialogHeight = ActualHeight;
        }
    }

    private QueueListItem? Selected => QueueList.SelectedItem as QueueListItem;

    private void OnQueueSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _suppressSwitchGuard) return;
        var nextItem = Selected;
        if (ReferenceEquals(nextItem, _loadedItem)) return;

        if (PaneDiffersFromWorking())
        {
            var choice = PromptUnsaved();
            if (choice == UnsavedChoice.Cancel)
            {
                _suppressSwitchGuard = true;
                try { QueueList.SelectedItem = _loadedItem; }
                finally { _suppressSwitchGuard = false; }
                return;
            }
            if (choice == UnsavedChoice.Save && !ApplyPaneToWorking())
            {
                _suppressSwitchGuard = true;
                try { QueueList.SelectedItem = _loadedItem; }
                finally { _suppressSwitchGuard = false; }
                return;
            }
        }

        LoadSelected();
    }

    private void LoadSelected()
    {
        _loading = true;
        try
        {
            var item = Selected;
            _loadedItem = item;
            if (item is null)
            {
                QueueNameBox.Text = "";
                QueueNameBox.ToolTip = null;
                QueueNameBox.IsEnabled = false;
                _startTimeTouched = false;
                _stopTimeTouched = false;
                _saveAttempted = false;
                RefreshRuntimeButtons();
                RefreshValidation();
                return;
            }

            var def = item.Def;
            var isBuiltIn = QueueNames.IsMainQueue(def.Name) || QueueNames.IsSyncQueue(def.Name);

            QueueNameBox.Text = isBuiltIn ? item.DisplayName : def.Name;
            QueueNameBox.ToolTip = item.DisplayName;
            QueueNameBox.IsEnabled = !isBuiltIn;

            RenameQueueMenuItem.IsEnabled = !isBuiltIn;
            DeleteQueueMenuItem.IsEnabled = !isBuiltIn;
            DeleteQueueMenuItem.ToolTip = isBuiltIn
                ? Strings.GetOr("delete-builtin-queue-tooltip", "Built-in queues can't be deleted.")
                : null;

            var isScheduled = TryParseTimeValue(def.StartTime, out var startTime);
            ManualModeRadio.IsChecked = !isScheduled;
            ScheduledModeRadio.IsChecked = isScheduled;

            SetTimeComboText(StartTimeBox, isScheduled ? FormatTimeValue(startTime) : "");

            var hasStop = TryParseTimeValue(def.StopTime, out var stopTime);
            StopAtToggle.IsChecked = hasStop;
            SetTimeComboText(StopTimeBox, hasStop ? FormatTimeValue(stopTime) : "");
            StopTimeBox.IsEnabled = hasStop;

            var days = (ScheduleDays)def.Days & ScheduleDays.EveryDay;
            foreach (var btn in _dayButtons)
            {
                var mask = (ScheduleDays)btn.Tag;
                btn.IsChecked = days.HasFlag(mask);
            }

            SelectComboByTag(MissedPolicyBox, string.IsNullOrWhiteSpace(def.MissedPolicy) ? "start" : def.MissedPolicy, "start");

            RepeatBox.IsChecked = def.IsPeriodic;
            PeriodBox.Text = Math.Max(1, def.PeriodMinutes).ToString(CultureInfo.InvariantCulture);

            var (retryMode, retryCount) = RetryModeFromLimit(def.RetryLimit);
            SelectComboByTag(RetryModeBox, retryMode, "count");
            RetryCountBox.Text = retryCount.ToString(CultureInfo.InvariantCulture);
            UpdateRetryCountVisibility();
            RetryDelayBox.Text = Math.Clamp(def.RetryDelaySeconds >= 1 ? def.RetryDelaySeconds : 30, 1, 3600)
                .ToString(CultureInfo.InvariantCulture);

            SelectComboByTag(AfterActionBox, string.IsNullOrWhiteSpace(def.AfterAction) ? "none" : def.AfterAction, "none");
            AfterActionFileBox.Text = def.AfterActionFile;
            ForceBox.IsChecked = def.ForceClose;

            WakeBox.IsChecked = def.WakeToStart;
            KeepAwakeBox.IsChecked = def.KeepAwakeWhileRunning;
            MeteredBox.IsChecked = def.DontRunOnMetered;

            _startTimeTouched = false;
            _stopTimeTouched = false;
            _saveAttempted = false;
            StatusLine.Text = "";

            UpdateModeVisibility();
            UpdateRepeatVisibility();
            UpdateAfterActionVisibility();
            UpdateWakeWarningVisibility();
            RefreshAutoStartNotice();
            RefreshFiles();
            RefreshQueueItems();
            RefreshRuntimeButtons();
            RefreshPreview();
            RefreshValidation();
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnPaneEdited()
    {
        if (_loading) return;
        UpdateModeVisibility();
        UpdateRepeatVisibility();
        UpdateAfterActionVisibility();
        UpdateWakeWarningVisibility();
        RefreshAutoStartNotice();
        RefreshPreview();
        RefreshValidation();
    }

    private void OnPaneEditedControl(object sender, RoutedEventArgs e) => OnPaneEdited();

    private void OnTextEdited(object sender, TextChangedEventArgs e) => OnPaneEdited();

    private void OnComboSelectionEdited(object sender, SelectionChangedEventArgs e) => OnPaneEdited();

    private void OnQueueNameChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        QueueNameBox.ToolTip = string.IsNullOrWhiteSpace(QueueNameBox.Text) ? null : QueueNameBox.Text;
        RefreshValidation();
    }

    private void OnRunModeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (ScheduledModeRadio.IsChecked == true && !TryParseTimeValue(StartTimeBox.Text, out _))
        {
            _loading = true;
            try
            {
                var text = FormatTimeValue(new TimeOnly(22, 0));
                StartTimeBox.Text = text;
                var match = StartTimeBox.Items.Cast<object>().FirstOrDefault(i => string.Equals(i.ToString(), text, StringComparison.Ordinal));
                if (match is not null) StartTimeBox.SelectedItem = match;
                StartTimeBox.Text = text; // re-assert after selection
            }
            finally
            {
                _loading = false;
            }
            _startTimeTouched = false;
        }
        RefreshRuntimeButtons();
        OnPaneEdited();
    }

    private void OnStopToggleChanged(object sender, RoutedEventArgs e)
    {
        StopTimeBox.IsEnabled = StopAtToggle.IsChecked == true;
        if (StopAtToggle.IsChecked != true) _stopTimeTouched = false;
        if (_loading) return;
        OnPaneEdited();
    }

    private void OnRetryModeChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateRetryCountVisibility();
        if (_loading) return;
        OnPaneEdited();
    }

    private void OnAfterActionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateAfterActionVisibility();
        if (_loading) return;
        OnPaneEdited();
    }

    private void OnWakeBoxChanged(object sender, RoutedEventArgs e)
    {
        UpdateWakeWarningVisibility();
        if (_loading) return;
        OnPaneEdited();
    }

    private void UpdateModeVisibility()
    {
        var scheduled = ScheduledModeRadio.IsChecked == true;
        ManualHintText.Visibility = scheduled ? Visibility.Collapsed : Visibility.Visible;
        ScheduledPanel.Visibility = scheduled ? Visibility.Visible : Visibility.Collapsed;
        WakeRow.Visibility = scheduled ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateRepeatVisibility()
    {
        var showRepeat = ScheduledModeRadio.IsChecked == true
                         && Selected is { } item
                         && (QueueNames.IsSyncQueue(item.Def.Name) || item.Def.IsPeriodic);
        RepeatRow.Visibility = showRepeat ? Visibility.Visible : Visibility.Collapsed;
        PresetEveryHourButton.IsEnabled = showRepeat;
        PresetEveryHourButton.ToolTip = showRepeat
            ? null
            : Strings.GetOr("every-hour-disabled-tooltip", "Every hour repeat is only available for the Synchronization queue.");
        PeriodBox.IsEnabled = showRepeat && RepeatBox.IsChecked == true;
    }

    private void UpdateRetryCountVisibility()
    {
        var showCount = SelectedComboTag(RetryModeBox, "count") == "count";
        var vis = showCount ? Visibility.Visible : Visibility.Collapsed;
        RetryCountBox.Visibility = vis;
        RetryCountLabel.Visibility = vis;
    }

    private void UpdateAfterActionVisibility()
    {
        var action = SelectedComboTag(AfterActionBox, "none");
        AfterActionFileRow.Visibility = action == "open-file" ? Visibility.Visible : Visibility.Collapsed;
        ForceBox.Visibility = action == "shutdown" ? Visibility.Visible : Visibility.Collapsed;
        var powerCountdown = action is "sleep" or "hibernate" or "shutdown";
        CountdownNoteText.Visibility = powerCountdown ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateWakeWarningVisibility()
    {
        var warn = WakeBox.IsChecked == true && !IsWakeTimerSupported();
        WakeBlockedWarningText.Visibility = warn ? Visibility.Visible : Visibility.Collapsed;
    }

    private bool IsWakeTimerSupported()
    {
        if (_wakeTimerSupported is { } cached) return cached;
        try
        {
            using var probe = new WakeTimerService();
            _wakeTimerSupported = probe.Schedule(DateTime.Now.AddHours(1));
        }
        catch
        {
            _wakeTimerSupported = false;
        }
        return _wakeTimerSupported.Value;
    }

    private void RefreshAutoStartNotice()
    {
        if (ScheduledModeRadio.IsChecked != true || !TryParseTimeValue(StartTimeBox.Text, out var start))
        {
            AutoStartNotice.Visibility = Visibility.Collapsed;
            return;
        }

        var enabled = StartupRegistration.IsEnabled(_settings.AutoStartWithWindows)
                      || (ProfileRoot.TestModeEnabled && _settings.AutoStartWithWindows);
        if (enabled)
        {
            AutoStartNotice.Visibility = Visibility.Collapsed;
            return;
        }

        var startFormatted = FormatTimeValue(start);
        AutoStartNoticeText.Text = Strings.IsReady
            ? Strings.Format("autostart-notice-format", startFormatted)
            : $"Gannet isn't set to start with Windows, so {startFormatted} runs only while Gannet is open.";
        AutoStartNotice.Visibility = Visibility.Visible;
    }

    private void OnAutoStartLink(object sender, RoutedEventArgs e)
    {
        if (StartupRegistration.TrySetEnabled(true, out var error))
        {
            _settings.AutoStartWithWindows = true;
            try { _settings.Save(); } catch { }
            RefreshAutoStartNotice();
            return;
        }

        MessageBox.Show(
            this,
            Strings.IsReady
                ? Strings.Format("windows-startup-update-failed", error)
                : $"Windows startup could not be updated: {error}",
            Strings.GetOr("scheduler", "Scheduler"),
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
    }

    private void OnPreset(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string preset }) return;
        if (!TryReadPane(out var scratch)) return;

        ApplyPreset(scratch, preset);

        _loading = true;
        try
        {
            ScheduledModeRadio.IsChecked = true;
            ManualModeRadio.IsChecked = false;

            var days = (ScheduleDays)scratch.Days & ScheduleDays.EveryDay;
            foreach (var btn in _dayButtons)
            {
                var mask = (ScheduleDays)btn.Tag;
                btn.IsChecked = days.HasFlag(mask);
            }

            if (TryParseTimeValue(scratch.StartTime, out var st))
            {
                SetTimeComboText(StartTimeBox, FormatTimeValue(st));
            }

            if (TryParseTimeValue(scratch.StopTime, out var et))
            {
                StopAtToggle.IsChecked = true;
                SetTimeComboText(StopTimeBox, FormatTimeValue(et));
                StopTimeBox.IsEnabled = true;
            }
            else
            {
                StopAtToggle.IsChecked = false;
                SetTimeComboText(StopTimeBox, "");
                StopTimeBox.IsEnabled = false;
            }

            RepeatBox.IsChecked = scratch.IsPeriodic;
            PeriodBox.Text = Math.Max(1, scratch.PeriodMinutes).ToString(CultureInfo.InvariantCulture);
            _startTimeTouched = false;
            _stopTimeTouched = false;
        }
        finally
        {
            _loading = false;
        }

        OnPaneEdited();
    }

    private ScheduleDays GetSelectedDays()
    {
        var days = ScheduleDays.None;
        foreach (var btn in _dayButtons)
        {
            if (btn.IsChecked == true && btn.Tag is ScheduleDays mask)
            {
                days |= mask;
            }
        }
        return days;
    }

    internal bool TryReadPane(out QueueDefinition values)
    {
        var item = Selected;
        if (item is null)
        {
            values = new QueueDefinition();
            return false;
        }

        var def = item.Def;
        values = def.Clone();

        var isBuiltIn = QueueNames.IsMainQueue(def.Name) || QueueNames.IsSyncQueue(def.Name);
        if (!isBuiltIn)
        {
            values.Name = QueueNameBox.Text.Trim();
        }

        if (ScheduledModeRadio.IsChecked == true)
        {
            values.Days = (int)GetSelectedDays();
            values.StartTime = TryParseTimeValue(StartTimeBox.Text, out var st)
                ? st.ToString("HH:mm", CultureInfo.InvariantCulture)
                : "";
            values.StopTime = StopAtToggle.IsChecked == true && TryParseTimeValue(StopTimeBox.Text, out var et)
                ? et.ToString("HH:mm", CultureInfo.InvariantCulture)
                : "";
            values.IsPeriodic = RepeatRow.Visibility == Visibility.Visible && RepeatBox.IsChecked == true;
            if (int.TryParse(PeriodBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var period))
            {
                values.PeriodMinutes = period;
            }
        }
        else
        {
            values.StartTime = "";
            values.StopTime = "";
            values.IsPeriodic = false;
        }

        values.MissedPolicy = SelectedComboTag(MissedPolicyBox, "start");

        var retryMode = SelectedComboTag(RetryModeBox, "count");
        var retryCount = int.TryParse(RetryCountBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var rc) ? rc : 1;
        values.RetryLimit = RetryLimitFromMode(retryMode, retryCount);

        if (int.TryParse(RetryDelayBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var delay))
        {
            values.RetryDelaySeconds = Math.Max(1, delay);
        }

        values.AfterAction = SelectedComboTag(AfterActionBox, "none");
        values.AfterActionFile = AfterActionFileBox.Text.Trim();
        values.ForceClose = ForceBox.IsChecked == true;
        values.WakeToStart = WakeBox.IsChecked == true;
        values.KeepAwakeWhileRunning = KeepAwakeBox.IsChecked == true;
        values.DontRunOnMetered = MeteredBox.IsChecked == true;
        values.SchedulePaused = def.SchedulePaused;

        return true;
    }

    private Dictionary<string, string> CollectValidationErrors()
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Selected is not { } item) return errors;

        var def = item.Def;
        var isBuiltIn = QueueNames.IsMainQueue(def.Name) || QueueNames.IsSyncQueue(def.Name);
        if (!isBuiltIn)
        {
            var rawName = QueueNameBox.Text.Trim();
            if (rawName.Length == 0)
            {
                errors["name"] = Strings.GetOr("validation-queue-name-empty", "Enter a queue name.");
            }
            else
            {
                var normalized = QueueNames.NormalizeKey(rawName);
                var duplicate = QueueNames.IsMainQueue(normalized)
                                || QueueNames.IsSyncQueue(normalized)
                                || _working.Any(q => !ReferenceEquals(q, def)
                                                     && string.Equals(QueueNames.NormalizeKey(q.Name), normalized, StringComparison.Ordinal));
                if (duplicate)
                {
                    errors["name"] = Strings.GetOr("validation-queue-name-duplicate", "A queue with that name already exists.");
                }
            }
        }

        if (ScheduledModeRadio.IsChecked == true)
        {
            var days = GetSelectedDays();
            var startParsed = TryParseTimeValue(StartTimeBox.Text, out var start);
            if (!startParsed)
            {
                errors["start"] = Strings.GetOr("validation-time-format", "Enter a valid time (for example 22:00).");
            }

            TimeOnly? stop = null;
            var stopParsed = false;
            if (StopAtToggle.IsChecked == true)
            {
                stopParsed = TryParseTimeValue(StopTimeBox.Text, out var parsedStop);
                if (!stopParsed)
                {
                    errors["stop"] = Strings.GetOr("validation-time-format", "Enter a valid time (for example 22:00).");
                }
                else
                {
                    stop = parsedStop;
                }
            }

            int? intervalMinutes = null;
            if (RepeatRow.Visibility == Visibility.Visible && RepeatBox.IsChecked == true)
            {
                if (!int.TryParse(PeriodBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var period))
                {
                    errors["period"] = Strings.GetOr("validation-interval-minimum", "Repeat interval must be at least 1 minute.");
                }
                else if (period > 1440)
                {
                    errors["period"] = Strings.GetOr("validation-period-range", "Repeat interval must be between 1 and 1440 minutes.");
                }
                else
                {
                    intervalMinutes = period;
                }
            }

            var calcErrors = QueueWindowCalculator.Validate(
                days,
                startParsed ? start : default,
                startParsed && stopParsed ? stop : null,
                intervalMinutes);

            foreach (var msg in calcErrors)
            {
                switch (msg)
                {
                    case "Pick at least one day.":
                        errors.TryAdd("days", Strings.GetOr("validation-no-days", msg));
                        break;
                    case "Stop time must differ from start time.":
                        errors.TryAdd("stop", Strings.GetOr("validation-stop-differ", msg));
                        break;
                    case "Repeat interval must be at least 1 minute.":
                        errors.TryAdd("period", Strings.GetOr("validation-interval-minimum", msg));
                        break;
                    default:
                        errors.TryAdd("start", msg);
                        break;
                }
            }
        }

        if (SelectedComboTag(RetryModeBox, "count") == "count")
        {
            if (!int.TryParse(RetryCountBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
                || count < 1 || count > 10)
            {
                errors["retry"] = Strings.GetOr("validation-retry-count-range", "Retry count must be between 1 and 10.");
            }
        }

        if (!int.TryParse(RetryDelayBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var delay)
            || delay < 1 || delay > 3600)
        {
            var delayMsg = Strings.GetOr("validation-retry-delay", "Wait time must be between 1 and 3600 seconds.");
            errors["retry"] = errors.TryGetValue("retry", out var existing)
                ? existing + " " + delayMsg
                : delayMsg;
        }

        return errors;
    }

    private bool RefreshValidation()
    {
        var errors = CollectValidationErrors();

        _firstInvalidControl = null;
        if (errors.ContainsKey("name")) _firstInvalidControl ??= QueueNameBox;
        if (errors.ContainsKey("days")) _firstInvalidControl ??= _dayButtons.FirstOrDefault();
        if (errors.ContainsKey("start")) _firstInvalidControl ??= StartTimeBox;
        if (errors.ContainsKey("stop")) _firstInvalidControl ??= StopTimeBox;
        if (errors.ContainsKey("period")) _firstInvalidControl ??= PeriodBox;
        if (errors.ContainsKey("retry"))
        {
            var countInvalid = SelectedComboTag(RetryModeBox, "count") == "count"
                               && (!int.TryParse(RetryCountBox.Text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count)
                                   || count < 1 || count > 10);
            _firstInvalidControl ??= countInvalid ? RetryCountBox : RetryDelayBox;
        }

        SetErrorText(QueueNameErrorText, errors.GetValueOrDefault("name"));
        SetErrorText(DaysErrorText, errors.GetValueOrDefault("days"));
        var showStartError = _startTimeTouched || _saveAttempted;
        SetErrorText(StartErrorText, showStartError ? errors.GetValueOrDefault("start") : null);
        var showStopError = _stopTimeTouched
                            || _saveAttempted
                            || (_startTimeTouched && TryParseTimeValue(StopTimeBox.Text, out _));
        SetErrorText(StopErrorText, showStopError ? errors.GetValueOrDefault("stop") : null);
        SetErrorText(PeriodErrorText, errors.GetValueOrDefault("period"));
        SetErrorText(RetryErrorText, errors.GetValueOrDefault("retry"));

        var valid = errors.Count == 0;
        SaveButton.IsEnabled = HasUnsavedChanges() && valid;
        SaveButton.ToolTip = valid ? null : errors.Values.First();
        return valid;
    }

    private static void SetErrorText(TextBlock block, string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            block.Text = "";
            block.Visibility = Visibility.Collapsed;
        }
        else
        {
            block.Text = message;
            block.Visibility = Visibility.Visible;
        }
    }

    private void RefreshPreview()
    {
        if (ManualModeRadio.IsChecked == true || Selected is not { } item)
        {
            EndsNextDayText.Visibility = Visibility.Collapsed;
            NextRunPreviewText.Text = "";
            NextRunPreviewText.Visibility = Visibility.Collapsed;
            OverlapWarningText.Text = "";
            OverlapWarningText.Visibility = Visibility.Collapsed;
            return;
        }

        var hasStart = TryParseTimeValue(StartTimeBox.Text, out var start);
        TimeOnly? stop = StopAtToggle.IsChecked == true && TryParseTimeValue(StopTimeBox.Text, out var stopValue)
            ? stopValue
            : null;

        EndsNextDayText.Visibility = hasStart && stop.HasValue && stop.Value <= start
            ? Visibility.Visible
            : Visibility.Collapsed;

        var days = GetSelectedDays();
        if (!hasStart || days == ScheduleDays.None || (stop.HasValue && stop.Value == start))
        {
            NextRunPreviewText.Text = "";
            NextRunPreviewText.Visibility = Visibility.Collapsed;
            OverlapWarningText.Text = "";
            OverlapWarningText.Visibility = Visibility.Collapsed;
            return;
        }

        var tz = TimeZoneInfo.Local;
        var nowUtc = DateTimeOffset.UtcNow;
        var preview = QueueWindowCalculator.GetNextRun(days, start, stop, nowUtc, tz);

        if (preview.IsCurrentlyInsideWindow)
        {
            var stopLocal = TimeZoneInfo.ConvertTime(preview.NextStopUtc ?? nowUtc.AddHours(1), tz);
            var nowLocal = TimeZoneInfo.ConvertTime(nowUtc, tz);
            var stopFormatted = stopLocal.Date == nowLocal.Date
                ? stopLocal.ToString("t", CultureInfo.CurrentCulture)
                : stopLocal.ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture);
            NextRunPreviewText.Text = Strings.IsReady
                ? Strings.Format("running-now-until-format", stopFormatted)
                : $"Running now \u00b7 until {stopFormatted}";
            NextRunPreviewText.Visibility = Visibility.Visible;
        }
        else if (preview.NextStartUtc is { } nextStartUtc)
        {
            var startLocal = TimeZoneInfo.ConvertTime(nextStartUtc, tz);
            var range = startLocal.ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture);
            if (stop.HasValue && preview.NextStopUtc is { } nextStopUtc)
            {
                var stopLocal = TimeZoneInfo.ConvertTime(nextStopUtc, tz);
                range += " \u2192 " + stopLocal.ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture);
            }
            var relative = FormatRelativeTime(nextStartUtc - nowUtc);
            NextRunPreviewText.Text = $"{Strings.GetOr("next-run-label", "Next run")}: {range} \u00b7 {relative}";
            NextRunPreviewText.Visibility = Visibility.Visible;
        }
        else
        {
            NextRunPreviewText.Text = "";
            NextRunPreviewText.Visibility = Visibility.Collapsed;
        }

        // Overlap check across 14-day windows
        var selectedName = QueueNames.IsMainQueue(item.Def.Name) || QueueNames.IsSyncQueue(item.Def.Name)
            ? item.DisplayName
            : (string.IsNullOrWhiteSpace(QueueNameBox.Text) ? item.DisplayName : QueueNameBox.Text.Trim());

        var rangeEnd = nowUtc.AddDays(14);
        var sets = new List<(string Name, IReadOnlyList<QueueWindowOccurrence> Windows)>
        {
            (selectedName, QueueWindowCalculator.GetWindows(days, start, stop, nowUtc, rangeEnd, tz))
        };

        foreach (var other in _working)
        {
            if (ReferenceEquals(other, item.Def)) continue;
            if (!TryParseTimeValue(other.StartTime, out var oStart)) continue;
            TimeOnly? oStop = TryParseTimeValue(other.StopTime, out var oStopVal) && oStopVal != oStart ? oStopVal : null;
            var oDays = (ScheduleDays)other.Days & ScheduleDays.EveryDay;
            var oName = MainWindow.QueueDisplayName(other.Name);
            if (string.Equals(oName, selectedName, StringComparison.Ordinal)) continue;
            sets.Add((oName, QueueWindowCalculator.GetWindows(oDays, oStart, oStop, nowUtc, rangeEnd, tz)));
        }

        var overlaps = QueueWindowCalculator.FindOverlaps(sets);
        var match = overlaps.FirstOrDefault(o =>
            string.Equals(o.FirstName, selectedName, StringComparison.Ordinal)
            || string.Equals(o.SecondName, selectedName, StringComparison.Ordinal));

        if (match is not null)
        {
            var otherName = string.Equals(match.FirstName, selectedName, StringComparison.Ordinal)
                ? match.SecondName
                : match.FirstName;
            var ovStart = TimeZoneInfo.ConvertTime(match.OverlapStartUtc, tz).ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture);
            var ovEnd = TimeZoneInfo.ConvertTime(match.OverlapEndUtc, tz).ToString("ddd d MMM, HH:mm", CultureInfo.CurrentCulture);
            OverlapWarningText.Text = Strings.IsReady
                ? Strings.Format("overlaps-warning-format", otherName, $"{ovStart} \u2192 {ovEnd}")
                : $"Overlaps with {otherName} ({ovStart} \u2192 {ovEnd})";
            OverlapWarningText.Visibility = Visibility.Visible;
        }
        else
        {
            OverlapWarningText.Text = "";
            OverlapWarningText.Visibility = Visibility.Collapsed;
        }
    }

    private static string FormatRelativeTime(TimeSpan delta)
    {
        if (delta < TimeSpan.FromMinutes(1))
            return Strings.GetOr("relative-now", "now");
        if (delta < TimeSpan.FromMinutes(60))
        {
            var mins = Math.Max(1, (int)Math.Floor(delta.TotalMinutes));
            return Strings.IsReady ? Strings.Format("relative-in-minutes", mins) : $"in {mins} min";
        }
        if (delta < TimeSpan.FromHours(48))
        {
            var hours = Math.Max(1, (int)Math.Floor(delta.TotalHours));
            return Strings.IsReady ? Strings.Format("relative-in-hours", hours) : $"in {hours} hr";
        }
        var days = Math.Max(2, (int)Math.Floor(delta.TotalDays));
        return Strings.IsReady ? Strings.Format("relative-in-days", days) : $"in {days} days";
    }

    private void RefreshQueueItems()
    {
        var customIndex = 0;
        var runningBg = ThemeManager.GetBrush("GlassPrimaryBrush");
        var pausedBg = ThemeManager.GetBrush("AmberBrush");
        var scheduledBg = ThemeManager.GetBrush("Surface2Brush");
        var primaryFg = ThemeManager.GetBrush("TextPrimaryBrush");
        var secondaryFg = ThemeManager.GetBrush("TextSecondaryBrush");

        foreach (var item in _items)
        {
            var def = item.Def;
            var idx = string.IsNullOrWhiteSpace(def.Name) ? customIndex : customIndex++;
            var accent = QueueColors.AccentFor(def.Name, idx);
            var dotBrush = QueueColors.Brush(accent, 0xFF);
            var detail = BuildDetailText(def);

            string chipText;
            Brush chipBg;
            Brush chipFg;
            if (_isRunning(def.Name))
            {
                chipText = Strings.GetOr("chip-running", "Running");
                chipBg = runningBg;
                chipFg = primaryFg;
            }
            else if (def.SchedulePaused)
            {
                chipText = Strings.GetOr("chip-paused", "Paused");
                chipBg = pausedBg;
                chipFg = primaryFg;
            }
            else if (TryParseTimeValue(def.StartTime, out _))
            {
                chipText = Strings.GetOr("chip-scheduled", "Scheduled");
                chipBg = scheduledBg;
                chipFg = primaryFg;
            }
            else
            {
                chipText = "";
                chipBg = Brushes.Transparent;
                chipFg = secondaryFg;
            }

            item.Update(dotBrush, detail, chipText, chipBg, chipFg);
        }
    }

    private string BuildDetailText(QueueDefinition def)
    {
        if (!TryParseTimeValue(def.StartTime, out var start))
        {
            return Strings.GetOr("manual", "Manual");
        }

        var normalizedKey = QueueNames.NormalizeKey(def.Name);
        var waitingCount = _manager.Rows.Count(r =>
            string.Equals(QueueNames.NormalizeKey(r.Queue), normalizedKey, StringComparison.Ordinal)
            && r.State is DownloadState.Queued or DownloadState.Paused or DownloadState.Running or DownloadState.Probing);
        var waitingText = Strings.IsReady
            ? Strings.Format("waiting-count-format", waitingCount)
            : $"{waitingCount} waiting";

        var daysPart = FormatDaysPart((ScheduleDays)def.Days & ScheduleDays.EveryDay);
        var startStr = FormatTimeValue(start);
        var stopStr = !string.IsNullOrWhiteSpace(def.StopTime) && TryParseTimeValue(def.StopTime, out var stop)
            ? FormatTimeValue(stop)
            : "\u221E";

        var summary = $"{daysPart} {startStr} \u2192 {stopStr} \u00b7 {waitingText}";
        if (def.IsPeriodic)
        {
            var repeatPrefix = $"{Strings.GetOr("repeat-every", "Repeat every")} {Math.Max(1, def.PeriodMinutes)} min";
            return $"{repeatPrefix} \u00b7 {summary}";
        }
        return summary;
    }

    private static string FormatDaysPart(ScheduleDays days)
    {
        if (days == ScheduleDays.EveryDay) return Strings.GetOr("every-day", "Every day");
        if (days == ScheduleDays.Weekdays) return Strings.GetOr("weekdays", "Weekdays");
        if (days == ScheduleDays.Weekends) return Strings.GetOr("weekends", "Weekends");

        var count = 0;
        DayOfWeek? singleDay = null;
        foreach (var (dow, mask) in OrderedDays)
        {
            if (days.HasFlag(mask))
            {
                count++;
                singleDay = dow;
            }
        }

        if (count == 1 && singleDay.HasValue)
        {
            return CultureInfo.CurrentCulture.DateTimeFormat.GetAbbreviatedDayName(singleDay.Value);
        }

        return Strings.IsReady
            ? Strings.Format("days-count-format", count)
            : $"{count} days";
    }

    private void RefreshRuntimeButtons()
    {
        if (Selected is not { } item)
        {
            HeaderChipBorder.Visibility = Visibility.Collapsed;
            StartStopButton.IsEnabled = false;
            PauseScheduleButton.IsEnabled = false;
            PauseScheduleButton.Visibility = Visibility.Collapsed;
            QueueNameBox.ToolTip = null;
            return;
        }

        QueueNameBox.ToolTip = string.IsNullOrWhiteSpace(QueueNameBox.Text) ? item.DisplayName : QueueNameBox.Text;

        var running = _isRunning(item.Def.Name);
        var isManualState = !TryParseTimeValue(item.Def.StartTime, out _) && !item.Def.SchedulePaused && !running;
        HeaderChipBorder.Visibility = isManualState || string.IsNullOrEmpty(item.ChipText)
            ? Visibility.Collapsed
            : Visibility.Visible;
        StartStopButton.IsEnabled = true;
        PauseScheduleButton.IsEnabled = true;
        PauseScheduleButton.Visibility = ManualModeRadio.IsChecked == true ? Visibility.Collapsed : Visibility.Visible;

        StartStopButton.Content = running
            ? Strings.GetOr("stop", "Stop")
            : Strings.GetOr("start-now", "Start now");
        var styleKey = running ? "DialogSecondaryButtonStyle" : "DialogPrimaryButtonStyle";
        if (TryFindResource(styleKey) is Style btnStyle)
        {
            StartStopButton.Style = btnStyle;
        }
        StartStopButton.Height = 32;

        PauseScheduleButton.Content = item.Def.SchedulePaused
            ? Strings.GetOr("resume-schedule", "Resume schedule")
            : Strings.GetOr("pause-schedule", "Pause schedule");

        HeaderChipText.Text = item.ChipText;
        HeaderChipBorder.Background = item.ChipBackground;
        HeaderChipText.Foreground = item.ChipForeground;
    }

    private bool ApplyPaneToWorking()
    {
        if (!RefreshValidation())
        {
            _saveAttempted = true;
            RefreshValidation();
            _firstInvalidControl?.Focus();
            return false;
        }
        if (Selected is not { } item) return true;
        if (!TryReadPane(out var values)) return false;

        var def = item.Def;
        var isBuiltIn = QueueNames.IsMainQueue(def.Name) || QueueNames.IsSyncQueue(def.Name);

        def.Days = values.Days;
        def.StartTime = values.StartTime;
        def.StopTime = values.StopTime;
        def.IsPeriodic = values.IsPeriodic;
        def.PeriodMinutes = values.PeriodMinutes;
        def.MissedPolicy = values.MissedPolicy;
        def.RetryLimit = values.RetryLimit;
        def.RetryDelaySeconds = values.RetryDelaySeconds;
        def.AfterAction = values.AfterAction;
        def.AfterActionFile = values.AfterActionFile;
        def.ForceClose = values.ForceClose;
        def.WakeToStart = values.WakeToStart;
        def.KeepAwakeWhileRunning = values.KeepAwakeWhileRunning;
        def.DontRunOnMetered = values.DontRunOnMetered;

        if (!isBuiltIn)
        {
            var newKey = QueueNames.NormalizeKey(values.Name);
            var originalKey = _originalNames.TryGetValue(def, out var orig)
                ? orig
                : QueueNames.NormalizeKey(def.Name);

            if (!string.Equals(newKey, originalKey, StringComparison.Ordinal))
            {
                var rows = _manager.Rows
                    .Where(r => string.Equals(QueueNames.NormalizeKey(r.Queue), originalKey, StringComparison.Ordinal))
                    .ToList();
                if (rows.Count > 0)
                {
                    _manager.SetQueue(rows, newKey);
                }
                _originalNames[def] = newKey;
            }
            def.Name = newKey;

            if (!string.Equals(QueueNameBox.Text, newKey, StringComparison.Ordinal))
            {
                _loading = true;
                try
                {
                    QueueNameBox.Text = newKey;
                    QueueNameBox.ToolTip = newKey;
                }
                finally { _loading = false; }
            }
        }

        _saveAttempted = false;
        _startTimeTouched = false;
        _stopTimeTouched = false;
        RefreshQueueItems();
        RefreshFiles();
        RefreshRuntimeButtons();
        RefreshValidation();
        return true;
    }

    private static string SelectedComboTag(ComboBox box, string fallback)
        => box.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : fallback;

    private static void SelectComboByTag(ComboBox box, string value, string fallback)
    {
        foreach (var item in box.Items)
        {
            if (item is ComboBoxItem { Tag: string tag } && string.Equals(tag, value, StringComparison.Ordinal))
            {
                box.SelectedItem = item;
                return;
            }
        }
        foreach (var item in box.Items)
        {
            if (item is ComboBoxItem { Tag: string tag } && string.Equals(tag, fallback, StringComparison.Ordinal))
            {
                box.SelectedItem = item;
                return;
            }
        }
        if (box.Items.Count > 0) box.SelectedIndex = 0;
    }

    private bool AreFilesControlsReady() =>
        FilesList is not null
        && FilesSearchBox is not null
        && FilesWaitingChip is not null
        && FilesActiveChip is not null
        && FilesFailedChip is not null
        && FilesCompletedChip is not null
        && ShowCompletedToggle is not null
        && ClearCompletedButton is not null
        && FilesEmptyPanel is not null
        && FilesEmptyText is not null
        && OpenMainListButton is not null
        && FilesNoMatchText is not null
        && MoveUpButton is not null
        && MoveDownButton is not null
        && MoveTopButton is not null
        && MoveBottomButton is not null
        && RemoveFromQueueButton is not null;

    private List<DownloadRow> GetQueueRows(QueueListItem item)
    {
        var normalizedKey = QueueNames.NormalizeKey(item.Def.Name);
        return _manager.Rows
            .Where(r => string.Equals(QueueNames.NormalizeKey(r.Queue), normalizedKey, StringComparison.Ordinal))
            .ToList();
    }

    private static string FormatFilterChip(string locKey, string fallback, int count)
    {
        var label = Strings.GetOr(locKey, fallback);
        return Strings.IsReady
            ? Strings.Format("filter-chip-format", label, count)
            : $"{label} ({count})";
    }

    private void RefreshFiles()
    {
        if (!AreFilesControlsReady()) return;

        var item = Selected;
        if (item is null)
        {
            while (_fileVms.Count > 0)
            {
                _fileVms[^1].Detach();
                _fileVms.RemoveAt(_fileVms.Count - 1);
            }
            FilesWaitingChip.Content = FormatFilterChip("filter-waiting", "Waiting", 0);
            FilesActiveChip.Content = FormatFilterChip("active", "Active", 0);
            FilesFailedChip.Content = FormatFilterChip("failed", "Failed", 0);
            FilesCompletedChip.Content = FormatFilterChip("completed", "Completed", 0);
            ShowCompletedToggle.IsEnabled = false;
            ClearCompletedButton.IsEnabled = false;
            FilesEmptyPanel.Visibility = Visibility.Collapsed;
            FilesEmptyText.Visibility = Visibility.Collapsed;
            OpenMainListButton.Visibility = Visibility.Collapsed;
            FilesNoMatchText.Visibility = Visibility.Collapsed;
            UpdateFilesToolbarState();
            FilesTab.Content = Strings.IsReady ? Strings.Format("files-tab-format", 0) : "Files (0)";
            FooterCountsText.Text = Strings.IsReady
                ? Strings.Format("queue-counts-format", 0, 0, 0)
                : "0 waiting \u00b7 0 completed \u00b7 0 running";
            return;
        }

        var queueRows = GetQueueRows(item);

        var waitingCount = 0;
        var activeCount = 0;
        var failedCount = 0;
        var completedCount = 0;
        foreach (var row in queueRows)
        {
            switch (FileCategory(row.State))
            {
                case "active": activeCount++; break;
                case "failed": failedCount++; break;
                case "completed": completedCount++; break;
                default: waitingCount++; break;
            }
        }

        FilesWaitingChip.Content = FormatFilterChip("filter-waiting", "Waiting", waitingCount);
        FilesActiveChip.Content = FormatFilterChip("active", "Active", activeCount);
        FilesFailedChip.Content = FormatFilterChip("failed", "Failed", failedCount);
        FilesCompletedChip.Content = FormatFilterChip("completed", "Completed", completedCount);

        ShowCompletedToggle.IsEnabled = completedCount > 0;
        ClearCompletedButton.IsEnabled = completedCount > 0;

        var showWaiting = FilesWaitingChip.IsChecked == true;
        var showActive = FilesActiveChip.IsChecked == true;
        var showFailed = FilesFailedChip.IsChecked == true;
        var showCompleted = ShowCompletedToggle.IsChecked == true && FilesCompletedChip.IsChecked == true;
        var query = FilesSearchBox.Text?.Trim() ?? "";

        var filtered = new List<DownloadRow>();
        foreach (var row in queueRows)
        {
            var cat = FileCategory(row.State);
            var catEnabled = cat switch
            {
                "active" => showActive,
                "failed" => showFailed,
                "completed" => showCompleted,
                _ => showWaiting
            };
            if (!catEnabled) continue;
            if (query.Length > 0 && !row.FileNameText.Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
            filtered.Add(row);
        }

        var selectedRows = FilesList.SelectedItems.OfType<FileRowVm>().Select(vm => vm.Row).ToHashSet();
        var filteredSet = filtered.ToHashSet();
        var listChanged = false;

        for (var i = _fileVms.Count - 1; i >= 0; i--)
        {
            if (!filteredSet.Contains(_fileVms[i].Row))
            {
                _fileVms[i].Detach();
                _fileVms.RemoveAt(i);
                listChanged = true;
            }
        }

        for (var i = 0; i < filtered.Count; i++)
        {
            var row = filtered[i];
            var existing = -1;
            for (var j = 0; j < _fileVms.Count; j++)
            {
                if (ReferenceEquals(_fileVms[j].Row, row))
                {
                    existing = j;
                    break;
                }
            }
            if (existing < 0)
            {
                _fileVms.Insert(i, new FileRowVm(row, i + 1));
                listChanged = true;
            }
            else if (existing != i)
            {
                _fileVms.Move(existing, i);
                _fileVms[i].Number = i + 1;
                listChanged = true;
            }
            else
            {
                _fileVms[i].Number = i + 1;
            }
        }

        if (listChanged && selectedRows.Count > 0)
        {
            RestoreFilesSelection(selectedRows);
        }

        if (queueRows.Count == 0)
        {
            FilesEmptyPanel.Visibility = Visibility.Visible;
            FilesEmptyText.Visibility = Visibility.Visible;
            OpenMainListButton.Visibility = Visibility.Visible;
            FilesNoMatchText.Visibility = Visibility.Collapsed;
        }
        else if (filtered.Count == 0)
        {
            FilesEmptyPanel.Visibility = Visibility.Visible;
            FilesEmptyText.Visibility = Visibility.Collapsed;
            OpenMainListButton.Visibility = Visibility.Collapsed;
            FilesNoMatchText.Visibility = Visibility.Visible;
        }
        else
        {
            FilesEmptyPanel.Visibility = Visibility.Collapsed;
            FilesEmptyText.Visibility = Visibility.Collapsed;
            OpenMainListButton.Visibility = Visibility.Collapsed;
            FilesNoMatchText.Visibility = Visibility.Collapsed;
        }

        UpdateFilesToolbarState();

        FilesTab.Content = Strings.IsReady
            ? Strings.Format("files-tab-format", queueRows.Count)
            : $"Files ({queueRows.Count})";

        FooterCountsText.Text = Strings.IsReady
            ? Strings.Format("queue-counts-format", waitingCount, completedCount, activeCount)
            : $"{waitingCount} waiting \u00b7 {completedCount} completed \u00b7 {activeCount} running";
    }

    private void RestoreFilesSelection(HashSet<DownloadRow> wantedRows)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (FilesList is null) return;
            _suppressFilesSelectionChanged = true;
            try
            {
                FilesList.SelectedItems.Clear();
                foreach (var vm in _fileVms)
                {
                    if (wantedRows.Contains(vm.Row))
                    {
                        FilesList.SelectedItems.Add(vm);
                    }
                }
            }
            finally
            {
                _suppressFilesSelectionChanged = false;
            }
            UpdateFilesToolbarState();
        });
    }

    private void UpdateFilesToolbarState()
    {
        if (!AreFilesControlsReady()) return;

        var item = Selected;
        if (item is null || FilesList.SelectedItems.Count == 0)
        {
            MoveUpButton.IsEnabled = false;
            MoveDownButton.IsEnabled = false;
            MoveTopButton.IsEnabled = false;
            MoveBottomButton.IsEnabled = false;
            RemoveFromQueueButton.IsEnabled = false;
            return;
        }

        var queueRows = GetQueueRows(item);
        var selectedSet = FilesList.SelectedItems.OfType<FileRowVm>().Select(vm => vm.Row).ToHashSet();
        var selectedIndices = new List<int>();
        for (var i = 0; i < queueRows.Count; i++)
        {
            if (selectedSet.Contains(queueRows[i])) selectedIndices.Add(i);
        }

        if (selectedIndices.Count == 0)
        {
            MoveUpButton.IsEnabled = false;
            MoveDownButton.IsEnabled = false;
            MoveTopButton.IsEnabled = false;
            MoveBottomButton.IsEnabled = false;
            RemoveFromQueueButton.IsEnabled = false;
            return;
        }

        RemoveFromQueueButton.IsEnabled = true;
        MoveUpButton.IsEnabled = selectedIndices[0] > 0;
        MoveDownButton.IsEnabled = selectedIndices[^1] < queueRows.Count - 1;
        MoveTopButton.IsEnabled = selectedIndices[^1] > selectedIndices.Count - 1;
        MoveBottomButton.IsEnabled = selectedIndices[0] < queueRows.Count - selectedIndices.Count;
    }

    private void OnFilesSearchChanged(object sender, TextChangedEventArgs e) => RefreshFiles();

    private void OnFilesFilterChanged(object sender, RoutedEventArgs e) => RefreshFiles();

    private void OnFilesSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressFilesSelectionChanged) return;
        UpdateFilesToolbarState();
    }

    private void OnStartStop(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var name = item.Def.Name;
        if (_isRunning(name))
        {
            _stopNow(name, true);
            StatusLine.Text = Strings.IsReady
                ? Strings.Format("scheduler-queue-stopped", item.DisplayName)
                : "Queue stopped: " + item.DisplayName;
        }
        else
        {
            if (!ApplyPaneToWorking()) return;
            var workingName = item.Def.Name;
            _startNow(workingName);
            StatusLine.Text = Strings.IsReady
                ? Strings.Format("scheduler-queue-started", item.DisplayName)
                : "Queue started: " + item.DisplayName;
        }
        RefreshFiles();
        RefreshQueueItems();
        RefreshRuntimeButtons();
    }

    private void OnPauseSchedule(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var nextPaused = !item.Def.SchedulePaused;
        _setPaused?.Invoke(item.Def.Name, nextPaused);
        item.Def.SchedulePaused = nextPaused;
        RefreshQueueItems();
        RefreshRuntimeButtons();
    }

    private void OnQueueOverflowClick(object sender, RoutedEventArgs e)
    {
        if (QueueOverflowButton.ContextMenu is not { } menu) return;
        menu.PlacementTarget = QueueOverflowButton;
        menu.Placement = PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void OnRenameQueue(object sender, RoutedEventArgs e)
    {
        if (!QueueNameBox.IsEnabled) return;
        QueueNameBox.Focus();
        QueueNameBox.SelectAll();
    }

    private bool ConfirmBeforeProgrammaticSwitch()
    {
        if (!PaneDiffersFromWorking()) return true;
        var choice = PromptUnsaved();
        if (choice == UnsavedChoice.Cancel) return false;
        if (choice == UnsavedChoice.Save && !ApplyPaneToWorking()) return false;
        return true;
    }

    private void OnNewQueue(object sender, RoutedEventArgs e)
    {
        if (!ConfirmBeforeProgrammaticSwitch()) return;
        var dialog = new QueueNameDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.QueueName.Trim();
        if (name.Length == 0) return;
        var key = QueueNames.NormalizeKey(name);
        if (_working.Any(q => string.Equals(QueueNames.NormalizeKey(q.Name), key, StringComparison.Ordinal))
            || QueueNames.IsMainQueue(key)
            || QueueNames.IsSyncQueue(key))
        {
            MessageBox.Show(this, Strings.Get("scheduler-queue-name-exists"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var def = new QueueDefinition { Name = key };
        AddItem(def);
    }

    private void OnDuplicateQueue(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        if (!ConfirmBeforeProgrammaticSwitch()) return;
        var copy = item.Def.Clone();
        copy.Name = UniqueName(item.DisplayName + " copy");
        copy.LastStartDay = "";
        copy.SchedulePaused = false;
        AddItem(copy);
    }

    private void AddItem(QueueDefinition def)
    {
        _working.Add(def);
        _originalNames[def] = QueueNames.NormalizeKey(def.Name);
        var item = new QueueListItem(def);
        _items.Add(item);

        _suppressSwitchGuard = true;
        try
        {
            QueueList.SelectedItem = item;
            QueueList.ScrollIntoView(item);
        }
        finally
        {
            _suppressSwitchGuard = false;
        }

        LoadSelected();
        StatusLine.Text = Strings.IsReady
            ? Strings.Format("scheduler-new-queue", item.DisplayName)
            : "New queue: " + item.DisplayName;
    }

    private string UniqueName(string baseName)
    {
        var candidate = baseName;
        var n = 2;
        while (_working.Any(q => string.Equals(QueueNames.NormalizeKey(q.Name), QueueNames.NormalizeKey(candidate), StringComparison.Ordinal))
               || QueueNames.IsMainQueue(candidate)
               || QueueNames.IsSyncQueue(candidate))
        {
            candidate = $"{baseName} ({n++})";
        }
        return candidate;
    }

    private void OnDeleteQueue(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        if (QueueNames.IsSyncQueue(item.Def.Name))
        {
            StatusLine.Text = Strings.GetOr("delete-builtin-queue-tooltip", "Built-in queues can't be deleted.");
            return;
        }
        if (QueueNames.IsMainQueue(item.Def.Name))
        {
            MessageBox.Show(this, Strings.Get("scheduler-main-queue-cannot-delete"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var normalizedKey = QueueNames.NormalizeKey(item.Def.Name);
        var rows = _manager.Rows
            .Where(r => string.Equals(QueueNames.NormalizeKey(r.Queue), normalizedKey, StringComparison.Ordinal))
            .ToList();
        if (rows.Count > 0 && MessageBox.Show(this,
                Strings.Format("scheduler-delete-queue-confirm", rows.Count, item.DisplayName),
                Strings.Get("scheduler"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _stopNow(item.Def.Name, true);
        if (rows.Count > 0) _manager.SetQueue(rows, QueueNames.MainQueueKey);
        _working.Remove(item.Def);
        _originalNames.Remove(item.Def);
        _items.Remove(item);

        _suppressSwitchGuard = true;
        try
        {
            QueueList.SelectedItem = _items.FirstOrDefault();
        }
        finally
        {
            _suppressSwitchGuard = false;
        }

        LoadSelected();
    }

    private void OnBrowseAfterActionFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = Strings.GetOr("scheduler-select-after-action-file", "Select file to open after the queue finishes"),
            Filter = Strings.GetOr("all-files-filter", "All files (*.*)|*.*")
        };
        if (dialog.ShowDialog(this) == true) AfterActionFileBox.Text = dialog.FileName;
    }

    private List<DownloadRow> SelectedRowsInOrder(List<DownloadRow> queueRows)
    {
        var selectedSet = FilesList.SelectedItems.OfType<FileRowVm>().Select(vm => vm.Row).ToHashSet();
        return queueRows.Where(selectedSet.Contains).ToList();
    }

    private void ReorderQueueRows(List<DownloadRow> currentQueueRows, List<DownloadRow> newOrder)
    {
        if (currentQueueRows.Count != newOrder.Count) return;
        var positions = currentQueueRows
            .Select(r => _manager.Rows.IndexOf(r))
            .Where(i => i >= 0)
            .OrderBy(i => i)
            .ToList();
        if (positions.Count != newOrder.Count) return;

        for (var i = 0; i < newOrder.Count; i++)
        {
            var targetPos = positions[i];
            var currentPos = _manager.Rows.IndexOf(newOrder[i]);
            if (currentPos > targetPos)
            {
                _manager.Rows.Move(currentPos, targetPos);
                if (currentPos > targetPos + 1)
                {
                    _manager.Rows.Move(targetPos + 1, currentPos);
                }
            }
        }
    }

    private void OnMoveFilesUp(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var queueRows = GetQueueRows(item);
        var selected = SelectedRowsInOrder(queueRows);
        if (selected.Count == 0) return;

        var selectedSet = selected.ToHashSet();
        if (selectedSet.Contains(queueRows[0])) return;

        var order = new List<DownloadRow>(queueRows);
        for (var i = 1; i < order.Count; i++)
        {
            if (selectedSet.Contains(order[i]) && !selectedSet.Contains(order[i - 1]))
            {
                (order[i - 1], order[i]) = (order[i], order[i - 1]);
            }
        }
        ApplyFileReorder(queueRows, order, selectedSet);
    }

    private void OnMoveFilesDown(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var queueRows = GetQueueRows(item);
        var selected = SelectedRowsInOrder(queueRows);
        if (selected.Count == 0) return;

        var selectedSet = selected.ToHashSet();
        if (selectedSet.Contains(queueRows[^1])) return;

        var order = new List<DownloadRow>(queueRows);
        for (var i = order.Count - 2; i >= 0; i--)
        {
            if (selectedSet.Contains(order[i]) && !selectedSet.Contains(order[i + 1]))
            {
                (order[i], order[i + 1]) = (order[i + 1], order[i]);
            }
        }
        ApplyFileReorder(queueRows, order, selectedSet);
    }

    private void OnMoveFilesTop(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var queueRows = GetQueueRows(item);
        var selected = SelectedRowsInOrder(queueRows);
        if (selected.Count == 0) return;

        var selectedSet = selected.ToHashSet();
        var order = new List<DownloadRow>(queueRows.Count);
        order.AddRange(selected);
        order.AddRange(queueRows.Where(r => !selectedSet.Contains(r)));
        ApplyFileReorder(queueRows, order, selectedSet);
    }

    private void OnMoveFilesBottom(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var queueRows = GetQueueRows(item);
        var selected = SelectedRowsInOrder(queueRows);
        if (selected.Count == 0) return;

        var selectedSet = selected.ToHashSet();
        var order = new List<DownloadRow>(queueRows.Count);
        order.AddRange(queueRows.Where(r => !selectedSet.Contains(r)));
        order.AddRange(selected);
        ApplyFileReorder(queueRows, order, selectedSet);
    }

    private void ApplyFileReorder(List<DownloadRow> queueRows, List<DownloadRow> order, HashSet<DownloadRow> selection)
    {
        ReorderQueueRows(queueRows, order);
        RefreshFiles();
        RestoreFilesSelection(selection);
    }

    private void OnRemoveFromQueue(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var queueRows = GetQueueRows(item);
        var selected = SelectedRowsInOrder(queueRows);
        if (selected.Count == 0) return;

        if (selected.Count > 5)
        {
            var confirm = new ConfirmPromptDialog(
                title: Strings.GetOr("scheduler", "Scheduler"),
                question: Strings.IsReady
                    ? Strings.Format("remove-from-queue-confirm-format", selected.Count)
                    : $"Remove {selected.Count} files from this queue? They will move to the Main Queue.",
                confirmText: Strings.GetOr("remove-from-queue", "Remove from queue"),
                cancelText: Strings.GetOr("cancel", "Cancel"))
            {
                Owner = this
            };
            if (confirm.ShowDialog() != true) return;
        }

        foreach (var row in selected)
        {
            if (row.State is DownloadState.Running or DownloadState.Probing) _manager.Pause(row);
        }
        _manager.SetQueue(selected, QueueNames.MainQueueKey);

        StatusLine.Text = selected.Count == 1
            ? (Strings.IsReady
                ? Strings.Format("scheduler-removed-from-queue", selected[0].FileNameText)
                : "Removed from queue: " + selected[0].FileNameText)
            : (Strings.IsReady
                ? Strings.Format("scheduler-removed-from-queue", selected.Count.ToString(CultureInfo.InvariantCulture))
                : $"Removed {selected.Count} files from queue");
        RefreshFiles();
        RefreshQueueItems();
    }

    private void OnClearCompleted(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var completedRows = GetQueueRows(item)
            .Where(r => r.State == DownloadState.Completed)
            .ToList();
        if (completedRows.Count == 0) return;

        if (completedRows.Count > 5)
        {
            var confirm = new ConfirmPromptDialog(
                title: Strings.GetOr("scheduler", "Scheduler"),
                question: Strings.IsReady
                    ? Strings.Format("clear-completed-confirm-format", completedRows.Count)
                    : $"Remove {completedRows.Count} completed files from this queue?",
                confirmText: Strings.GetOr("clear-completed", "Clear completed"),
                cancelText: Strings.GetOr("cancel", "Cancel"),
                isDestructive: true)
            {
                Owner = this
            };
            if (confirm.ShowDialog() != true) return;
        }

        foreach (var row in completedRows)
        {
            _manager.RemoveAt(row, allowEmptyStore: true);
        }
        RefreshFiles();
        RefreshQueueItems();
    }

    private void OnOpenMainList(object sender, RoutedEventArgs e) => RequestClose();

    private void OnFilesPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragCandidateVm = null;
        if (FindGripSource(e.OriginalSource as DependencyObject) is { } grip)
        {
            var vm = grip.Tag as FileRowVm ?? grip.DataContext as FileRowVm;
            if (vm is not null)
            {
                _dragCandidateVm = vm;
                _dragStartPoint = e.GetPosition(FilesList);
            }
        }
    }

    private void OnFilesPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_dragCandidateVm is not { } vm || e.LeftButton != MouseButtonState.Pressed) return;
        var pos = e.GetPosition(FilesList);
        if (Math.Abs(pos.X - _dragStartPoint.X) < 4 && Math.Abs(pos.Y - _dragStartPoint.Y) < 4) return;

        _dragCandidateVm = null;
        DragDrop.DoDragDrop(FilesList, new DataObject(typeof(FileRowVm), vm), DragDropEffects.Move);
    }

    private void OnFilesPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        => _dragCandidateVm = null;

    private void OnFilesDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(FileRowVm)) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnFilesDrop(object sender, DragEventArgs e)
    {
        if (Selected is not { } item) return;
        if (!e.Data.GetDataPresent(typeof(FileRowVm))) return;
        if (e.Data.GetData(typeof(FileRowVm)) is not FileRowVm draggedVm) return;

        var targetItem = FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject);
        if (targetItem?.DataContext is not FileRowVm targetVm || ReferenceEquals(draggedVm, targetVm)) return;

        var queueRows = GetQueueRows(item);
        var draggedIndex = queueRows.IndexOf(draggedVm.Row);
        var targetIndex = queueRows.IndexOf(targetVm.Row);
        if (draggedIndex < 0 || targetIndex < 0) return;

        var reordered = new List<DownloadRow>(queueRows);
        reordered.RemoveAt(draggedIndex);
        reordered.Insert(targetIndex, draggedVm.Row);

        ApplyFileReorder(queueRows, reordered, new HashSet<DownloadRow> { draggedVm.Row });
        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private static TextBlock? FindGripSource(DependencyObject? current)
    {
        while (current is not null)
        {
            if (current is TextBlock tb && tb.Uid == "grip") return tb;
            if (current is ListViewItem) break;
            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }
        return null;
    }

    private UnsavedChoice PromptUnsaved()
    {
        var displayName = Selected?.DisplayName ?? "";
        var message = Strings.IsReady
            ? Strings.Format("unsaved-changes-question", displayName)
            : $"Save changes to \"{displayName}\"?";
        var title = Strings.GetOr("scheduler", "Scheduler");
        var dialog = new UnsavedChangesDialog(title, message) { Owner = this };
        dialog.ShowDialog();
        return dialog.Choice switch
        {
            UnsavedChangesChoice.Save => UnsavedChoice.Save,
            UnsavedChangesChoice.DontSave => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel
        };
    }

    private static QueueDefinition NormalizeForCompare(QueueDefinition def)
    {
        var clone = def.Clone();
        clone.SchedulePaused = false;
        return clone;
    }

    private bool PaneDiffersFromWorking()
    {
        if (Selected is null) return false;
        if (ScheduledModeRadio.IsChecked == true && !TryParseTimeValue(StartTimeBox.Text, out _)) return true;
        if (StopAtToggle.IsChecked == true && !TryParseTimeValue(StopTimeBox.Text, out _)) return true;
        if (!TryReadPane(out var values)) return true;
        var a = JsonSerializer.Serialize(NormalizeForCompare(values));
        var b = JsonSerializer.Serialize(NormalizeForCompare(Selected.Def));
        return !string.Equals(a, b, StringComparison.Ordinal);
    }

    private bool HasUnsavedChanges() => PaneDiffersFromWorking() || IsWorkingDirty();

    private bool IsWorkingDirty()
        => !string.Equals(SerializeWorkingForDirtyCheck(), _snapshotJson, StringComparison.Ordinal);

    private string SerializeWorkingForDirtyCheck()
        => JsonSerializer.Serialize(_working.Select(NormalizeForCompare));

    private void RequestClose()
    {
        if (HasUnsavedChanges())
        {
            switch (PromptUnsaved())
            {
                case UnsavedChoice.Cancel:
                    _suppressNextCancelClose = true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _suppressNextCancelClose = false);
                    return;
                case UnsavedChoice.Save:
                    if (!ApplyPaneToWorking())
                    {
                        _suppressNextCancelClose = true;
                        Dispatcher.BeginInvoke(DispatcherPriority.Background, () => _suppressNextCancelClose = false);
                        return;
                    }
                    CloseWithResult(true);
                    return;
                case UnsavedChoice.Discard:
                    CloseWithResult(false);
                    return;
            }
        }
        CloseWithResult(false);
    }

    private void CloseWithResult(bool result)
    {
        _forceClose = true;
        try
        {
            DialogResult = result;
        }
        catch (InvalidOperationException)
        {
            Close();
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (!ApplyPaneToWorking()) return;
        CloseWithResult(true);
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => RequestClose();
}
