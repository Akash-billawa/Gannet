using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace Gannet.Shell;

// Pure marquee math. Keeping the rectangle -> rows decision out of the window
// lets the virtualized-list behavior (including rows that scroll out of view)
// be unit tested without a UI thread.
internal static class MarqueeSelection
{
    // `realized` holds the row containers currently on screen with their list
    // coordinates. `kept` is the pre-gesture selection (Ctrl/Shift). A row that
    // was hit before it scrolled out of view stays selected through
    // `accumulated`; a realized row the rectangle no longer covers is removed.
    internal static HashSet<DownloadRow> Resolve(
        IEnumerable<(DownloadRow Row, Rect Bounds)> realized,
        Rect rect,
        IEnumerable<DownloadRow> kept,
        ISet<DownloadRow> accumulated)
    {
        var selection = new HashSet<DownloadRow>(kept);
        foreach (var (row, bounds) in realized)
        {
            if (bounds.IntersectsWith(rect))
            {
                accumulated.Add(row);
                selection.Add(row);
            }
            else if (!selection.Contains(row))
            {
                accumulated.Remove(row);
            }
        }
        selection.UnionWith(accumulated);
        return selection;
    }

    // -1 scrolls up, 1 scrolls down, 0 is outside the edge bands. A viewport
    // too short for two bands never auto-scrolls.
    internal static int AutoScrollDirection(double y, double viewportHeight, double edge = 28)
    {
        if (viewportHeight <= edge * 2) return 0;
        if (y < edge) return -1;
        if (y > viewportHeight - edge) return 1;
        return 0;
    }
}
