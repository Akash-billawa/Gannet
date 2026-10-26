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

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = MainWindow.DropUrl(e.Data) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        // Same offer path as main-window drops: one pipeline, no side logic.
        _owner.OfferDroppedData(e.Data);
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
