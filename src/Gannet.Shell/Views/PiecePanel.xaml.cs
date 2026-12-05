using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.Engine;
using Gannet.Core.PiecePriority;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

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
        ModeCombo.SelectedIndex = _vm.SequentialApproximation ? 2 : (int)_vm.Mode;
        PreviewToggle.IsChecked = _vm.PreviewEngaged;
        HeadPercentBox.Text = _vm.HeadPercent.ToString(CultureInfo.InvariantCulture);
        TailPercentBox.Text = _vm.TailPercent.ToString(CultureInfo.InvariantCulture);
        PreviewReadyText.Text = _vm.PreviewReady;
        GateNoteText.Text = _vm.GateNote;
        HonestLimitsText.Text = _vm.HonestLimits;
        UpdateSequentialNote();
    }

    // AD-87-01 / R-87-11: the third selector item is a labelled head-heavy
    // HeadTail approximation. It is never a third mode and never a strict
    // sequential claim; the saved Head/Tail fields stay untouched.
    private void UpdateSequentialNote()
    {
        if (_vm is null || SequentialApproxNote is null) return;
        if (!_vm.SequentialApproximation)
        {
            SequentialApproxNote.Text = "";
            SequentialApproxNote.Visibility = Visibility.Collapsed;
            return;
        }
        var effective = PiecePriorityEvaluator.SequentialApproximation(
            _host?.Config ?? PiecePriorityConfig.Default);
        SequentialApproxNote.Text = string.Format(CultureInfo.InvariantCulture,
            "Applied as a head-heavy HeadTail approximation: {0:0.#}% head / {1:0.#}% tail. " +
            "This is not a true sequential download; your saved Head/Tail fields are unchanged.",
            effective.HeadPercent, effective.TailPercent);
        SequentialApproxNote.Visibility = Visibility.Visible;
    }

    private void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        // XAML IsSelected fires during InitializeComponent, before _vm is set.
        if (_vm is null || ModeCombo is null || ModeCombo.SelectedIndex < 0) return;
        var selection = ModeCombo.SelectedIndex;
        var approximation = selection >= 2; // index 2 = deferred head-heavy approximation
        var mode = (PieceMode)Math.Min(selection, 1);
        _vm.Mode = mode;
        _vm.SequentialApproximation = approximation;
        UpdateSequentialNote();
        if (_host is not null)
        {
            _host.SetHeadTailPercent(_vm.HeadPercent, _vm.TailPercent);
            if (!string.IsNullOrEmpty(_gid))
            {
                var info = _host.TorrentInfoProvider?.Invoke(_gid);
                _host.ApplyMode(_gid, info?.FileSize, mode, info?.IsPrivate ?? false, approximation);
            }
        }
    }

    private void OnPreviewChanged(object sender, RoutedEventArgs e)
    {
        if (_vm is null || PreviewToggle is null) return;
        var engaged = PreviewToggle.IsChecked == true;
        _vm.PreviewEngaged = engaged;
        if (_host is null || string.IsNullOrEmpty(_gid)) return;
        // Explicit user gesture only (R-87-17/23). Never inferred from a poll.
        if (engaged)
            _host.EngageAndApply(_gid, EngagementSource.PanelToggle, _vm.Mode,
                _vm.SequentialApproximation);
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
        UpdateSequentialNote();
    }

    private void OnRefreshPreview(object sender, RoutedEventArgs e)
    {
        // On-demand inspector read only; never folded into a background cadence.
        PreviewReadyText.Text = "Preview-ready is an estimate (on-demand bitfield or completedLength), " +
            "not a playback guarantee. No background bitfield polling is performed.";
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
