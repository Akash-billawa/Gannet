using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace Gannet.Shell.Tests;

// Regression contract for the "drag works once, then the app sticks" report.
// These rules are what keeps a second drag possible at all:
//  * the list is told when the press ends (mouse-up / capture loss), so a
//    finished gesture cannot start a phantom drag later;
//  * only one OLE drag loop can exist at a time;
//  * DoDragDrop is queued on the dispatcher after the mouse capture is
//    handed back, instead of running nested inside WPF's MouseMove;
//  * drag-out is Copy-only, so Explorer can never move a completed file out
//    of its folder (which made every later drag of that row decline).
public class DragDropContractTests
{
    private static string ShellSourcePath(string relative) =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static string ExtractSection(string source, string startMarker, string endMarker)
    {
        var start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Expected marker '{startMarker}'.");
        var end = source.IndexOf(endMarker, start, StringComparison.Ordinal);
        Assert.True(end > start, $"Expected end marker '{endMarker}' after '{startMarker}'.");
        return source[start..end];
    }

    [Fact]
    public void DownloadsList_EndsThePressOnMouseUpAndCaptureLoss()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(ShellSourcePath("MainWindow.xaml"));
        var list = doc.Descendants()
            .Single(e => e.Name.LocalName == "ListView"
                         && (string?)e.Attribute(x + "Name") == "Downloads");

        Assert.Equal("OnListMouseLeftButtonUp", (string?)list.Attribute("PreviewMouseLeftButtonUp"));
        Assert.Equal("OnListLostMouseCapture", (string?)list.Attribute("LostMouseCapture"));
    }

    [Fact]
    public void DragOut_IsSingleFlight_QueuedAfterCaptureRelease_AndCopyOnly()
    {
        var cs = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
        var beginDrag = ExtractSection(cs, "private void BeginDragOut(IDataObject data)",
            "private static System.Collections.Specialized.StringCollection? TryBuildFileDropList");

        var guardIdx = beginDrag.IndexOf("if (_dragInProgress) return;", StringComparison.Ordinal);
        var captureIdx = beginDrag.IndexOf("System.Windows.Input.Mouse.Capture(null);", StringComparison.Ordinal);
        var queueIdx = beginDrag.IndexOf("Dispatcher.BeginInvoke(DispatcherPriority.Input", StringComparison.Ordinal);
        var dropIdx = beginDrag.IndexOf("DragDrop.DoDragDrop(", StringComparison.Ordinal);

        Assert.True(guardIdx >= 0, "Expected the single-flight guard in BeginDragOut.");
        Assert.True(captureIdx > guardIdx, "Expected mouse capture release before the drag is queued.");
        Assert.True(queueIdx > captureIdx, "Expected the drag to be queued on the dispatcher after capture release.");
        Assert.True(dropIdx > queueIdx, "Expected DoDragDrop to run inside the queued dispatcher callback.");

        Assert.Contains("DragDropEffects.Copy)", beginDrag, StringComparison.Ordinal);
        Assert.DoesNotContain("DragDropEffects.Move", beginDrag, StringComparison.Ordinal);
        Assert.Contains("_dragInProgress = false;", beginDrag, StringComparison.Ordinal);
    }

    [Fact]
    public void MouseMove_CannotStartASecondDragWhileOneIsRunning()
    {
        var cs = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
        var mouseMove = ExtractSection(cs, "private void OnListMouseMove(object sender, System.Windows.Input.MouseEventArgs e)",
            "private void BeginDragOut(IDataObject data)");

        var guardIdx = mouseMove.IndexOf("if (_dragInProgress) return;", StringComparison.Ordinal);
        var startIdx = mouseMove.IndexOf("BeginDragOut(data);", StringComparison.Ordinal);
        Assert.True(guardIdx >= 0, "Expected _dragInProgress guard in OnListMouseMove.");
        Assert.True(startIdx > guardIdx, "Expected BeginDragOut to be reached only through the guard.");
    }

    [Fact]
    public void DragOut_OffersEverySelectedRowAsAMultiFileDropList()
    {
        var cs = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
        var mouseDown = ExtractSection(cs, "private void OnListMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)",
            "private void OnListMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)");
        var mouseMove = ExtractSection(cs, "private void OnListMouseMove(object sender, System.Windows.Input.MouseEventArgs e)",
            "private void BeginDragOut(IDataObject data)");
        var builder = ExtractSection(cs, "internal static System.Collections.Specialized.StringCollection? TryBuildFileDropList(IReadOnlyList<DownloadRow> rows)",
            "private void OnOpenFolder");

        // The press snapshots the selection before WPF's click handling can
        // collapse it to the pressed row.
        Assert.Contains("Downloads.SelectedItems.Cast<DownloadRow>().ToList()", mouseDown, StringComparison.Ordinal);
        Assert.Contains("_dragRows", mouseDown, StringComparison.Ordinal);
        Assert.Contains("rows is not null && rows.Contains(pressed)", mouseMove, StringComparison.Ordinal);
        Assert.Contains("TryBuildFileDropList(dragRows, out var skipped)", mouseMove, StringComparison.Ordinal);

        // Every existing selected file becomes an entry, missing files are
        // skipped and duplicates are collapsed.
        Assert.Contains("foreach (var row in rows)", builder, StringComparison.Ordinal);
        Assert.Contains("row.State is not (DownloadState.Completed or DownloadState.Seeding)", builder, StringComparison.Ordinal);
        Assert.Contains("!File.Exists(row.TargetPath)", builder, StringComparison.Ordinal);
        Assert.Contains("if (!list.Contains(row.TargetPath)) list.Add(row.TargetPath);", builder, StringComparison.Ordinal);
        Assert.Contains("return list.Count == 0 ? null : list;", builder, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptySpaceDrag_SelectsRowsWithAMarquee()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(ShellSourcePath("MainWindow.xaml"));
        var layer = doc.Descendants()
            .Single(e => (string?)e.Attribute(x + "Name") == "SelectionMarqueeLayer");
        Assert.Equal("False", (string?)layer.Attribute("IsHitTestVisible"));

        var cs = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
        var mouseDown = ExtractSection(cs, "private void OnListMouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)",
            "private void OnListMouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)");
        var mouseMove = ExtractSection(cs, "private void OnListMouseMove(object sender, System.Windows.Input.MouseEventArgs e)",
            "private void BeginDragOut(IDataObject data)");

        // Empty space starts a marquee instead of a file drag; the drag of one
        // row still begins only from a row.
        Assert.Contains("BeginMarqueeSelection(e);", mouseDown, StringComparison.Ordinal);
        Assert.Contains("UpdateMarqueeSelection(marqueeStart, e.GetPosition(Downloads));", mouseMove, StringComparison.Ordinal);
        Assert.Contains("_marqueeBaseSelection", cs, StringComparison.Ordinal);
        Assert.Contains("Downloads.SelectedItems.Add(row);", cs, StringComparison.Ordinal);
        Assert.Contains("SelectionMarquee.Visibility = Visibility.Collapsed;", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void Marquee_SupportsAltStartAutoScrollAndEscCancel()
    {
        var cs = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));

        // A full list has no empty space, so Alt+press on a row must also start
        // a marquee instead of a drag.
        Assert.Contains("altMarquee", cs, StringComparison.Ordinal);
        Assert.Contains("MarqueeSelection.AutoScrollDirection", cs, StringComparison.Ordinal);
        Assert.Contains("case System.Windows.Input.Key.Escape when _marqueeActive:", cs, StringComparison.Ordinal);
        Assert.Contains("CancelMarqueeSelection();", cs, StringComparison.Ordinal);

        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(ShellSourcePath("MainWindow.xaml"));
        var status = doc.Descendants().Single(e => (string?)e.Attribute(x + "Name") == "StatusLine");
        Assert.Equal("Polite", (string?)status.Attribute("AutomationProperties.LiveSetting"));
    }

    [Fact]
    public void DropIntake_IsDeferredOutOfTheOleDropCallback()
    {
        var cs = File.ReadAllText(ShellSourcePath("MainWindow.xaml.cs"));
        var handlers = ExtractSection(cs, "private void OnListDrop(object sender, DragEventArgs e)",
            "private void OnOverlayDragOver(object sender, DragEventArgs e)");

        Assert.Contains("QueueDroppedData(e)", handlers, StringComparison.Ordinal);
        Assert.Contains("QueueDroppedData(e, revealList: true)", handlers, StringComparison.Ordinal);
        Assert.Contains("e.Handled = true;", handlers, StringComparison.Ordinal);
        Assert.Contains("Dispatcher.BeginInvoke(DispatcherPriority.Input", handlers, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowDialog(", handlers, StringComparison.Ordinal);
    }

    [Fact]
    public void BasketDrop_AlsoGoesThroughTheDeferredIntake()
    {
        var basket = File.ReadAllText(ShellSourcePath("DropTargetWindow.xaml.cs"));
        var onDrop = ExtractSection(basket, "private void OnDrop(object sender, DragEventArgs e)",
            "private void OnWindowDragMove");

        Assert.Contains("_owner.QueueDroppedData(e.Data, this);", onDrop, StringComparison.Ordinal);
        Assert.DoesNotContain("ShowDialog(", onDrop, StringComparison.Ordinal);
    }
}
