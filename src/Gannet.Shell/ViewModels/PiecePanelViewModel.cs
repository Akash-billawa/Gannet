using Gannet.Core.PiecePriority;

namespace Gannet.Shell.ViewModels;

// TASK 0.87 (F6): PANEL-PIECE view model. Piece-priority mode, user-initiated
// preview engagement, tunable head/tail percent, on-demand preview-ready and
// the verbatim honest-limits disclosure. No automatic preview inference.
public sealed class PiecePanelViewModel
{
    public PieceMode Mode { get; set; } = PiecePriorityConfig.Default.DefaultMode;
    // The third selector item is not a mode (AD-87-01): it applies HeadTail
    // with raised head/tail percentages and a visible approximation label.
    public bool SequentialApproximation { get; set; }
    public bool PreviewEngaged { get; set; } = PiecePriorityConfig.Default.PreviewDefault;
    public double HeadPercent { get; set; } = PiecePriorityConfig.Default.HeadPercent;
    public double TailPercent { get; set; } = PiecePriorityConfig.Default.TailPercent;
    public string PreviewReady { get; set; } =
        "On-demand only — click Refresh to read preview-ready for this torrent.";
    public string HonestLimits => PieceFacts.HonestLimitsDisclosure + " " + PieceFacts.SequentialDeferredDisclosure;
    public string GateNote => "Mode changes are Gate-budgeted (300 s cool-down, 6/day) and restart-scope; not instant.";
}
