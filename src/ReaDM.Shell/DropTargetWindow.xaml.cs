using System.Windows;
using System.Windows.Input;

namespace ReaDM.Shell;

public partial class DropTargetWindow : Window
{
    private readonly MainWindow _owner;

    public DropTargetWindow(MainWindow owner)
    {
        InitializeComponent();
        _owner = owner;
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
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
        BasketBorder.Opacity = 1.0;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = MainWindow.CanHandleDrop(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        try
        {
            // Same offer path as main-window drops: one pipeline, no side logic.
            _owner.OfferDroppedData(e.Data);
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
        _owner.OfferDroppedData(data, smokeAutoStart);
    }
}
