using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using ReaDM.Core.Engine;
using ReaDM.Core.PiecePriority;
using ReaDM.Shell.ViewModels;

namespace ReaDM.Shell.Views;

// TASK 0.87 (F6 / PANEL-PIECE): panel code-behind. Every engagement is a user
// gesture (toggle / mode change / percent edit); nothing is inferred. Applies
// route through the host -> service -> Gate -> shipped engine hook.
public partial class PiecePanel : Window
{
    private readonly PiecePanelViewModel _vm;
    private readonly PiecePriorityHost? _host;
    private readonly string? _gid;

    public PiecePanel(PiecePanelViewModel? vm = null, PiecePriorityHost? host = null, string? gid = null)
    {
        InitializeComponent();
        _vm = vm ?? new PiecePanelViewModel();
        _host = host;
        _gid = gid;
        DataContext = _vm;
        Refresh();
    }

    private void Refresh()
    {
        ModeCombo.SelectedIndex = (int)_vm.Mode;
        PreviewToggle.IsChecked = _vm.PreviewEngaged;
        HeadPercentBox.Text = _vm.HeadPercent.ToString(CultureInfo.InvariantCulture);
        TailPercentBox.Text = _vm.TailPercent.ToString(CultureInfo.InvariantCulture);
        PreviewReadyText.Text = _vm.PreviewReady;
        GateNoteText.Text = _vm.GateNote;
        HonestLimitsText.Text = _vm.HonestLimits;
    }

    private void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        // XAML IsSelected fires during InitializeComponent, before _vm is set.
        if (_vm is null || ModeCombo is null || ModeCombo.SelectedIndex < 0) return;
        var mode = (PieceMode)Math.Min(ModeCombo.SelectedIndex, 1); // index 2 = deferred approximation
        _vm.Mode = mode;
        if (_host is not null)
        {
            _host.SetHeadTailPercent(_vm.HeadPercent, _vm.TailPercent);
            if (!string.IsNullOrEmpty(_gid))
                _host.ApplyMode(_gid, _host.TorrentInfoProvider?.Invoke(_gid).FileSize, mode,
                    _host.TorrentInfoProvider?.Invoke(_gid).IsPrivate ?? false);
        }
    }

    private void OnPreviewChanged(object sender, RoutedEventArgs e)
    {
        if (_vm is null || PreviewToggle is null) return;
        var engaged = PreviewToggle.IsChecked == true;
        _vm.PreviewEngaged = engaged;
        if (_host is null || string.IsNullOrEmpty(_gid)) return;
        // Explicit user gesture only (R-87-17/23). Never inferred from a poll.
        if (engaged) _host.EngageAndApply(_gid, EngagementSource.PanelToggle, _vm.Mode);
        else _host.DisengageAndApply(_gid, EngagementSource.PanelToggle);
    }

    private void OnPercentChanged(object sender, TextChangedEventArgs e)
    {
        if (_vm is null || HeadPercentBox is null || TailPercentBox is null) return;
        if (!double.TryParse(HeadPercentBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var h)
            || !double.TryParse(TailPercentBox.Text, NumberStyles.Any, CultureInfo.InvariantCulture, out var t))
        {
            ValidationText.Text = "Enter numeric percentages.";
            return;
        }
        var max = _host?.Config.PercentMax ?? 25.0;
        if (h <= 0 || h > max || t <= 0 || t > max)
        {
            ValidationText.Text = $"Each percent must be in (0, {max}].";
            return;
        }
        ValidationText.Text = "";
        _vm.HeadPercent = h;
        _vm.TailPercent = t;
        _host?.SetHeadTailPercent(h, t);
    }

    private void OnRefreshPreview(object sender, RoutedEventArgs e)
    {
        // On-demand inspector read only; never folded into a background cadence.
        PreviewReadyText.Text = "Preview-ready is an estimate (on-demand bitfield or completedLength), " +
            "not a playback guarantee. No background bitfield polling is performed.";
    }
}
