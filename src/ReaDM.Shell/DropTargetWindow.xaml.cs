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
        // The basket only needs to be interactive while a drag is over it. A
        // transparent topmost window that eats clicks blocks every other window
        // underneath (and the dialogs a dropped URL opens), so it stays
        // hit-test invisible until a drag enters, then back to invisible on
        // leave/drop.
        IsHitTestVisible = false;
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        IsHitTestVisible = true;
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e)
    {
        IsHitTestVisible = false;
        e.Handled = true;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = MainWindow.DropUrl(e.Data) is not null ? DragDropEffects.Copy : DragDropEffects.None;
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
            // Always release pointer capture so the window underneath (the drop
            // result, the download dialog) receives input again.
            IsHitTestVisible = false;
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
