using System.Windows;
using System.Windows.Input;

namespace ReaDM.Shell;

public partial class DropTargetWindow : Window
{
    private readonly MainWindow _owner;
    private bool _dropEnabled = true;

    public DropTargetWindow(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (!_dropEnabled || !MainWindow.CanHandleDrop(e.Data))
        {
            BasketBorder.BorderThickness = new Thickness(1);
            BasketBorder.Opacity = 0.55;
            e.Handled = true;
            return;
        }
        // Thicken the theme-provided border instead of recoloring it directly.
        // This gives an unambiguous local drop affordance without replacing
        // the app's themed surface binding.
        BasketBorder.BorderThickness = new Thickness(2);
        BasketBorder.Opacity = 0.82;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        ResetBasketVisual();
        e.Handled = true;
    }

    private void ResetBasketVisual()
    {
        BasketBorder.BorderThickness = new Thickness(1);
        BasketBorder.Opacity = _dropEnabled ? 1.0 : 0.55;
    }

    internal void SetDropEnabled(bool enabled)
    {
        if (_dropEnabled == enabled) return;
        _dropEnabled = enabled;
        BasketBorder.Opacity = enabled ? 1.0 : 0.55;
        BasketBorder.ToolTip = enabled
            ? "Drop files here, or double-click to open ReaDM"
            : "Finish the pending File Info dialog before dropping another item";
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = _dropEnabled && MainWindow.CanHandleDrop(e.Data)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        try
        {
            // Same offer path as main-window drops: one pipeline, no side logic.
            _owner.OfferDroppedData(e.Data, basketOwner: this);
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
