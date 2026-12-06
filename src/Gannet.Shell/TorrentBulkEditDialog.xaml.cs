using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// TASK 0.51 (Feature F10 / B2, spec pages 13-14, 24): bulk editor for the
// PER-TORRENT overrides of the selected torrents only.
//   - Every field defaults to "not applied" (the row's own override is kept).
//   - Ticking "Apply" sets the override on every selected torrent.
//   - "Reset" stages a clear of the override (back to global) on apply.
//   - Trackers and PEX/LPD discovery toggles are never applied to private
//     torrents (AT-15 / F2 privacy invariant).
//   - Live-scope fields push to the running GID; restart-scope fields
//     reconnect ONLY the selected rows (AT-11) on the same engine PID.
public partial class TorrentBulkEditDialog : Window
{
    private const string KeyUpload = "UploadLimit";
    private const string KeyDownload = "DownloadLimit";
    private const string KeyMaxPeers = "MaxPeers";
    private const string KeySeedGoal = "SeedGoal";
    private const string KeyTrackers = "Trackers";
    private const string KeyExcludedTrackers = "ExcludedTrackers";
    private const string KeyPreviewPriority = "PreviewPriority";
    private const string KeyPeerExchange = "PeerExchange";
    private const string KeyLocalPeerDiscovery = "LocalPeerDiscovery";

    private readonly IReadOnlyList<DownloadRow> _rows;
    private readonly DownloadManager _manager;
    private readonly Action _persist;
    private readonly bool _anyPrivate;

    private readonly HashSet<string> _cleared = new(StringComparer.Ordinal);

    private CheckBox _uploadSet = null!;
    private CheckBox _downloadSet = null!;
    private CheckBox _maxPeersSet = null!;
    private CheckBox _seedGoalSet = null!;
    private CheckBox _trackersSet = null!;
    private CheckBox _excludedTrackersSet = null!;
    private CheckBox _previewSet = null!;
    private CheckBox _peerExchangeSet = null!;
    private CheckBox _localPeerDiscoverySet = null!;

    private TextBox _uploadInput = null!;
    private TextBox _downloadInput = null!;
    private TextBox _maxPeersInput = null!;
    private ComboBox _seedGoalCombo = null!;
    private TextBox _seedRatioInput = null!;
    private TextBox _seedTimeInput = null!;
    private TextBox _trackersInput = null!;
    private TextBox _excludedTrackersInput = null!;
    private ComboBox _previewCombo = null!;
    private ComboBox _peerExchangeCombo = null!;
    private ComboBox _localPeerDiscoveryCombo = null!;

    private readonly Dictionary<string, TextBlock> _clearedCaptions = new();
    private FrameworkElement? _validationTarget;

    // Human-readable result; the owner reads this after ShowDialog() returns.
    public string ApplySummary { get; private set; } = string.Empty;

    public TorrentBulkEditDialog(IReadOnlyList<DownloadRow> rows, DownloadManager manager, Action persist)
    {
        InitializeComponent();
        _rows = rows?.Where(r => IsTorrentRow(r)).ToList()
            ?? throw new ArgumentNullException(nameof(rows));
        _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        _persist = persist;
        _anyPrivate = _rows.Any(r => r.TorrentIsPrivate);

        HeaderText.Text = $"Bulk edit {_rows.Count} torrents";
        if (_anyPrivate)
        {
            PrivateNoteText.Text = $"{_rows.Count(r => r.TorrentIsPrivate)} of the selected torrents {( _rows.Count(r => r.TorrentIsPrivate) == 1 ? "is private" : "are private" )} — tracker and discovery overrides stay locked for them.";
            PrivateNoteText.Visibility = Visibility.Visible;
        }

        BuildRows();
        Loaded += (_, _) => _uploadSet.Focus();
    }

    private static bool IsTorrentRow(DownloadRow row)
        => row.StreamType == "torrent" || Gannet.Core.Engine.MagnetLink.IsMagnet(row.Url);

    private static TextBlock Helper(string text, double top = 0)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, top, 0, 0)
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
        return block;
    }

    private Grid NewShell(string key, string label, string help, CheckBox apply, FrameworkElement input,
        bool resettable = true)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });   // apply checkbox
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(168) });  // label
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // input
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });   // reset

        Grid.SetColumn(apply, 0);
        apply.VerticalAlignment = VerticalAlignment.Center;
        grid.Children.Add(apply);

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        var labelText = new TextBlock
        {
            Text = label,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap
        };
        labelText.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextPrimaryBrush");
        left.Children.Add(labelText);
        if (!string.IsNullOrWhiteSpace(help)) left.Children.Add(Helper(help, 2));
        Grid.SetColumn(left, 1);
        grid.Children.Add(left);

        if (input is Panel panel)
        {
            panel.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            input.VerticalAlignment = VerticalAlignment.Center;
        }
        Grid.SetColumn(input, 2);
        grid.Children.Add(input);

        if (resettable)
        {
            var panelRight = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            var reset = new Button
            {
                Content = "Reset",
                Background = null,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                FontSize = 11.5,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            reset.SetResourceReference(Control.ForegroundProperty, "InvertedTextSecondaryBrush");
            System.Windows.Automation.AutomationProperties.SetAutomationId(reset, "BulkReset_" + key);
            System.Windows.Automation.AutomationProperties.SetName(reset, "Reset " + label + " to global on the selected torrents");
            reset.Click += (_, _) => StageClear(key);
            panelRight.Children.Add(reset);
            var caption = new TextBlock
            {
                Text = "Override cleared on apply",
                FontSize = 10.5,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 96,
                Visibility = Visibility.Collapsed
            };
            caption.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
            System.Windows.Automation.AutomationProperties.SetAutomationId(caption, "BulkCleared_" + key);
            System.Windows.Automation.AutomationProperties.SetName(caption, "Override cleared on apply");
            panelRight.Children.Add(caption);
            _clearedCaptions[key] = caption;
            Grid.SetColumn(panelRight, 3);
            grid.Children.Add(panelRight);
        }

        RowsHost.Children.Add(grid);
        return grid;
    }

    private CheckBox NewApplyCheckbox(string key, string label)
    {
        var cb = new CheckBox
        {
            IsChecked = false,
            ToolTip = "Apply this field to the selected torrents"
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(cb, "BulkSet_" + key);
        System.Windows.Automation.AutomationProperties.SetName(cb, "Apply " + label);
        cb.Click += (_, _) =>
        {
            if (cb.IsChecked == true) StageUnclear(key);
        };
        return cb;
    }

    private void BuildRows()
    {
        // 1/2 Upload & download limits (KiB/s) • Live
        _uploadSet = NewApplyCheckbox(KeyUpload, "Upload limit");
        _uploadInput = NewTextInput("BulkInput_UploadLimit", "Upload limit (KiB/s)", minHeight: 26);
        NewShell(KeyUpload, "Upload limit", "KiB/s • Live", _uploadSet, WrapWithUnit(_uploadInput, "KiB/s"));

        _downloadSet = NewApplyCheckbox(KeyDownload, "Download limit");
        _downloadInput = NewTextInput("BulkInput_DownloadLimit", "Download limit (KiB/s)", minHeight: 26);
        NewShell(KeyDownload, "Download limit", "KiB/s • Live", _downloadSet, WrapWithUnit(_downloadInput, "KiB/s"));

        // 3 Max peers • Live
        _maxPeersSet = NewApplyCheckbox(KeyMaxPeers, "Max peers");
        _maxPeersInput = NewTextInput("BulkInput_MaxPeers", "Max peers", minHeight: 26);
        NewShell(KeyMaxPeers, "Max peers", "BitTorrent peers • Live", _maxPeersSet, _maxPeersInput);

        // 4 Seeding goal • Restarts torrent
        _seedGoalSet = NewApplyCheckbox(KeySeedGoal, "Seeding goal");
        var seedPanel = new StackPanel();
        _seedGoalCombo = new ComboBox
        {
            MinHeight = 26,
            Width = 250,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_seedGoalCombo, "BulkInput_SeedGoal");
        System.Windows.Automation.AutomationProperties.SetName(_seedGoalCombo, "Seeding goal");
        foreach (var (content, tag) in new[]
        {
            ("Don't seed", "none"),
            ("Seed until ratio", "ratio"),
            ("Seed for a fixed time", "time"),
            ("Seed until ratio or time", "both"),
            ("Until I stop it", "until-stop"),
        })
        {
            _seedGoalCombo.Items.Add(new ComboBoxItem { Content = content, Tag = tag });
        }
        _seedGoalCombo.SelectedIndex = 1; // Seed until ratio
        _seedGoalCombo.SelectionChanged += (_, _) => UpdateSeedInputsEnabled();
        seedPanel.Children.Add(_seedGoalCombo);
        var nums = new Grid { Margin = new Thickness(0, 4, 0, 0) };
        nums.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nums.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        nums.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var ratioPanel = new StackPanel();
        ratioPanel.Children.Add(Helper("Seed ratio"));
        _seedRatioInput = NewTextInput("BulkInput_SeedRatio", "Seed ratio", minHeight: 24);
        _seedRatioInput.Text = "1.0";
        ratioPanel.Children.Add(_seedRatioInput);
        nums.Children.Add(ratioPanel);
        var timePanel = new StackPanel();
        Grid.SetColumn(timePanel, 2);
        timePanel.Children.Add(Helper("Seed time (minutes)"));
        _seedTimeInput = NewTextInput("BulkInput_SeedTime", "Seed time (minutes)", minHeight: 24);
        _seedTimeInput.Text = "30";
        timePanel.Children.Add(_seedTimeInput);
        nums.Children.Add(timePanel);
        seedPanel.Children.Add(nums);
        UpdateSeedInputsEnabled();
        NewShell(KeySeedGoal, "Seeding goal", "seed-time / seed-ratio • Restarts torrent", _seedGoalSet, seedPanel);

        // 5 Fallback trackers • Restarts torrent (public only)
        _trackersSet = NewApplyCheckbox(KeyTrackers, "Fallback trackers");
        _trackersInput = NewTextInput("BulkInput_Trackers", "Fallback trackers (one per line)", minHeight: 48, multiline: true);
        NewShell(KeyTrackers, "Fallback trackers", "bt-tracker • Restarts • public only", _trackersSet, _trackersInput);

        // 5b Excluded trackers • Restarts torrent (public only)
        _excludedTrackersSet = NewApplyCheckbox(KeyExcludedTrackers, "Excluded trackers");
        _excludedTrackersInput = NewTextInput("BulkInput_ExcludedTrackers", "Excluded trackers (one per line)", minHeight: 26);
        NewShell(KeyExcludedTrackers, "Excluded trackers", "bt-exclude-tracker • Restarts • public only", _excludedTrackersSet, _excludedTrackersInput);

        // 7 Preview priority • Restarts torrent
        _previewSet = NewApplyCheckbox(KeyPreviewPriority, "Preview priority");
        _previewCombo = new ComboBox
        {
            MinHeight = 26,
            Width = 140,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_previewCombo, "BulkInput_PreviewPriority");
        System.Windows.Automation.AutomationProperties.SetName(_previewCombo, "Preview priority");
        _previewCombo.Items.Add(new ComboBoxItem { Content = "On", Tag = "on" });
        _previewCombo.Items.Add(new ComboBoxItem { Content = "Off", Tag = "off" });
        _previewCombo.SelectedIndex = 0;
        NewShell(KeyPreviewPriority, "Preview priority", "head=1M,tail=1M • Restarts torrent", _previewSet, _previewCombo);

        // 9 Peer exchange • Restarts torrent (public only)
        _peerExchangeSet = NewApplyCheckbox(KeyPeerExchange, "Peer exchange (PEX)");
        _peerExchangeCombo = NewOnOffCombo("BulkInput_PeerExchange", "Peer exchange (PEX)");
        NewShell(KeyPeerExchange, "Peer exchange (PEX)",
            "enable-peer-exchange • Restarts • public only", _peerExchangeSet, _peerExchangeCombo);

        // 10 Local peer discovery • Restarts torrent (public only)
        _localPeerDiscoverySet = NewApplyCheckbox(KeyLocalPeerDiscovery, "Local peer discovery (LPD)");
        _localPeerDiscoveryCombo = NewOnOffCombo("BulkInput_LocalPeerDiscovery", "Local peer discovery (LPD)");
        NewShell(KeyLocalPeerDiscovery, "Local peer discovery (LPD)",
            "bt-enable-lpd • Restarts • public only", _localPeerDiscoverySet, _localPeerDiscoveryCombo);

        var note = new TextBlock
        {
            Text = "File selection stays per-torrent; delete-unselected (AT-13) is never bulk-edited.",
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
        RowsHost.Children.Add(note);
    }

    private void UpdateSeedInputsEnabled()
    {
        var tag = (_seedGoalCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "none";
        _seedRatioInput.IsEnabled = tag is "ratio" or "both";
        _seedTimeInput.IsEnabled = tag is "time" or "both";
    }

    private static ComboBox NewOnOffCombo(string id, string name)
    {
        var combo = new ComboBox
        {
            MinHeight = 26,
            Width = 140,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(combo, id);
        System.Windows.Automation.AutomationProperties.SetName(combo, name);
        combo.Items.Add(new ComboBoxItem { Content = "On", Tag = "on" });
        combo.Items.Add(new ComboBoxItem { Content = "Off", Tag = "off" });
        combo.SelectedIndex = 0;
        return combo;
    }

    private static TextBox NewTextInput(string id, string name, int minHeight = 26, bool multiline = false)
    {
        var box = new TextBox
        {
            MinHeight = minHeight,
            TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
            AcceptsReturn = multiline,
            VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(box, id);
        System.Windows.Automation.AutomationProperties.SetName(box, name);
        return box;
    }

    private static Grid WrapWithUnit(TextBox input, string unit)
    {
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(input);
        var suffix = new TextBlock
        {
            Text = unit,
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = 11.5,
            Margin = new Thickness(6, 0, 0, 0)
        };
        suffix.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
        Grid.SetColumn(suffix, 1);
        g.Children.Add(suffix);
        return g;
    }

    private void StageClear(string key)
    {
        _cleared.Add(key);
        switch (key)
        {
            case KeyUpload: _uploadSet.IsChecked = false; break;
            case KeyDownload: _downloadSet.IsChecked = false; break;
            case KeyMaxPeers: _maxPeersSet.IsChecked = false; break;
            case KeySeedGoal: _seedGoalSet.IsChecked = false; break;
            case KeyTrackers: _trackersSet.IsChecked = false; break;
            case KeyExcludedTrackers: _excludedTrackersSet.IsChecked = false; break;
            case KeyPreviewPriority: _previewSet.IsChecked = false; break;
            case KeyPeerExchange: _peerExchangeSet.IsChecked = false; break;
            case KeyLocalPeerDiscovery: _localPeerDiscoverySet.IsChecked = false; break;
        }
        if (_clearedCaptions.TryGetValue(key, out var caption)) caption.Visibility = Visibility.Visible;
    }

    private void StageUnclear(string key)
    {
        _cleared.Remove(key);
        if (_clearedCaptions.TryGetValue(key, out var caption)) caption.Visibility = Visibility.Collapsed;
    }

    private static double? ParseInvariantDouble(string text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static long? ParseKiB(string text)
    {
        var v = ParseInvariantDouble(text);
        if (v is null || v < 0) return null;
        return (long)Math.Round(v.Value * 1024.0, MidpointRounding.AwayFromZero);
    }

    private static int? ParsePeers(string text)
        => int.TryParse(text?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v >= 1 ? v : null;

    private static List<string> ParseLines(string text)
        => text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
               .Where(s => s.Length > 0)
               .ToList();

    private string? Validate(out Func<TorrentPerTorrentOverrides, TorrentPerTorrentOverrides>? apply)
    {
        apply = null;
        _validationTarget = null;
        string? Fail(string message, FrameworkElement target)
        {
            _validationTarget = target;
            return message;
        }
        long? upload = null, download = null;
        int? peers = null;
        TorrentSeedGoalMode? seedGoal = null;
        double? seedRatio = null, seedTime = null;
        List<string>? trackers = null, excludedTrackers = null;
        bool? preview = null, peerExchange = null, localPeerDiscovery = null;

        if (_uploadSet.IsChecked == true)
        {
            upload = ParseKiB(_uploadInput.Text);
            if (upload is null) return Fail("Upload limit must be a non-negative number of KiB per second (0 = unlimited).", _uploadInput);
        }
        if (_downloadSet.IsChecked == true)
        {
            download = ParseKiB(_downloadInput.Text);
            if (download is null) return Fail("Download limit must be a non-negative number of KiB per second (0 = unlimited).", _downloadInput);
        }
        if (_maxPeersSet.IsChecked == true)
        {
            peers = ParsePeers(_maxPeersInput.Text);
            if (peers is null) return Fail("Max peers must be a whole number of at least 1.", _maxPeersInput);
        }
        if (_seedGoalSet.IsChecked == true)
        {
            var tag = (_seedGoalCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "none";
            switch (tag)
            {
                case "none":
                    seedGoal = TorrentSeedGoalMode.NoSeed;
                    break;
                case "ratio":
                {
                    var ratio = ParseInvariantDouble(_seedRatioInput.Text);
                    if (ratio is null || ratio <= 0) return Fail("Seed ratio must be a positive number (e.g. 1.0).", _seedRatioInput);
                    seedGoal = TorrentSeedGoalMode.UntilRatio;
                    seedRatio = ratio;
                    break;
                }
                case "time":
                {
                    var time = ParseInvariantDouble(_seedTimeInput.Text);
                    if (time is null || time <= 0) return Fail("Seed time must be a positive number of minutes.", _seedTimeInput);
                    seedGoal = TorrentSeedGoalMode.ForMinutes;
                    seedTime = time;
                    break;
                }
                case "both":
                {
                    var ratio = ParseInvariantDouble(_seedRatioInput.Text);
                    var time = ParseInvariantDouble(_seedTimeInput.Text);
                    if (ratio is null || ratio <= 0) return Fail("Seed ratio must be a positive number (e.g. 1.0).", _seedRatioInput);
                    if (time is null || time <= 0) return Fail("Seed time must be a positive number of minutes.", _seedTimeInput);
                    seedGoal = TorrentSeedGoalMode.RatioOrMinutes;
                    seedRatio = ratio;
                    seedTime = time;
                    break;
                }
                case "until-stop":
                    seedGoal = TorrentSeedGoalMode.UntilStopped;
                    break;
            }
        }
        if (_trackersSet.IsChecked == true)
        {
            var lines = ParseLines(_trackersInput.Text);
            if (lines.Count == 0) return Fail("Fallback trackers: enter at least one tracker URL, or untick Apply.", _trackersInput);
            trackers = lines;
        }
        if (_excludedTrackersSet.IsChecked == true)
        {
            var lines = ParseLines(_excludedTrackersInput.Text);
            if (lines.Count == 0) return Fail("Excluded trackers: enter at least one tracker URL, or untick Apply.", _excludedTrackersInput);
            excludedTrackers = lines;
        }
        if (_previewSet.IsChecked == true)
        {
            preview = (_previewCombo.SelectedItem as ComboBoxItem)?.Tag as string == "on";
        }
        if (_peerExchangeSet.IsChecked == true)
        {
            peerExchange = (_peerExchangeCombo.SelectedItem as ComboBoxItem)?.Tag as string == "on";
        }
        if (_localPeerDiscoverySet.IsChecked == true)
        {
            localPeerDiscovery = (_localPeerDiscoveryCombo.SelectedItem as ComboBoxItem)?.Tag as string == "on";
        }

        var uploadChecked = _uploadSet.IsChecked == true;
        var downloadChecked = _downloadSet.IsChecked == true;
        var peersChecked = _maxPeersSet.IsChecked == true;
        var seedChecked = _seedGoalSet.IsChecked == true;
        var trackersChecked = _trackersSet.IsChecked == true;
        var excludedChecked = _excludedTrackersSet.IsChecked == true;
        var previewChecked = _previewSet.IsChecked == true;
        var peerExchangeChecked = _peerExchangeSet.IsChecked == true;
        var localPeerDiscoveryChecked = _localPeerDiscoverySet.IsChecked == true;
        var clearUpload = _cleared.Contains(KeyUpload);
        var clearDownload = _cleared.Contains(KeyDownload);
        var clearPeers = _cleared.Contains(KeyMaxPeers);
        var clearSeed = _cleared.Contains(KeySeedGoal);
        var clearTrackers = _cleared.Contains(KeyTrackers);
        var clearExcluded = _cleared.Contains(KeyExcludedTrackers);
        var clearPreview = _cleared.Contains(KeyPreviewPriority);
        var clearPeerExchange = _cleared.Contains(KeyPeerExchange);
        var clearLocalPeerDiscovery = _cleared.Contains(KeyLocalPeerDiscovery);

        apply = o =>
        {
            if (uploadChecked) o.UploadLimitBytes = upload;
            else if (clearUpload) o.UploadLimitBytes = null;
            if (downloadChecked) o.DownloadLimitBytes = download;
            else if (clearDownload) o.DownloadLimitBytes = null;
            if (peersChecked) o.MaxPeers = peers;
            else if (clearPeers) o.MaxPeers = null;
            if (seedChecked)
            {
                o.SeedGoal = seedGoal;
                o.SeedRatio = seedRatio;
                o.SeedTimeMinutes = seedTime;
            }
            else if (clearSeed)
            {
                o.SeedGoal = null; o.SeedRatio = null; o.SeedTimeMinutes = null;
            }
            if (trackersChecked) o.AdditionalTrackers = trackers;
            else if (clearTrackers) o.AdditionalTrackers = null;
            if (excludedChecked) o.ExcludedTrackers = excludedTrackers;
            else if (clearExcluded) o.ExcludedTrackers = null;
            if (previewChecked) o.PreviewPriority = preview;
            else if (clearPreview) o.PreviewPriority = null;
            if (peerExchangeChecked) o.EnablePeerExchange = peerExchange;
            else if (clearPeerExchange) o.EnablePeerExchange = null;
            if (localPeerDiscoveryChecked) o.EnableLocalPeerDiscovery = localPeerDiscovery;
            else if (clearLocalPeerDiscovery) o.EnableLocalPeerDiscovery = null;
            return o;
        };
        return null;
    }

    private async void OnApply(object sender, RoutedEventArgs e)
    {
        var error = Validate(out var apply);
        if (error is not null)
        {
            ErrorLine.Text = error;
            ErrorLine.Visibility = Visibility.Visible;
            _validationTarget?.Focus();
            return;
        }
        if (apply is null)
        {
            DialogResult = false;
            Close();
            return;
        }

        var liveChanged = _uploadSet.IsChecked == true || _downloadSet.IsChecked == true
            || _maxPeersSet.IsChecked == true
            || _cleared.Contains(KeyUpload) || _cleared.Contains(KeyDownload) || _cleared.Contains(KeyMaxPeers);
        var restartChanged = _seedGoalSet.IsChecked == true
            || _trackersSet.IsChecked == true || _excludedTrackersSet.IsChecked == true
            || _previewSet.IsChecked == true
            || _peerExchangeSet.IsChecked == true || _localPeerDiscoverySet.IsChecked == true
            || _cleared.Contains(KeySeedGoal) || _cleared.Contains(KeyTrackers)
            || _cleared.Contains(KeyExcludedTrackers) || _cleared.Contains(KeyPreviewPriority)
            || _cleared.Contains(KeyPeerExchange) || _cleared.Contains(KeyLocalPeerDiscovery);
        var trackersTouched = _trackersSet.IsChecked == true || _excludedTrackersSet.IsChecked == true
            || _cleared.Contains(KeyTrackers) || _cleared.Contains(KeyExcludedTrackers);
        var discoveryTouched = _peerExchangeSet.IsChecked == true || _localPeerDiscoverySet.IsChecked == true
            || _cleared.Contains(KeyPeerExchange) || _cleared.Contains(KeyLocalPeerDiscovery);

        var changed = 0;
        var privateTrackersSkipped = 0;
        var privateDiscoverySkipped = 0;
        foreach (var row in _rows)
        {
            var o = row.TorrentOverrides?.Clone() ?? new TorrentPerTorrentOverrides();
            var isPrivate = row.TorrentIsPrivate;
            if (isPrivate)
            {
                // AT-15 / F2 privacy invariant: private rows keep the tracker
                // and discovery locks; all other slots still apply.
                var savedAdd = o.AdditionalTrackers;
                var savedExcl = o.ExcludedTrackers;
                var savedPex = o.EnablePeerExchange;
                var savedLpd = o.EnableLocalPeerDiscovery;
                apply(o);
                if (trackersTouched)
                {
                    o.AdditionalTrackers = savedAdd;
                    o.ExcludedTrackers = savedExcl;
                    privateTrackersSkipped++;
                }
                if (discoveryTouched)
                {
                    o.EnablePeerExchange = savedPex;
                    o.EnableLocalPeerDiscovery = savedLpd;
                    privateDiscoverySkipped++;
                }
            }
            else
            {
                apply(o);
            }
            row.TorrentOverrides = o.HasAnySetSlot() ? o : null;
            changed++;
        }

        _persist?.Invoke();

        var summaries = new List<string>();
        if (liveChanged)
        {
            foreach (var row in _rows)
            {
                try { await _manager.ApplyPerTorrentLivePushAsync(row).ConfigureAwait(true); }
                catch (Exception ex) { summaries.Add($"live push failed for '{row.FileNameText}': {ex.Message}"); }
            }
        }
        if (restartChanged)
        {
            bool RestartAffectsRow(DownloadRow row)
            {
                // Seed goal and preview priority are never privacy-locked.
                if (_seedGoalSet.IsChecked == true || _previewSet.IsChecked == true
                    || _cleared.Contains(KeySeedGoal) || _cleared.Contains(KeyPreviewPriority))
                    return true;

                // Tracker and discovery overrides are skipped on private rows,
                // so a private-only selection must not reconnect them.
                return !row.TorrentIsPrivate && (trackersTouched || discoveryTouched);
            }

            foreach (var row in _rows)
            {
                if (row.State is not (DownloadState.Running or DownloadState.Seeding)) continue;
                if (!RestartAffectsRow(row)) continue;
                try { await _manager.RestartTorrentRowAsync(row, "bulk edit saved").ConfigureAwait(true); }
                catch (Exception ex) { summaries.Add($"reconnect failed for '{row.FileNameText}': {ex.Message}"); }
            }
        }

        var privateParts = new List<string>();
        if (privateTrackersSkipped > 0)
            privateParts.Add($"trackers locked on {privateTrackersSkipped} private torrent{(privateTrackersSkipped == 1 ? "" : "s")}");
        if (privateDiscoverySkipped > 0)
            privateParts.Add($"discovery toggles locked on {privateDiscoverySkipped} private torrent{(privateDiscoverySkipped == 1 ? "" : "s")}");
        var privateNote = privateParts.Count > 0 ? " • " + string.Join(" • ", privateParts) : string.Empty;
        ApplySummary = $"Bulk edit applied to {changed} torrent{(changed == 1 ? "" : "s")}{privateNote}"
            + (summaries.Count > 0 ? " • " + string.Join(" ; ", summaries) : string.Empty);
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
