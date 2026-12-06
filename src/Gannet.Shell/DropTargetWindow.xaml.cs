using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Gannet.Core.Drop;

namespace Gannet.Shell;

public partial class DropTargetWindow : Window
{
    // Visual language for the basket, per the drop-acceptance contract
    // (docs/14-drop-acceptance.md): idle / ready-to-accept / rejected /
    // blocked-pending-dialog must each look different. A muted look must
    // never mean "drop me": rejection is solid red, pending is a dim red
    // tint, acceptance is the accent border.
    private enum DropVisual { Idle, Accept, Reject, Blocked }

    private readonly MainWindow _owner;
    private readonly Brush _idleBorder;
    private readonly Brush _accentBorder;
    private readonly Brush _rejectBorder;
    private readonly Brush _blockedBorder;
    private bool _dropEnabled = true;
    private const string IdleTooltip = "Drop links or files here, or double-click to open Gannet";
    private const string AcceptTooltip = "Release to add to Gannet";
    private const string BlockedTooltip = "Finish the pending File Info dialog before dropping another item";

    public DropTargetWindow(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;
        _idleBorder = BasketBorder.BorderBrush;
        _accentBorder = FindThemeBrush("DropBasketAccentBrush", Color.FromRgb(0xFF, 0x60, 0xA5));
        _rejectBorder = FindThemeBrush("DropBasketRejectBrush", Color.FromRgb(0xF8, 0x71, 0x71));
        _blockedBorder = FindThemeBrush("DropBasketBlockedBrush", Color.FromArgb(0x33, 0xEF, 0x44, 0x44));
        BasketBorder.ToolTip = IdleTooltip;
    }

    private Brush FindThemeBrush(string key, Color fallback) =>
        TryFindResource(key) as Brush ?? new SolidColorBrush(fallback);

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        ApplyVisualFor(MainWindow.EvaluateDrop(e.Data));
        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var verdict = MainWindow.EvaluateDrop(e.Data);
        ApplyVisualFor(verdict);
        e.Effects = verdict.Accepted ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        ResetBasketVisual();
        e.Handled = true;
    }

    private void ApplyVisualFor(DropClassification verdict)
    {
        if (verdict.Accepted)
        {
            ApplyVisual(DropVisual.Accept, null);
        }
        else if (verdict.Rejection == DropRejection.PendingDialog)
        {
            ApplyVisual(DropVisual.Blocked, null);
        }
        else
        {
            ApplyVisual(DropVisual.Reject, verdict.Detail);
        }
    }

    private void ResetBasketVisual() =>
        ApplyVisual(_dropEnabled ? DropVisual.Idle : DropVisual.Blocked, null);

    internal void SetDropEnabled(bool enabled)
    {
        _dropEnabled = enabled;
        ResetBasketVisual();
    }

    private void ApplyVisual(DropVisual state, string? reason)
    {
        switch (state)
        {
            case DropVisual.Idle:
                BasketBorder.BorderBrush = _idleBorder;
                BasketBorder.BorderThickness = new Thickness(1);
                BasketBorder.Opacity = 1.0;
                BasketBorder.ToolTip = IdleTooltip;
                break;
            case DropVisual.Accept:
                BasketBorder.BorderBrush = _accentBorder;
                BasketBorder.BorderThickness = new Thickness(2);
                BasketBorder.Opacity = 0.9;
                BasketBorder.ToolTip = AcceptTooltip;
                break;
            case DropVisual.Reject:
                BasketBorder.BorderBrush = _rejectBorder;
                BasketBorder.BorderThickness = new Thickness(2);
                BasketBorder.Opacity = 0.85;
                BasketBorder.ToolTip = reason ?? "That item isn't supported here.";
                break;
            case DropVisual.Blocked:
                BasketBorder.BorderBrush = _blockedBorder;
                BasketBorder.BorderThickness = new Thickness(1);
                BasketBorder.Opacity = 0.55;
                BasketBorder.ToolTip = BlockedTooltip;
                break;
        }
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        try
        {
            // Same intake pipeline as main-window drops, deferred out of the
            // OLE drop callback so the source app is not blocked while our
            // File Info dialog is open.
            _owner.QueueDroppedData(e.Data, this);
        }
        finally
        {
            ResetBasketVisual();
        }
    }

    private void OnWindowDragMove(object sender, MouseButtonEventArgs e) => DragMove();

    private void OnShowMain(object sender, MouseButtonEventArgs e)
    {
        _owner.ShowFromTray();
    }

    // Smoke hook: feeds the exact drop-data intake the OnDrop handler uses.
    internal void SimulateDrop(string text, bool smokeAutoStart = true)
    {
        var data = new DataObject();
        data.SetData(DataFormats.Text, text);
        _owner.OfferDroppedData(data, smokeAutoStart, this);
    }
}
