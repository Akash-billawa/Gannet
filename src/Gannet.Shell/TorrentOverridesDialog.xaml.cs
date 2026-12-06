using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Gannet.Core.Engine;

namespace Gannet.Shell;

// TASK 0.51 (Feature F10 / B2): per-torrent overrides editor.
// Renders the ten overridable settings for ONE torrent row with the
// spec's three states:
//   Inherit -> grey "Global: <value>" caption; input empty (or option 0)
//   Set     -> "● Set: <value>" caption + "Reset to global" link
//   Locked  -> "Locked — Private torrent" caption; input disabled
//   (tracker slot only; AT-15 private-torrent invariant)
//
// Save semantics (spec, pages 13-14):
//   Live slots (upload, download, max peers, delete-unselected) push to the
//   running GID via aria2.changeOption (ApplyPerTorrentLivePushAsync) - the
//   GID is NOT reconnected.
//   Restarts slots (seed goal, trackers, file selection, preview priority)
//   reconnect ONLY this row on the same engine PID (RestartTorrentRowAsync,
//   AT-11) - sibling torrents keep their GIDs.
//   Delete-unselected ON goes through the AT-13 guard (refuses when any
//   unselected target already exists on disk) and a confirmation naming
//   file count and total size.
public partial class TorrentOverridesDialog : Window
{
    private const string KeyUpload = "UploadLimit";
    private const string KeyDownload = "DownloadLimit";
    private const string KeyMaxPeers = "MaxPeers";
    private const string KeySeedGoal = "SeedGoal";
    private const string KeyTrackers = "Trackers";
    private const string KeyFileSelection = "FileSelection";
    private const string KeyPreviewPriority = "PreviewPriority";
    private const string KeyDeleteUnselected = "DeleteUnselectedFiles";
    private const string KeyPeerExchange = "PeerExchange";
    private const string KeyLocalPeerDiscovery = "LocalPeerDiscovery";

    private static readonly string[] AllSlotKeys =
    {
        KeyUpload, KeyDownload, KeyMaxPeers, KeySeedGoal, KeyTrackers,
        KeyFileSelection, KeyPreviewPriority, KeyDeleteUnselected,
        KeyPeerExchange, KeyLocalPeerDiscovery
    };

    private readonly DownloadRow _row;
    private readonly DownloadManager _manager;
    private readonly Action _persist;
    private readonly bool _isPrivate;
    private readonly TorrentSettings _global;
    private readonly TorrentPerTorrentOverrides _original;
    private readonly TorrentPerTorrentOverrides _working;

    // Inputs (kept in code so RefreshStates can read them)
    private TextBox _uploadInput = null!;
    private TextBox _downloadInput = null!;
    private TextBox _maxPeersInput = null!;
    private ComboBox _seedGoalCombo = null!;
    private TextBox _seedRatioInput = null!;
    private TextBox _seedTimeInput = null!;
    private TextBox _trackersAddInput = null!;
    private TextBox _trackersExcludeInput = null!;
    private TextBox _fileSelectionInput = null!;
    private ComboBox _previewCombo = null!;
    private ComboBox _deleteUnselectedCombo = null!;
    private ComboBox _peerExchangeCombo = null!;
    private ComboBox _localPeerDiscoveryCombo = null!;

    private readonly Dictionary<string, TextBlock> _stateTexts = new();
    private readonly Dictionary<string, Button> _resetButtons = new();
    private readonly HashSet<string> _lockedKeys = new();

    private bool _suppress;

    // Human-readable summary of what the Save applied; the owner reads this
    // after ShowDialog() returns to update the status bar.
    public string ApplySummary { get; private set; } = string.Empty;

    public TorrentOverridesDialog(DownloadRow row, DownloadManager manager, AppSettings settings, Action persist)
    {
        InitializeComponent();
        _row = row ?? throw new ArgumentNullException(nameof(row));
        _manager = manager ?? throw new ArgumentNullException(nameof(manager));
        _persist = persist;
        _isPrivate = row.TorrentIsPrivate;
        _global = settings?.Torrents ?? throw new ArgumentNullException(nameof(settings));
        _original = row.TorrentOverrides?.Clone() ?? new TorrentPerTorrentOverrides();
        _working = row.TorrentOverrides?.Clone() ?? new TorrentPerTorrentOverrides();
        if (_isPrivate)
        {
            // Defense in depth: never display or honor tracker overrides for
            // private torrents, even if a stale store carried them.
            _working.AdditionalTrackers = null;
            _working.ExcludedTrackers = null;
            _working.EnablePeerExchange = null;
            _working.EnableLocalPeerDiscovery = null;
        }

        HeaderText.Text = string.IsNullOrWhiteSpace(row.FileNameText) ? row.Url : row.FileNameText;
        if (_isPrivate)
        {
            PrivateBadge.Visibility = Visibility.Visible;
            PrivateNoteText.Visibility = Visibility.Visible;
        }

        BuildRows();
        SeedControlsFromOverrides();
        RefreshStates();
        Loaded += (_, _) => _uploadInput.Focus();
    }

    private string GlobalSeedGoalText()
    {
        var s = _global;
        var usePrivateSeed = _isPrivate && s.PrivateSeedGoal != s.SeedGoal
            && s.PrivateSeedGoal == TorrentSeedGoalMode.UntilRatio;
        var mode = usePrivateSeed ? s.PrivateSeedGoal : s.SeedGoal;
        var ratio = usePrivateSeed ? s.PrivateSeedRatio : s.SeedRatio;
        var time = s.SeedTimeMinutes;
        return FormatSeedGoal(mode, ratio, time);
    }

    private static string FormatSeedGoal(TorrentSeedGoalMode mode, double ratio, double time)
        => mode switch
        {
            TorrentSeedGoalMode.NoSeed => "Don't seed",
            TorrentSeedGoalMode.UntilRatio => $"Ratio {ratio.ToString("0.##", CultureInfo.InvariantCulture)}",
            TorrentSeedGoalMode.ForMinutes => $"{time.ToString("0.##", CultureInfo.InvariantCulture)} min",
            TorrentSeedGoalMode.RatioOrMinutes => $"Ratio {ratio.ToString("0.##", CultureInfo.InvariantCulture)} or {time.ToString("0.##", CultureInfo.InvariantCulture)} min",
            TorrentSeedGoalMode.UntilStopped => "Until I stop it",
            _ => "Don't seed"
        };

    private string SeedGoalSourceSuffix() => _isPrivate ? " (private global)" : "";

    private static string FormatKiB(long bytes)
        => bytes <= 0 ? "Unlimited" : $"{(bytes / 1024.0).ToString("0.##", CultureInfo.InvariantCulture)} KiB/s";

    private static string FormatTrackersGlobal(TorrentSettings s)
    {
        var fallback = (s.FallbackTrackers ?? string.Empty)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Length;
        var excluded = (s.ExcludedTrackers ?? string.Empty)
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Length;
        if (fallback == 0 && excluded == 0) return "Global: none";
        var parts = new List<string>();
        if (fallback > 0) parts.Add($"{fallback} fallback");
        if (excluded > 0) parts.Add($"{excluded} excluded");
        return $"Global: {string.Join(", ", parts)}";
    }

    private string GlobalFileSelectionText()
    {
        // For select-file the "global" value is what the torrent was added
        // with (row.TorrentFileSelection); null/empty = all files.
        return _row.TorrentFileSelection is { Length: > 0 } sel
            ? $"Global: Files {string.Join(",", sel.OrderBy(i => i))}"
            : "Global: All files";
    }

    // ------------------------------------------------------------------
    // Row construction (10 slots; deterministic AutomationIds)
    // ------------------------------------------------------------------

    private void BuildRows()
    {
        AddTextRow(KeyUpload, "Upload limit",
            "KiB per second • Live", unitLabel: "KiB/s",
            () => _global.PerTorrentUploadLimitBytes > 0
                ? $"Global: {FormatKiB(_global.PerTorrentUploadLimitBytes)}"
                : "Global: Unlimited",
            placeholder: "inherit",
            out _uploadInput, inputName: "OverrideInput_UploadLimit");

        AddTextRow(KeyDownload, "Download limit",
            "KiB per second • Live", unitLabel: "KiB/s",
            () => _global.PerTorrentDownloadLimitBytes > 0
                ? $"Global: {FormatKiB(_global.PerTorrentDownloadLimitBytes)}"
                : "Global: Unlimited",
            placeholder: "inherit",
            out _downloadInput, inputName: "OverrideInput_DownloadLimit");

        AddTextRow(KeyMaxPeers, "Max peers",
            "BitTorrent peers for this torrent • Live", unitLabel: null,
            () => $"Global: {_global.MaxPeersPerTorrent}",
            placeholder: "inherit",
            out _maxPeersInput, inputName: "OverrideInput_MaxPeers");

        AddSeedGoalRow();
        AddTrackersRow();
        AddFileSelectionRow();
        AddTriRow(KeyPreviewPriority, "Preview priority",
            "head=1M,tail=1M piece prioritization • Restarts torrent",
            () => "Global: Off",
            out _previewCombo, inputName: "OverrideInput_PreviewPriority");
        AddTriRow(KeyDeleteUnselected, "Delete unselected files when finished",
            "bt-remove-unselected-file • Live (guarded, off by default)",
            () => "Global: Off",
            out _deleteUnselectedCombo, inputName: "OverrideInput_DeleteUnselectedFiles");
        AddTriRow(KeyPeerExchange, "Peer exchange (PEX)",
            "enable-peer-exchange • Restarts torrent • public torrents only",
            () => _global.EnablePeerExchange ? "Global: On" : "Global: Off",
            out _peerExchangeCombo, inputName: "OverrideInput_PeerExchange", locked: _isPrivate);
        AddTriRow(KeyLocalPeerDiscovery, "Local peer discovery (LPD)",
            "bt-enable-lpd • Restarts torrent • public torrents only",
            () => _global.EnableLocalPeerDiscovery ? "Global: On" : "Global: Off",
            out _localPeerDiscoveryCombo, inputName: "OverrideInput_LocalPeerDiscovery", locked: _isPrivate);
    }

    private TextBlock NewStateText(string key)
    {
        var t = new TextBlock
        {
            FontSize = 11.5,
            TextAlignment = TextAlignment.Right,
            TextWrapping = TextWrapping.Wrap
        };
        t.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
        System.Windows.Automation.AutomationProperties.SetAutomationId(t, "OverrideState_" + key);
        System.Windows.Automation.AutomationProperties.SetName(t, "Override state " + key);
        _stateTexts[key] = t;
        return t;
    }

    private Button NewResetButton(string key, string name)
    {
        var b = new Button
        {
            Content = "Reset to global",
            Background = null,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            FontSize = 11.5,
            Cursor = System.Windows.Input.Cursors.Hand,
            Margin = new Thickness(0, 2, 0, 0),
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        b.SetResourceReference(Control.ForegroundProperty, "InvertedTextSecondaryBrush");
        System.Windows.Automation.AutomationProperties.SetAutomationId(b, "OverrideReset_" + key);
        System.Windows.Automation.AutomationProperties.SetName(b, "Reset " + name + " to global");
        b.Click += (_, _) => OnResetSlot(key);
        _resetButtons[key] = b;
        return b;
    }

    private Grid NewRowShell(string key, string label, string help, bool locked, out StackPanel statePanel)
    {
        var grid = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(215) });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var labelText = new TextBlock
        {
            Text = label,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            TextWrapping = TextWrapping.Wrap
        };
        labelText.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextPrimaryBrush");
        left.Children.Add(labelText);
        if (!string.IsNullOrWhiteSpace(help))
        {
            var helpText = new TextBlock
            {
                Text = help,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            helpText.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
            left.Children.Add(helpText);
        }
        grid.Children.Add(left);

        statePanel = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Width = 210
        };
        if (locked)
        {
            // Spec (page 14): "Locked shows why ('Private torrent')."
            var lockedText = new TextBlock
            {
                Text = "Locked — Private torrent",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                TextAlignment = TextAlignment.Right,
                TextWrapping = TextWrapping.Wrap
            };
            lockedText.SetResourceReference(TextBlock.ForegroundProperty, "AmberBrush");
            System.Windows.Automation.AutomationProperties.SetAutomationId(lockedText, "OverrideLocked_" + key);
            System.Windows.Automation.AutomationProperties.SetName(lockedText, "Locked - Private torrent");
            statePanel.Children.Add(lockedText);
            _lockedKeys.Add(key);
        }
        else
        {
            statePanel.Children.Add(NewStateText(key));
            statePanel.Children.Add(NewResetButton(key, label));
        }
        Grid.SetColumn(statePanel, 2);
        grid.Children.Add(statePanel);
        RowsHost.Children.Add(grid);
        return grid;
    }

    private void AttachInput(Grid rowShell, FrameworkElement input, bool locked)
    {
        input.IsEnabled = !locked;
        input.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(input, 1);
        input.Margin = new Thickness(10, 0, 10, 0);
        input.VerticalAlignment = VerticalAlignment.Center;
        rowShell.Children.Add(input);
    }

    private static TextBlock HelperText(string text, double marginTop = 3)
    {
        var block = new TextBlock
        {
            Text = text,
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, marginTop, 0, 0)
        };
        block.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
        return block;
    }

    private void AddTextRow(string key, string label, string help, string? unitLabel,
        Func<string> globalText, string placeholder, out TextBox input, string inputName)
    {
        var shell = NewRowShell(key, label, help, locked: false, out _);
        if (unitLabel is null)
        {
            input = new TextBox { MinHeight = 26 };
            System.Windows.Automation.AutomationProperties.SetAutomationId(input, inputName);
            System.Windows.Automation.AutomationProperties.SetName(input, label);
        }
        else
        {
            var panel = new Grid();
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            panel.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            input = new TextBox { MinHeight = 26 };
            System.Windows.Automation.AutomationProperties.SetAutomationId(input, inputName);
            System.Windows.Automation.AutomationProperties.SetName(input, label);
            panel.Children.Add(input);
            var suffix = new TextBlock
            {
                Text = unitLabel,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 11.5,
                Margin = new Thickness(6, 0, 0, 0)
            };
            suffix.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
            Grid.SetColumn(suffix, 1);
            panel.Children.Add(suffix);
            AttachInput(shell, panel, locked: false);
            input.TextChanged += (_, _) => RefreshStates();
            return;
        }
        AttachInput(shell, input, locked: false);
        input.TextChanged += (_, _) => RefreshStates();
    }

    private void AddSeedGoalRow()
    {
        var locked = false; // seeding goal is never locked (not private-tracker scope)
        var shell = NewRowShell(KeySeedGoal, "Seeding goal",
            "aria2 seed-time / seed-ratio • Restarts torrent", locked: locked, out _);

        var panel = new StackPanel();
        _seedGoalCombo = new ComboBox
        {
            MinHeight = 26,
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 280
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_seedGoalCombo, "OverrideInput_SeedGoal");
        System.Windows.Automation.AutomationProperties.SetName(_seedGoalCombo, "Seeding goal");
        foreach (var (content, tag) in new[]
        {
            ("Inherit (global)", "inherit"),
            ("Don't seed", "none"),
            ("Seed until ratio", "ratio"),
            ("Seed for a fixed time", "time"),
            ("Seed until ratio or time", "both"),
            ("Until I stop it", "until-stop"),
        })
        {
            _seedGoalCombo.Items.Add(new ComboBoxItem { Content = content, Tag = tag });
        }
        _seedGoalCombo.SelectionChanged += (_, _) =>
        {
            UpdateSeedInputsEnabled();
            RefreshStates();
        };
        panel.Children.Add(_seedGoalCombo);

        var nums = new Grid { Margin = new Thickness(0, 6, 0, 0) };
        nums.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        nums.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        nums.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var ratioPanel = new StackPanel();
        ratioPanel.Children.Add(HelperText("Seed ratio", marginTop: 0));
        _seedRatioInput = new TextBox { MinHeight = 24 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_seedRatioInput, "OverrideInput_SeedRatio");
        System.Windows.Automation.AutomationProperties.SetName(_seedRatioInput, "Seed ratio");
        _seedRatioInput.TextChanged += (_, _) => RefreshStates();
        ratioPanel.Children.Add(_seedRatioInput);
        nums.Children.Add(ratioPanel);

        var timePanel = new StackPanel();
        Grid.SetColumn(timePanel, 2);
        timePanel.Children.Add(HelperText("Seed time (minutes)", marginTop: 0));
        _seedTimeInput = new TextBox { MinHeight = 24 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_seedTimeInput, "OverrideInput_SeedTime");
        System.Windows.Automation.AutomationProperties.SetName(_seedTimeInput, "Seed time (minutes)");
        _seedTimeInput.TextChanged += (_, _) => RefreshStates();
        timePanel.Children.Add(_seedTimeInput);
        nums.Children.Add(timePanel);
        panel.Children.Add(nums);

        AttachInput(shell, panel, locked: false);
    }

    private void AddTrackersRow()
    {
        var shell = NewRowShell(KeyTrackers, "Fallback / excluded trackers",
            "bt-tracker / bt-exclude-tracker • Restarts torrent • public torrents only",
            locked: _isPrivate, out _);

        var panel = new StackPanel();
        _trackersAddInput = new TextBox
        {
            AcceptsReturn = true,
            MinHeight = 56,
            MaxHeight = 90,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_trackersAddInput, "OverrideInput_Trackers");
        System.Windows.Automation.AutomationProperties.SetName(_trackersAddInput, "Fallback trackers (one per line)");
        _trackersAddInput.TextChanged += (_, _) => RefreshStates();
        panel.Children.Add(_trackersAddInput);
        panel.Children.Add(HelperText("Fallback trackers — one per line (public torrents)"));

        _trackersExcludeInput = new TextBox
        {
            AcceptsReturn = false,
            MinHeight = 26
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_trackersExcludeInput, "OverrideInput_ExcludedTrackers");
        System.Windows.Automation.AutomationProperties.SetName(_trackersExcludeInput, "Excluded trackers (one per line)");
        _trackersExcludeInput.TextChanged += (_, _) => RefreshStates();
        panel.Children.Add(_trackersExcludeInput);
        panel.Children.Add(HelperText("Excluded trackers — one per line"));

        AttachInput(shell, panel, locked: _isPrivate);
    }

    private void AddFileSelectionRow()
    {
        var shell = NewRowShell(KeyFileSelection, "File selection",
            "select-file • Restarts torrent • at least one file", locked: false, out _);
        var panel = new StackPanel();
        _fileSelectionInput = new TextBox { MinHeight = 26 };
        System.Windows.Automation.AutomationProperties.SetAutomationId(_fileSelectionInput, "OverrideInput_FileSelection");
        System.Windows.Automation.AutomationProperties.SetName(_fileSelectionInput, "File selection (1-based, comma-separated)");
        _fileSelectionInput.TextChanged += (_, _) => RefreshStates();
        panel.Children.Add(_fileSelectionInput);
        panel.Children.Add(HelperText("1-based file indices, e.g. 1,2,4. Leave empty for all files."));
        AttachInput(shell, panel, locked: false);
    }

    private void AddTriRow(string key, string label, string help, Func<string> globalText,
        out ComboBox combo, string inputName, bool locked = false)
    {
        var shell = NewRowShell(key, label, help, locked: locked, out _);
        combo = new ComboBox
        {
            MinHeight = 26,
            Width = 180,
            HorizontalAlignment = HorizontalAlignment.Left
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(combo, inputName);
        System.Windows.Automation.AutomationProperties.SetName(combo, label);
        combo.Items.Add(new ComboBoxItem { Content = "Inherit (global)", Tag = "inherit" });
        combo.Items.Add(new ComboBoxItem { Content = "On", Tag = "on" });
        combo.Items.Add(new ComboBoxItem { Content = "Off", Tag = "off" });
        combo.SelectionChanged += (_, _) => RefreshStates();
        AttachInput(shell, combo, locked: locked);
    }

    // ------------------------------------------------------------------
    // Control <-> model sync
    // ------------------------------------------------------------------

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

    private static List<int>? ParseIndices(string text)
    {
        var parts = text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = new List<int>();
        foreach (var p in parts)
        {
            if (!int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx) || idx < 1)
                return null;
            if (!result.Contains(idx)) result.Add(idx);
        }
        return result;
    }

    private string SeedGoalSelectionTag()
        => (_seedGoalCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "inherit";

    private void SeedControlsFromOverrides()
    {
        _suppress = true;
        try
        {
            if (_working.UploadLimitBytes is { } up)
                _uploadInput.Text = ((double)up / 1024.0).ToString("0.##", CultureInfo.InvariantCulture);
            if (_working.DownloadLimitBytes is { } down)
                _downloadInput.Text = ((double)down / 1024.0).ToString("0.##", CultureInfo.InvariantCulture);
            if (_working.MaxPeers is { } peers)
                _maxPeersInput.Text = peers.ToString(CultureInfo.InvariantCulture);

            SelectByTag(_seedGoalCombo, _working.SeedGoal switch
            {
                null => "inherit",
                TorrentSeedGoalMode.NoSeed => "none",
                TorrentSeedGoalMode.UntilRatio => "ratio",
                TorrentSeedGoalMode.ForMinutes => "time",
                TorrentSeedGoalMode.RatioOrMinutes => "both",
                TorrentSeedGoalMode.UntilStopped => "until-stop",
                _ => "inherit"
            });
            if (_working.SeedRatio is { } ratio)
                _seedRatioInput.Text = ratio.ToString("0.##", CultureInfo.InvariantCulture);
            if (_working.SeedTimeMinutes is { } time)
                _seedTimeInput.Text = time.ToString("0.##", CultureInfo.InvariantCulture);
            UpdateSeedInputsEnabled();

            if (_working.AdditionalTrackers is { } add)
                _trackersAddInput.Text = string.Join(Environment.NewLine, add);
            if (_working.ExcludedTrackers is { } excl)
                _trackersExcludeInput.Text = string.Join(Environment.NewLine, excl);

            if (_working.SelectedFileIndices is { Count: > 0 } sel)
                _fileSelectionInput.Text = string.Join(",", sel);

            SelectByTag(_previewCombo, _working.PreviewPriority switch
            {
                null => "inherit",
                true => "on",
                false => "off"
            });
            SelectByTag(_deleteUnselectedCombo, _working.DeleteUnselectedFiles switch
            {
                null => "inherit",
                true => "on",
                false => "off"
            });
            SelectByTag(_peerExchangeCombo, _working.EnablePeerExchange switch
            {
                null => "inherit",
                true => "on",
                false => "off"
            });
            SelectByTag(_localPeerDiscoveryCombo, _working.EnableLocalPeerDiscovery switch
            {
                null => "inherit",
                true => "on",
                false => "off"
            });
        }
        finally
        {
            _suppress = false;
        }
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (Equals(item.Tag, tag))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        combo.SelectedIndex = 0;
    }

    private static string? TriTag(ComboBox combo)
        => (combo.SelectedItem as ComboBoxItem)?.Tag as string;

    private void UpdateSeedInputsEnabled()
    {
        var tag = SeedGoalSelectionTag();
        _seedRatioInput.IsEnabled = tag is "ratio" or "both";
        _seedTimeInput.IsEnabled = tag is "time" or "both";
    }

    private void RefreshStates()
    {
        if (_suppress) return;
        _suppress = true;
        try
        {
            SyncFromControls(throwOnError: false);
            foreach (var key in AllSlotKeys)
            {
                if (_lockedKeys.Contains(key)) continue; // locked rows keep their lock caption
                var stateText = _stateTexts[key];
                var reset = _resetButtons[key];
                var state = _working.Classify(keyToSlot(key), _isPrivate);
                if (state == OverrideSlotState.Set)
                {
                    stateText.Text = $"● Set: {SetValueText(key)}";
                    System.Windows.Automation.AutomationProperties.SetName(stateText, stateText.Text);
                    stateText.SetResourceReference(TextBlock.ForegroundProperty, "EmeraldBrush");
                    reset.Visibility = Visibility.Visible;
                }
                else
                {
                    stateText.Text = GlobalStateText(key);
                    System.Windows.Automation.AutomationProperties.SetName(stateText, stateText.Text);
                    stateText.SetResourceReference(TextBlock.ForegroundProperty, "InvertedTextMutedBrush");
                    reset.Visibility = Visibility.Collapsed;
                }
            }
        }
        finally
        {
            _suppress = false;
        }
    }

    private string SetValueText(string key) => key switch
    {
        KeyUpload => FormatKiB(_working.UploadLimitBytes ?? 0),
        KeyDownload => FormatKiB(_working.DownloadLimitBytes ?? 0),
        KeyMaxPeers => _working.MaxPeers?.ToString(CultureInfo.InvariantCulture) ?? "",
        KeySeedGoal => FormatSeedGoal(_working.SeedGoal ?? TorrentSeedGoalMode.NoSeed,
            _working.SeedRatio ?? 0, _working.SeedTimeMinutes ?? 0),
        KeyTrackers => $"{_working.AdditionalTrackers?.Count ?? 0} fallback, {_working.ExcludedTrackers?.Count ?? 0} excluded",
        KeyFileSelection => _working.SelectedFileIndices is { Count: > 0 } sel
            ? $"Files {string.Join(",", sel)}"
            : "",
        KeyPreviewPriority => _working.PreviewPriority == true ? "On" : "Off",
        KeyDeleteUnselected => _working.DeleteUnselectedFiles == true ? "On" : "Off",
        KeyPeerExchange => _working.EnablePeerExchange == true ? "On" : "Off",
        KeyLocalPeerDiscovery => _working.EnableLocalPeerDiscovery == true ? "On" : "Off",
        _ => ""
    };

    private string GlobalStateText(string key) => key switch
    {
        KeyUpload => _global.PerTorrentUploadLimitBytes > 0
            ? $"Global: {FormatKiB(_global.PerTorrentUploadLimitBytes)}"
            : "Global: Unlimited",
        KeyDownload => _global.PerTorrentDownloadLimitBytes > 0
            ? $"Global: {FormatKiB(_global.PerTorrentDownloadLimitBytes)}"
            : "Global: Unlimited",
        KeyMaxPeers => $"Global: {_global.MaxPeersPerTorrent}",
        KeySeedGoal => $"Global: {GlobalSeedGoalText()}{SeedGoalSourceSuffix()}",
        KeyTrackers => FormatTrackersGlobal(_global),
        KeyFileSelection => GlobalFileSelectionText(),
        KeyPreviewPriority => "Global: Off",
        KeyDeleteUnselected => "Global: Off",
        KeyPeerExchange => _global.EnablePeerExchange ? "Global: On" : "Global: Off",
        KeyLocalPeerDiscovery => _global.EnableLocalPeerDiscovery ? "Global: On" : "Global: Off",
        _ => "Global"
    };

    private static TorrentOverrideSlot keyToSlot(string key) => key switch
    {
        KeyUpload => TorrentOverrideSlot.UploadLimit,
        KeyDownload => TorrentOverrideSlot.DownloadLimit,
        KeyMaxPeers => TorrentOverrideSlot.MaxPeers,
        KeySeedGoal => TorrentOverrideSlot.SeedGoal,
        KeyTrackers => TorrentOverrideSlot.Trackers,
        KeyFileSelection => TorrentOverrideSlot.FileSelection,
        KeyPreviewPriority => TorrentOverrideSlot.PreviewPriority,
        KeyDeleteUnselected => TorrentOverrideSlot.DeleteUnselectedFiles,
        KeyPeerExchange => TorrentOverrideSlot.PeerExchange,
        KeyLocalPeerDiscovery => TorrentOverrideSlot.LocalPeerDiscovery,
        _ => TorrentOverrideSlot.UploadLimit
    };

    private void OnResetSlot(string key)
    {
        switch (key)
        {
            case KeyUpload: _working.UploadLimitBytes = null; _uploadInput.Text = string.Empty; break;
            case KeyDownload: _working.DownloadLimitBytes = null; _downloadInput.Text = string.Empty; break;
            case KeyMaxPeers: _working.MaxPeers = null; _maxPeersInput.Text = string.Empty; break;
            case KeySeedGoal:
                _working.SeedGoal = null; _working.SeedRatio = null; _working.SeedTimeMinutes = null;
                _suppress = true;
                try { SelectByTag(_seedGoalCombo, "inherit"); _seedRatioInput.Text = string.Empty; _seedTimeInput.Text = string.Empty; }
                finally { _suppress = false; }
                UpdateSeedInputsEnabled();
                break;
            case KeyTrackers:
                _working.AdditionalTrackers = null; _working.ExcludedTrackers = null;
                _trackersAddInput.Text = string.Empty; _trackersExcludeInput.Text = string.Empty;
                break;
            case KeyFileSelection: _working.SelectedFileIndices = null; _fileSelectionInput.Text = string.Empty; break;
            case KeyPreviewPriority:
                _working.PreviewPriority = null;
                _suppress = true; try { SelectByTag(_previewCombo, "inherit"); } finally { _suppress = false; }
                break;
            case KeyDeleteUnselected:
                _working.DeleteUnselectedFiles = null;
                _suppress = true; try { SelectByTag(_deleteUnselectedCombo, "inherit"); } finally { _suppress = false; }
                break;
            case KeyPeerExchange:
                _working.EnablePeerExchange = null;
                _suppress = true; try { SelectByTag(_peerExchangeCombo, "inherit"); } finally { _suppress = false; }
                break;
            case KeyLocalPeerDiscovery:
                _working.EnableLocalPeerDiscovery = null;
                _suppress = true; try { SelectByTag(_localPeerDiscoveryCombo, "inherit"); } finally { _suppress = false; }
                break;
        }
        RefreshStates();
    }

    // Reads every control into _working. Returns false and sets ErrorLine when
    // a field is set but invalid (throwOnError=true used by Save; false for
    // the live refresh path, which is tolerant).
    private bool SyncFromControls(bool throwOnError)
    {
        var error = (string?)null;
        bool fail(FrameworkElement target)
        {
            if (throwOnError)
            {
                ErrorLine.Text = error;
                ErrorLine.Visibility = Visibility.Visible;
                target.Focus();
                return false;
            }
            return true; // tolerate during live refresh
        }

        _working.UploadLimitBytes = string.IsNullOrWhiteSpace(_uploadInput.Text) ? null : ParseKiB(_uploadInput.Text);
        if (_working.UploadLimitBytes is null && !string.IsNullOrWhiteSpace(_uploadInput.Text))
        {
            error = "Upload limit must be a non-negative number of KiB per second (0 = unlimited).";
            return fail(_uploadInput);
        }

        _working.DownloadLimitBytes = string.IsNullOrWhiteSpace(_downloadInput.Text) ? null : ParseKiB(_downloadInput.Text);
        if (_working.DownloadLimitBytes is null && !string.IsNullOrWhiteSpace(_downloadInput.Text))
        {
            error = "Download limit must be a non-negative number of KiB per second (0 = unlimited).";
            return fail(_downloadInput);
        }

        _working.MaxPeers = string.IsNullOrWhiteSpace(_maxPeersInput.Text) ? null : ParsePeers(_maxPeersInput.Text);
        if (_working.MaxPeers is null && !string.IsNullOrWhiteSpace(_maxPeersInput.Text))
        {
            error = "Max peers must be a whole number of at least 1.";
            return fail(_maxPeersInput);
        }

        var seedTag = SeedGoalSelectionTag();
        switch (seedTag)
        {
            case "inherit":
                _working.SeedGoal = null; _working.SeedRatio = null; _working.SeedTimeMinutes = null;
                break;
            case "none":
                _working.SeedGoal = TorrentSeedGoalMode.NoSeed; _working.SeedRatio = null; _working.SeedTimeMinutes = null;
                break;
            case "ratio":
            case "both":
            {
                var ratio = ParseInvariantDouble(_seedRatioInput.Text);
                if (ratio is null || ratio <= 0)
                {
                    error = "Seed ratio must be a positive number (e.g. 1.5).";
                    return fail(_seedRatioInput);
                }
                _working.SeedRatio = ratio;
                if (seedTag == "ratio")
                {
                    _working.SeedGoal = TorrentSeedGoalMode.UntilRatio;
                    _working.SeedTimeMinutes = null;
                }
                else
                {
                    _working.SeedGoal = TorrentSeedGoalMode.RatioOrMinutes;
                    var bothTime = ParseInvariantDouble(_seedTimeInput.Text);
                    if (bothTime is null || bothTime <= 0)
                    {
                        error = "Seed time must be a positive number of minutes.";
                        return fail(_seedTimeInput);
                    }
                    _working.SeedTimeMinutes = bothTime;
                }
                break;
            }
            case "time":
            {
                var time = ParseInvariantDouble(_seedTimeInput.Text);
                if (time is null || time <= 0)
                {
                    error = "Seed time must be a positive number of minutes.";
                    return fail(_seedTimeInput);
                }
                _working.SeedTimeMinutes = time;
                _working.SeedRatio = null;
                _working.SeedGoal = TorrentSeedGoalMode.ForMinutes;
                break;
            }
            case "until-stop":
                _working.SeedGoal = TorrentSeedGoalMode.UntilStopped; _working.SeedRatio = null; _working.SeedTimeMinutes = null;
                break;
        }

        if (_isPrivate)
        {
            // Private invariant: the tracker slots are Locked; keep them clear.
            _working.AdditionalTrackers = null;
            _working.ExcludedTrackers = null;
            _working.EnablePeerExchange = null;
            _working.EnableLocalPeerDiscovery = null;
        }
        else
        {
            var add = ParseLines(_trackersAddInput.Text);
            var excl = ParseLines(_trackersExcludeInput.Text);
            _working.AdditionalTrackers = add.Count > 0 ? add : null;
            _working.ExcludedTrackers = excl.Count > 0 ? excl : null;
        }

        if (string.IsNullOrWhiteSpace(_fileSelectionInput.Text))
        {
            _working.SelectedFileIndices = null;
        }
        else
        {
            var indices = ParseIndices(_fileSelectionInput.Text);
            if (indices is null || indices.Count == 0)
            {
                error = "File selection must be 1-based comma-separated file indices (e.g. 1,2,4); at least one file.";
                return fail(_fileSelectionInput);
            }
            _working.SelectedFileIndices = indices;
        }

        _working.PreviewPriority = TriTag(_previewCombo) switch
        {
            "on" => true,
            "off" => false,
            _ => null
        };
        _working.DeleteUnselectedFiles = TriTag(_deleteUnselectedCombo) switch
        {
            "on" => true,
            "off" => false,
            _ => null
        };
        _working.EnablePeerExchange = TriTag(_peerExchangeCombo) switch
        {
            "on" => true,
            "off" => false,
            _ => null
        };
        _working.EnableLocalPeerDiscovery = TriTag(_localPeerDiscoveryCombo) switch
        {
            "on" => true,
            "off" => false,
            _ => null
        };
        if (_isPrivate)
        {
            // Private invariant: discovery overrides are Locked; keep them clear.
            _working.EnablePeerExchange = null;
            _working.EnableLocalPeerDiscovery = null;
        }

        if (throwOnError)
        {
            ErrorLine.Visibility = Visibility.Collapsed;
        }
        return true;
    }

    // ------------------------------------------------------------------
    // Save: scope-aware apply
    // ------------------------------------------------------------------

    private async void OnSave(object sender, RoutedEventArgs e)
    {
        if (!SyncFromControls(throwOnError: true)) return;

        // AT-13: arming delete-unselected requires the full guard.
        if (_working.DeleteUnselectedFiles == true && _original.DeleteUnselectedFiles != true)
        {
            if (!ConfirmDeleteUnselected())
            {
                // User declined (or guard refused): revert the slot so we do
                // not silently persist it, then keep the dialog open.
                _working.DeleteUnselectedFiles = _original.DeleteUnselectedFiles;
                _suppress = true;
                try { SelectByTag(_deleteUnselectedCombo, _original.DeleteUnselectedFiles switch { true => "on", false => "off", _ => "inherit" }); }
                finally { _suppress = false; }
                RefreshStates();
                return;
            }
        }

        var restartNeeded = RestartScopeChanged();
        var liveNeeded = LiveScopeChanged();

        _row.TorrentOverrides = _working.HasAnySetSlot() ? _working : null;
        _persist?.Invoke();

        var summaries = new List<string>();
        if (liveNeeded)
        {
            try { summaries.Add(await _manager.ApplyPerTorrentLivePushAsync(_row).ConfigureAwait(true)); }
            catch (Exception ex) { summaries.Add($"live push failed: {ex.Message}"); }
        }
        if (restartNeeded && _row.State is DownloadState.Running or DownloadState.Seeding)
        {
            try { summaries.Add(await _manager.RestartTorrentRowAsync(_row, "per-torrent overrides saved").ConfigureAwait(true)); }
            catch (Exception ex) { summaries.Add($"reconnect failed: {ex.Message}"); }
        }
        else if (restartNeeded)
        {
            summaries.Add("restart-scope overrides saved; they apply on the next start of this torrent");
        }

        var result = summaries.Count > 0 ? string.Join(" • ", summaries) : "overrides saved";
        ApplySummary = result;
        DialogResult = true;
        Close();
    }

    private bool LiveScopeChanged()
        => !Equals(_original.UploadLimitBytes, _working.UploadLimitBytes)
        || !Equals(_original.DownloadLimitBytes, _working.DownloadLimitBytes)
        || !Equals(_original.MaxPeers, _working.MaxPeers)
        || !Equals(_original.DeleteUnselectedFiles, _working.DeleteUnselectedFiles)
        || (_original.DeleteUnselectedFiles is null) != (_working.DeleteUnselectedFiles is null);

    private bool RestartScopeChanged()
        => !Equals(_original.SeedGoal, _working.SeedGoal)
        || !Equals(_original.SeedRatio, _working.SeedRatio)
        || !Equals(_original.SeedTimeMinutes, _working.SeedTimeMinutes)
        || !SequenceEqualNullSafe(_original.AdditionalTrackers, _working.AdditionalTrackers)
        || !SequenceEqualNullSafe(_original.ExcludedTrackers, _working.ExcludedTrackers)
        || !SequenceEqualNullSafe(_original.SelectedFileIndices, _working.SelectedFileIndices)
        || !Equals(_original.PreviewPriority, _working.PreviewPriority)
        || !Equals(_original.EnablePeerExchange, _working.EnablePeerExchange)
        || !Equals(_original.EnableLocalPeerDiscovery, _working.EnableLocalPeerDiscovery);

    private static bool SequenceEqualNullSafe<T>(List<T>? a, List<T>? b)
    {
        if (a is null && b is null) return true;
        if (a is null || b is null) return false;
        return a.SequenceEqual(b);
    }

    private bool ConfirmDeleteUnselected()
    {
        var all = _row.TorrentAllFiles?
            .Select(f => new TorrentFileInfo { Index = f.Index, Path = f.Path, Length = Math.Max(f.Length, 0) })
            .ToList();
        if (all is null || all.Count == 0)
        {
            ShowError("The torrent file list is unknown; the destructive option cannot be verified (fail-closed). It stays off.");
            return false;
        }
        var jobDir = Path.GetDirectoryName(_row.TargetPath) ?? _row.TargetPath;
        if (all.Count > 1 && string.IsNullOrWhiteSpace(_row.TorrentRootFolder))
        {
            ShowError("This torrent's root folder was not persisted; cannot safely verify target paths. The option stays off.");
            return false;
        }
        var effectiveRoot = all.Count > 1 ? Path.Combine(jobDir, _row.TorrentRootFolder) : jobDir;
        List<int> selected;
        if (_working.SelectedFileIndices is { Count: > 0 } workingSel) selected = workingSel;
        else if (_row.TorrentFileSelection is { Length: > 0 } rowSel) selected = rowSel.ToList();
        else selected = new List<int>();
        var guard = TorrentUnselectedFileGuard.Evaluate(effectiveRoot, all, selected);
        if (!guard.Ok)
        {
            ShowError(guard.Diagnostic ?? "The destructive option was refused for this torrent.");
            return false;
        }
        if (guard.UnselectedCount == 0)
        {
            // Nothing unselected to delete; nothing to confirm.
            return true;
        }

        var sizeText = FormatSize(guard.UnselectedBytes);
        var answer = MessageBox.Show(this,
            Strings.Format("delete-unselected-files-confirm-simple",
                TorrentWarningCopyHelper.FormatDeleteUnselectedFilesWarning(guard.UnselectedCount, sizeText)),
            Strings.Get("delete-unselected-files-title"),
            MessageBoxButton.OKCancel,
            MessageBoxImage.Warning,
            MessageBoxResult.Cancel);
        return answer == MessageBoxResult.OK;
    }

    private void ShowError(string message)
    {
        ErrorLine.Text = message;
        ErrorLine.Visibility = Visibility.Visible;
        _deleteUnselectedCombo.Focus();
    }

    private static string FormatSize(long bytes)
    {
        string[] units = { "B", "KiB", "MiB", "GiB", "TiB" };
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.##} {units[unit]}";
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
