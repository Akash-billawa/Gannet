using System.Windows;
using System.Windows.Controls;

namespace ReaDM.Shell;

// Two-row tab strip modelled on the reference dialog: the first five tabs
// always occupy the top row and the remaining tabs the bottom row. Rows stay
// fixed when the selection changes. Each row stretches its tabs evenly across
// the available width.
public sealed class IdmTabPanel : Panel
{
    private const int FirstGroupCount = 5;

    protected override Size MeasureOverride(Size availableSize)
    {
        var count = InternalChildren.Count;
        if (count == 0) return new Size(0, 0);

        var firstCount = Math.Min(FirstGroupCount, count);
        var secondCount = count - firstCount;
        var width = double.IsInfinity(availableSize.Width) || availableSize.Width <= 0
            ? 420
            : availableSize.Width;
        var rowHeight = 0.0;

        for (var i = 0; i < count; i++)
        {
            var groupCount = i < firstCount ? firstCount : secondCount;
            var slot = groupCount <= 0 ? width : width / groupCount;
            InternalChildren[i].Measure(new Size(slot, double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, InternalChildren[i].DesiredSize.Height);
        }

        return new Size(width, rowHeight * 2);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var count = InternalChildren.Count;
        if (count == 0) return finalSize;

        var firstCount = Math.Min(FirstGroupCount, count);
        var secondCount = count - firstCount;
        var rowHeight = finalSize.Height / 2;
        var width = finalSize.Width;

        ArrangeRow(0, firstCount, 0, width, rowHeight);
        ArrangeRow(firstCount, secondCount, rowHeight, width, rowHeight);
        return finalSize;
    }

    private void ArrangeRow(int start, int count, double y, double width, double rowHeight)
    {
        if (count <= 0) return;
        var slot = width / count;
        for (var i = 0; i < count; i++)
        {
            var index = start + i;
            if (index < 0 || index >= InternalChildren.Count) continue;
            InternalChildren[index].Arrange(new Rect(i * slot, y, slot, rowHeight));
        }
    }
}
