using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Gannet.Core.Engine;
using Gannet.Core.Models;

namespace Gannet.Shell;

public partial class SchedulerDialog : Window
{
    private sealed class QueueListItem : INotifyPropertyChanged
    {
        public QueueDefinition Def { get; }
        public string DisplayName => MainWindow.QueueDisplayName(Def.Name);
        public string Detail => Def.IsPeriodic
            ? (string.IsNullOrWhiteSpace(Def.StartTime)
                ? Strings.GetOr("scheduler-periodic-manual", "Periodic / manual start")
                : (Strings.IsReady ? Strings.Format("scheduler-periodic-from", Def.StartTime) : "Periodic from " + Def.StartTime))
            : (string.IsNullOrWhiteSpace(Def.StartTime)
                ? Strings.GetOr("manual", "Manual")
                : (Strings.IsReady ? Strings.Format("scheduler-scheduled-at", Def.StartTime) : "Scheduled " + Def.StartTime));

        public QueueListItem(QueueDefinition def) => Def = def;

        public event PropertyChangedEventHandler? PropertyChanged;
        public void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Detail)));
    }

    private readonly AppSettings _settings;
    private readonly DownloadManager _manager;
    private readonly Action<string> _startNow;
    private readonly Action<string, bool> _stopNow;
    private readonly List<QueueDefinition> _working;
    private readonly ObservableCollection<QueueListItem> _items;
    private readonly ObservableCollection<DownloadRow> _files = new();
    private readonly DispatcherTimer _timer;
    private bool _loading;

    public SchedulerDialog(AppSettings settings, DownloadManager manager, string initialQueue,
        Action<string> startNow, Action<string, bool> stopNow)
    {
        InitializeComponent();
        _settings = settings;
        _manager = manager;
        _startNow = startNow;
        _stopNow = stopNow;
        _working = new List<QueueDefinition>();
        foreach (var q in settings.Queues)
        {
            var copy = q.Clone();
            copy.Name = QueueNames.NormalizeKey(copy.Name);
            if (_working.Any(existing => string.Equals(existing.Name, copy.Name, StringComparison.Ordinal))) continue;
            _working.Add(copy);
        }
        if (!_working.Any(q => q.Name == QueueNames.MainQueueKey))
        {
            _working.Insert(0, new QueueDefinition { Name = QueueNames.MainQueueKey });
        }
        _items = new ObservableCollection<QueueListItem>(_working.Select(q => new QueueListItem(q)));
        QueueList.ItemsSource = _items;
        FilesList.ItemsSource = _files;

        var initialKey = QueueNames.NormalizeKey(initialQueue);
        var selected = _items.FirstOrDefault(i => string.Equals(i.Def.Name, initialKey, StringComparison.Ordinal))
                       ?? _items.FirstOrDefault();
        QueueList.SelectedItem = selected;

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => RefreshFiles();
        _timer.Start();
        ApplyPane();
        LoadSelected();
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
    }

    private QueueListItem? Selected => QueueList.SelectedItem as QueueListItem;

    private void OnQueueSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        TrySaveCurrent(showErrors: false);
        LoadSelected();
    }

    private void LoadSelected()
    {
        _loading = true;
        try
        {
            var item = Selected;
            if (item is null)
            {
                QueueTitle.Text = "";
                return;
            }
            var def = item.Def;
            // The title is the only queue heading in the header; the old
            // QueueKind label duplicated "Main download queue" for General.
            QueueTitle.Text = item.DisplayName;
            PeriodicBox.IsChecked = def.IsPeriodic;
            PeriodicBox.IsEnabled = !QueueNames.IsMainQueue(def.Name);
            // Built-in lanes are not deletable: Main is the fallback lane and
            // the Synchronization queue is re-seeded on every startup, so a
            // delete here would either strand rows or look like a no-op.
            DeleteQueueButton.IsEnabled = !QueueNames.IsMainQueue(def.Name)
                                          && !QueueNames.IsSyncQueue(def.Name);
            StartBox.Text = def.StartTime;
            StopBox.Text = def.StopTime;
            PeriodBox.Text = Math.Max(1, def.PeriodMinutes).ToString(CultureInfo.InvariantCulture);
            RetryBox.Text = Math.Max(0, def.RetryLimit).ToString(CultureInfo.InvariantCulture);
            SetAfterAction(def.AfterAction);
            AfterActionFileBox.Text = def.AfterActionFile;
            ForceBox.IsChecked = def.ForceClose;
            WakeBox.IsChecked = def.WakeToStart;
            UpdateAfterActionEnabled();
            RefreshFiles();
            StatusLine.Text = "";
        }
        finally
        {
            _loading = false;
        }
    }

    private bool TrySaveCurrent(bool showErrors)
    {
        var item = Selected;
        if (item is null) return true;
        var def = item.Def;
        if (!TryReadClock(StartBox.Text, out var start))
        {
            if (showErrors) MessageBox.Show(this, Strings.Get("scheduler-start-time-empty"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!TryReadClock(StopBox.Text, out var stop))
        {
            if (showErrors) MessageBox.Show(this, Strings.Get("scheduler-stop-time-empty"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (start is { } s && stop is { } t && s == t)
        {
            if (showErrors) MessageBox.Show(this, Strings.Get("gs-err-times-differ"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!int.TryParse(PeriodBox.Text.Trim(), out var period) || period < 1 || period > 1440)
        {
            if (showErrors) MessageBox.Show(this, Strings.Get("gs-err-repeat-range"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (!int.TryParse(RetryBox.Text.Trim(), out var retry) || retry < 0)
        {
            if (showErrors) MessageBox.Show(this, Strings.Get("scheduler-retry-count"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (PeriodicBox.IsChecked == true && QueueNames.IsMainQueue(def.Name))
        {
            if (showErrors) MessageBox.Show(this, Strings.Get("scheduler-main-queue-periodic"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        if (PeriodicBox.IsChecked == true && string.IsNullOrWhiteSpace(StartBox.Text))
        {
            if (showErrors) MessageBox.Show(this, Strings.Get("scheduler-periodic-needs-start"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        def.IsPeriodic = PeriodicBox.IsChecked == true;
        def.StartTime = start is { } sv ? sv.ToString(@"hh\:mm", CultureInfo.InvariantCulture) : "";
        def.StopTime = stop is { } tv ? tv.ToString(@"hh\:mm", CultureInfo.InvariantCulture) : "";
        def.PeriodMinutes = period;
        def.RetryLimit = retry;
        def.AfterAction = SelectedAfterAction();
        def.AfterActionFile = AfterActionFileBox.Text.Trim();
        def.ForceClose = ForceBox.IsChecked == true;
        def.WakeToStart = WakeBox.IsChecked == true;
        item.Refresh();
        return true;
    }

    private static bool TryReadClock(string text, out TimeSpan? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!TimeSpan.TryParse(text.Trim(), CultureInfo.InvariantCulture, out var parsed)) return false;
        if (parsed < TimeSpan.Zero || parsed >= TimeSpan.FromDays(1)) return false;
        value = parsed;
        return true;
    }

    private string SelectedAfterAction()
    {
        if (AfterActionBox.SelectedItem is ComboBoxItem { Tag: string tag }) return tag;
        return "none";
    }

    private void SetAfterAction(string action)
    {
        foreach (var item in AfterActionBox.Items)
        {
            if (item is ComboBoxItem { Tag: string tag } && string.Equals(tag, action, StringComparison.Ordinal))
            {
                AfterActionBox.SelectedItem = item;
                return;
            }
        }
        AfterActionBox.SelectedIndex = 0;
    }

    private void UpdateAfterActionEnabled()
    {
        var action = SelectedAfterAction();
        var fileEnabled = action == "open-file";
        var forceEnabled = action == "shutdown";
        AfterActionFileBox.IsEnabled = fileEnabled;
        BrowseAfterActionButton.IsEnabled = fileEnabled;
        ForceBox.IsEnabled = forceEnabled;

        // The dependent rows dim to #4DFFFFFF when they cannot apply, so the
        // disabled state reads as intentional rather than broken.
        AfterActionFileLabel.Foreground = (Brush)FindResource(
            fileEnabled ? "TextSecondaryBrush" : "ModalDimTextBrush");
        ForceBox.Foreground = (Brush)FindResource(
            forceEnabled ? "TextPrimaryBrush" : "ModalDimTextBrush");
    }

    private void OnAfterActionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) UpdateAfterActionEnabled();
    }

    private void RefreshFiles()
    {
        var item = Selected;
        if (item is null) return;
        var wanted = _manager.Rows.Where(r => string.Equals(QueueNames.NormalizeKey(r.Queue), QueueNames.NormalizeKey(item.Def.Name), StringComparison.Ordinal)).ToList();
        for (var i = _files.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(_files[i])) _files.RemoveAt(i);
        }
        for (var i = 0; i < wanted.Count; i++)
        {
            var row = wanted[i];
            var existing = _files.IndexOf(row);
            if (existing < 0) _files.Insert(i, row);
            else if (existing != i) _files.Move(existing, i);
        }
        if (StatusLine.Text.Length == 0)
        {
            var running = wanted.Count(r => r.State == DownloadState.Running);
            StatusLine.Text = $"{wanted.Count} file(s), {running} running";
        }
    }

    private void OnStartNow(object sender, RoutedEventArgs e)
    {
        if (!TrySaveCurrent(showErrors: true) || Selected is not { } item) return;
        _startNow(item.Def.Name);
        StatusLine.Text = Strings.IsReady
            ? Strings.Format("scheduler-queue-started", item.DisplayName)
            : "Queue started: " + item.DisplayName;
        RefreshFiles();
    }

    private void OnStop(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        _stopNow(item.Def.Name, true);
        StatusLine.Text = Strings.IsReady
            ? Strings.Format("scheduler-queue-stopped", item.DisplayName)
            : "Queue stopped: " + item.DisplayName;
        RefreshFiles();
    }

    private void OnNewQueue(object sender, RoutedEventArgs e)
    {
        var dialog = new QueueNameDialog { Owner = this };
        if (dialog.ShowDialog() != true) return;
        var name = dialog.QueueName.Trim();
        if (name.Length == 0) return;
        if (_working.Any(q => string.Equals(q.Name, name, StringComparison.Ordinal))
            || QueueNames.IsMainQueue(name)
            || QueueNames.IsSyncQueue(name))
        {
            MessageBox.Show(this, Strings.Get("scheduler-queue-name-exists"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var def = new QueueDefinition { Name = name };
        AddItem(def);
    }

    private void OnDuplicateQueue(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } item) return;
        var copy = item.Def.Clone();
        copy.Name = UniqueName(item.DisplayName + " copy");
        copy.LastStartDay = "";
        AddItem(copy);
    }

    private void AddItem(QueueDefinition def)
    {
        _working.Add(def);
        var item = new QueueListItem(def);
        _items.Add(item);
        QueueList.SelectedItem = item;
        QueueList.ScrollIntoView(item);
        StatusLine.Text = Strings.IsReady
            ? Strings.Format("scheduler-new-queue", item.DisplayName)
            : "New queue: " + item.DisplayName;
    }

    private string UniqueName(string baseName)
    {
        var candidate = baseName;
        var n = 2;
        while (_working.Any(q => string.Equals(q.Name, candidate, StringComparison.Ordinal)))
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
            StatusLine.Text = "Built-in queues cannot be deleted.";
            return;
        }
        if (QueueNames.IsMainQueue(item.Def.Name))
        {
            MessageBox.Show(this, Strings.Get("scheduler-main-queue-cannot-delete"), Strings.Get("scheduler"), MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var rows = _manager.Rows.Where(r => string.Equals(QueueNames.NormalizeKey(r.Queue), QueueNames.NormalizeKey(item.Def.Name), StringComparison.Ordinal)).ToList();
        if (rows.Count > 0 && MessageBox.Show(this,
                Strings.Format("scheduler-delete-queue-confirm", rows.Count, item.DisplayName),
                Strings.Get("scheduler"), MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }
        _stopNow(item.Def.Name, true);
        if (rows.Count > 0) _manager.SetQueue(rows, QueueNames.MainQueueKey);
        _working.Remove(item.Def);
        _items.Remove(item);
        QueueList.SelectedItem = _items.FirstOrDefault();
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

    private void OnMoveUp(object sender, RoutedEventArgs e) => MoveSelected(-1);

    private void OnMoveDown(object sender, RoutedEventArgs e) => MoveSelected(1);

    private void MoveSelected(int delta)
    {
        if (FilesList.SelectedItem is not DownloadRow row) return;
        var index = _files.IndexOf(row);
        var target = index + delta;
        if (index < 0 || target < 0 || target >= _files.Count) return;
        var other = _files[target];
        var from = _manager.Rows.IndexOf(row);
        var to = _manager.Rows.IndexOf(other);
        if (from < 0 || to < 0) return;
        _manager.Rows.Move(from, to);
        RefreshFiles();
        FilesList.SelectedItem = row;
        FilesList.ScrollIntoView(row);
    }

    private void OnRemoveFromQueue(object sender, RoutedEventArgs e)
    {
        if (FilesList.SelectedItem is not DownloadRow row) return;
        if (row.State is DownloadState.Running or DownloadState.Probing) _manager.Pause(row);
        _manager.SetQueue(new[] { row }, QueueNames.MainQueueKey);
        StatusLine.Text = Strings.IsReady
            ? Strings.Format("scheduler-removed-from-queue", row.FileNameText)
            : "Removed from queue: " + row.FileNameText;
        RefreshFiles();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (!TrySaveCurrent(showErrors: true)) return;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
