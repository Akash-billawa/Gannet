using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Gannet.Core.Schedules;

namespace Gannet.Shell.Controls;

// One scheduled window on the temporal matrix. Queue windows come from
// QueueDefinition (daily or periodic), Grabber windows from GrabberProject.
// The control only knows how to place and draw them; the shell owns the data.
public sealed class ScheduleBlock
{
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public DateTime Start { get; init; }
    public DateTime End { get; init; }
    public Brush Fill { get; init; } = Brushes.Transparent;
    public Brush Stroke { get; init; } = Brushes.Gray;
    public Brush Foreground { get; init; } = Brushes.White;
    public object? Payload { get; init; }
    public bool IsCompact { get; init; }
    public double MinHeight { get; init; } = 28;
    public bool ContinuesFromPreviousDay { get; init; }
    public bool ContinuesToNextDay { get; init; }
}

public sealed class ScheduleBlockClickedEventArgs : EventArgs
{
    public ScheduleBlockClickedEventArgs(ScheduleBlock block) => Block = block;
    public ScheduleBlock Block { get; }
}

public sealed class ScheduleDayHeader
{
    public string DayLabel { get; init; } = "";
    public string DateLabel { get; init; } = "";
    public bool IsToday { get; init; }
}

// A 7-day x 24-hour canvas. The grid, hour labels, and current-time line are
// painted in one OnRender pass; scheduled windows are real child elements so
// they get hover, tooltips, automation names, and click-to-edit for free.
public sealed class ScheduleGrid : Canvas
{
    public const double GutterWidth = 64;
    public const double HourHeight = 48;
    public const int HourCount = 24;

    public static readonly DependencyProperty GridLineBrushProperty = DependencyProperty.Register(
        nameof(GridLineBrush), typeof(Brush), typeof(ScheduleGrid),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DayDividerBrushProperty = DependencyProperty.Register(
        nameof(DayDividerBrush), typeof(Brush), typeof(ScheduleGrid),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HourLabelBrushProperty = DependencyProperty.Register(
        nameof(HourLabelBrush), typeof(Brush), typeof(ScheduleGrid),
        new FrameworkPropertyMetadata(Brushes.Gray, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CurrentTimeBrushProperty = DependencyProperty.Register(
        nameof(CurrentTimeBrush), typeof(Brush), typeof(ScheduleGrid),
        new FrameworkPropertyMetadata(Brushes.IndianRed, FrameworkPropertyMetadataOptions.AffectsRender));

    private DateTime _weekStart = DateTime.Today;
    private DateTime _now = DateTime.Now;
    private IReadOnlyList<ScheduleBlock> _blocks = Array.Empty<ScheduleBlock>();

    // Painted-slot layer: half-hour cells the user toggles with the pointer.
    // Click paints/erases one slot; drag sweeps a stroke (mode fixed by the
    // first cell: painting on empty ground, erasing on painted ground). Pure
    // OnRender drawing - no per-cell elements, so painting never re-layouts.
    private readonly Dictionary<int, HashSet<int>> _paintedSlots = new();
    private DateTime _paintedWeek = DateTime.MinValue;
    private bool _painting;
    private bool _eraseStroke;
    private int _paintDay = -1;
    private int _paintLastSlot = -1;

    public event EventHandler? PaintedSlotsChanged;

    public ScheduleGrid()
    {
        Height = HourHeight * HourCount;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        SizeChanged += (_, _) => RebuildBlocks();
    }

    public event EventHandler<ScheduleBlockClickedEventArgs>? BlockClicked;

    public Brush GridLineBrush
    {
        get => (Brush)GetValue(GridLineBrushProperty);
        set => SetValue(GridLineBrushProperty, value);
    }

    public Brush DayDividerBrush
    {
        get => (Brush)GetValue(DayDividerBrushProperty);
        set => SetValue(DayDividerBrushProperty, value);
    }

    public Brush HourLabelBrush
    {
        get => (Brush)GetValue(HourLabelBrushProperty);
        set => SetValue(HourLabelBrushProperty, value);
    }

    public Brush CurrentTimeBrush
    {
        get => (Brush)GetValue(CurrentTimeBrushProperty);
        set => SetValue(CurrentTimeBrushProperty, value);
    }

    public DateTime WeekStart => _weekStart;

    public DateTime Now
    {
        get => _now;
        set
        {
            if (_now == value) return;
            _now = value;
            InvalidateVisual();
        }
    }

    public void SetSchedule(DateTime weekStart, IEnumerable<ScheduleBlock> blocks, bool preservePaintedAcrossWeeks = false)
    {
        _weekStart = weekStart.Date;
        // Painted slots belong to one week unless they are an explicitly
        // recurring weekly mask; a new week starts with a clean canvas, while
        // re-renders of the same week keep the user's paint.
        if (!preservePaintedAcrossWeeks && _paintedWeek != _weekStart)
        {
            _paintedWeek = _weekStart;
            _paintedSlots.Clear();
        }
        else
        {
            _paintedWeek = _weekStart;
        }
        _blocks = blocks.OrderBy(block => block.Start).ToList();
        RebuildBlocks();
        InvalidateVisual();
    }

    // Merged painted ranges across the visible week, in wall-clock time.
    public IReadOnlyList<(DateTime Start, DateTime End)> GetPaintedRanges()
    {
        var ranges = new List<(DateTime, DateTime)>();
        foreach (var (dayIndex, slots) in _paintedSlots)
        {
            if (slots.Count == 0) continue;
            var ordered = slots.OrderBy(s => s).ToList();
            var runStart = ordered[0];
            var previous = ordered[0];
            foreach (var slot in ordered.Skip(1).Append(int.MinValue))
            {
                if (slot == previous + 1) { previous = slot; continue; }
                var dayStart = _paintedWeek.AddDays(dayIndex);
                ranges.Add((dayStart + TimeSpan.FromMinutes(runStart * 30),
                    dayStart + TimeSpan.FromMinutes((previous + 1) * 30)));
                runStart = slot;
                previous = slot;
            }
        }
        return ranges.OrderBy(r => r.Item1).ToList();
    }

    // Snapshot helpers persist the painted mask in local wall-clock terms.
    // Week-of-weekday ordering (Monday first) derives from the frozen week
    // anchor, so a recurring mask remains valid when the user navigates to a
    // later Monday-based week.
    public ScheduledPainter CapturePaintedState(string kind, DateTimeOffset savedUtc)
    {
        var slots = new Dictionary<int, List<int>>();
        foreach (var (dayIndex, painted) in _paintedSlots)
        {
            if (painted.Count == 0) continue;
            var dayOfWeek = (int)_weekStart.AddDays(Math.Clamp(dayIndex, 0, 6)).DayOfWeek;
            slots[dayOfWeek] = painted
                .Where(slot => slot is >= 0 and <= (HourCount * 2 - 1))
                .Distinct()
                .OrderBy(slot => slot)
                .ToList();
        }

        return new ScheduledPainter
        {
            SchemaVersion = ScheduledPainterMigration.CurrentSchemaVersion,
            WeekStart = _paintedWeek == DateTime.MinValue ? _weekStart : _paintedWeek,
            Days = slots.Keys.OrderBy(day => day).ToList(),
            Slots = slots,
            Kind = string.Equals(kind, "recurring-weekly", StringComparison.Ordinal)
                ? "recurring-weekly"
                : "one-time",
            TimeZoneId = TimeZoneInfo.Local.Id,
            SavedUtc = savedUtc
        };
    }

    public void RestorePaintedState(ScheduledPainter? state)
    {
        _paintedSlots.Clear();
        if (state?.Slots is not { Count: > 0 } saved) return;

        var recurring = string.Equals(state.Kind, "recurring-weekly", StringComparison.Ordinal);
        var weekAnchor = ScheduleTimeline.WeekStart(_weekStart);
        if (!recurring && state.WeekStart is { } savedWeek
            && ScheduleTimeline.WeekStart(savedWeek.Date) != weekAnchor)
        {
            InvalidateVisual();
            return;
        }

        foreach (var (savedDay, savedSlots) in saved)
        {
            if (savedDay is < 0 or > 6) continue;
            var dayIndex = ((savedDay - (int)DayOfWeek.Monday) % 7 + 7) % 7;
            var slots = savedSlots
                .Where(slot => slot is >= 0 and <= (HourCount * 2 - 1))
                .Distinct()
                .ToHashSet();
            if (slots.Count > 0) _paintedSlots[dayIndex] = slots;
        }
        _paintedWeek = _weekStart;
        InvalidateVisual();
    }

    public void ClearPaintedSlots()
    {
        if (_paintedSlots.Count == 0) return;
        _paintedSlots.Clear();
        InvalidateVisual();
        PaintedSlotsChanged?.Invoke(this, EventArgs.Empty);
    }

    private bool IsPainted(int day, int slot) =>
        _paintedSlots.TryGetValue(day, out var slots) && slots.Contains(slot);

    private void SetPainted(int day, int slot, bool painted)
    {
        if (!_paintedSlots.TryGetValue(day, out var slots))
        {
            slots = new HashSet<int>();
            _paintedSlots[day] = slots;
        }
        if (painted ? !slots.Add(slot) : !slots.Remove(slot)) return;
        InvalidateVisual();
    }

    private static DependencyObject? GetParentSafe(DependencyObject dep)
    {
        if (dep is ContentElement contentElement)
            return ContentOperations.GetParent(contentElement)
                ?? LogicalTreeHelper.GetParent(contentElement);
        if (dep is Visual visual)
            return VisualTreeHelper.GetParent(visual) ?? LogicalTreeHelper.GetParent(visual);
        return LogicalTreeHelper.GetParent(dep);
    }

    private bool HitTestBlock(DependencyObject? source)
    {
        while (source is not null and not ScheduleGrid)
        {
            if (source is UIElement element && Children.Contains(element)) return true;
            source = GetParentSafe(source);
        }
        return false;
    }

    private (int Day, int Slot) HitSlot(double x, double y)
    {
        var width = Math.Max(ActualWidth, GutterWidth + 1);
        var dayWidth = (width - GutterWidth) / 7d;
        var day = Math.Clamp((int)Math.Floor((x - GutterWidth) / dayWidth), 0, 6);
        var minutes = Math.Clamp(y / HourHeight * 60d, 0, 1439.999);
        return (day, (int)(minutes / 30));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var position = e.GetPosition(this);
        if (position.X > GutterWidth && !HitTestBlock(e.OriginalSource as DependencyObject))
        {
            var (day, slot) = HitSlot(position.X, position.Y);
            _painting = true;
            _eraseStroke = IsPainted(day, slot);
            _paintDay = day;
            _paintLastSlot = slot;
            SetPainted(day, slot, !_eraseStroke);
            CaptureMouse();
            e.Handled = true;
        }
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        if (!_painting)
        {
            var overGrid = position.X > GutterWidth && position.X <= ActualWidth &&
                           !HitTestBlock(e.OriginalSource as DependencyObject);
            Cursor = overGrid ? Cursors.Pen : null;
            if (overGrid)
            {
                var (day, slot) = HitSlot(position.X, position.Y);
                if (IsPainted(day, slot))
                {
                    var date = _weekStart.AddDays(day);
                    var slotStart = date + TimeSpan.FromMinutes(slot * 30);
                    var slotEnd = slotStart.AddMinutes(30);
                    var prefix = Strings.IsReady
                        ? Strings.GetOr("painted-schedule", "Painted schedule")
                        : "Painted schedule";
                    var paintedText = $"{prefix} \u00b7 {date.ToString("ddd d MMM", CultureInfo.CurrentCulture)} {Gannet.Shell.ScheduleFormat.FormatTimeRange(slotStart, slotEnd)}";
                    ToolTipService.SetToolTip(this, paintedText);
                }
                else
                {
                    ToolTipService.SetToolTip(this, null);
                }
            }
            else
            {
                ToolTipService.SetToolTip(this, null);
            }
        }
        else if (position.X > GutterWidth)
        {
            var (day, slot) = HitSlot(position.X, position.Y);
            if (day == _paintDay && slot != _paintLastSlot)
            {
                // Sweep every crossed slot so fast strokes stay continuous.
                var step = slot > _paintLastSlot ? 1 : -1;
                for (var s = _paintLastSlot + step; ; s += step)
                {
                    SetPainted(_paintDay, s, !_eraseStroke);
                    if (s == slot) break;
                }
                _paintLastSlot = slot;
            }
            e.Handled = true;
        }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_painting)
        {
            _painting = false;
            _eraseStroke = false;
            _paintDay = -1;
            _paintLastSlot = -1;
            ReleaseMouseCapture();
            PaintedSlotsChanged?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
        base.OnMouseLeftButtonUp(e);
    }

    private static FontFamily ResolveUiFontFamily() =>
        Application.Current?.TryFindResource("UiFontFamily") as FontFamily
        ?? new FontFamily("Segoe UI Variable, Segoe UI");

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var width = ActualWidth;
        if (width <= GutterWidth + 1) return;

        var dayWidth = (width - GutterWidth) / 7d;
        var hasToday = _now.Date >= _weekStart && _now.Date < _weekStart.AddDays(7);
        var todayIndex = hasToday ? (_now.Date - _weekStart).Days : -1;
        if (hasToday)
        {
            var todayAccent = ThemeManager.GetBrush("AccentBrush");
            var todayColor = todayAccent is SolidColorBrush todaySolid
                ? todaySolid.Color
                : Color.FromRgb(0xDD, 0xE1, 0xE7);
            var todayFill = new SolidColorBrush(Color.FromArgb(0x14, todayColor.R, todayColor.G, todayColor.B));
            todayFill.Freeze();
            dc.DrawRectangle(todayFill, null,
                new Rect(GutterWidth + todayIndex * dayWidth, 0, dayWidth, HourHeight * HourCount));
        }

        var hourPen = new Pen(GridLineBrush, 1);
        var dividerPen = new Pen(DayDividerBrush, 1);
        hourPen.Freeze();
        dividerPen.Freeze();

        // Hour rows and gutter labels.
        var typeface = new Typeface(ResolveUiFontFamily(),
            FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        for (var hour = 0; hour <= HourCount; hour++)
        {
            var y = hour * HourHeight;
            dc.DrawLine(hourPen, new Point(GutterWidth, y), new Point(width, y));
            if (hour == HourCount) continue;
            var label = new FormattedText($"{hour:00}:00", CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, typeface, 10.5, HourLabelBrush, dpi)
            {
                TextAlignment = TextAlignment.Right,
                MaxTextWidth = GutterWidth - 20
            };
            dc.DrawText(label, new Point(0, y + 4));
        }

        // Day dividers; the gutter boundary is one step stronger.
        for (var day = 0; day <= 7; day++)
        {
            var x = GutterWidth + day * dayWidth;
            dc.DrawLine(day == 0 ? dividerPen : hourPen, new Point(x, 0), new Point(x, HourHeight * HourCount));
        }

        // Painted slot layer: translucent accent over the glass canvas with a
        // deep-accent edge. Drawn per contiguous run so a swept stroke reads as
        // one block, and drawn beneath the real window children.
        if (_paintedSlots.Count > 0)
        {
            var accent = ThemeManager.GetBrush("AccentBrush");
            var accentColor = accent is SolidColorBrush solid ? solid.Color : Color.FromRgb(0xDD, 0xE1, 0xE7);
            var slotFill = new SolidColorBrush(Color.FromArgb(0x38, accentColor.R, accentColor.G, accentColor.B));
            var slotStroke = new SolidColorBrush(Color.FromArgb(0xCC, accentColor.R, accentColor.G, accentColor.B));
            slotFill.Freeze();
            slotStroke.Freeze();
            var slotPen = new Pen(slotStroke, 1);
            slotPen.Freeze();
            var slotHeight = HourHeight / 2d;
            foreach (var (dayIndex, slots) in _paintedSlots)
            {
                if (slots.Count == 0) continue;
                var left = GutterWidth + dayIndex * dayWidth + 2;
                var blockWidth = Math.Max(2, dayWidth - 4);
                var ordered = slots.OrderBy(s => s).ToList();
                var runStart = ordered[0];
                var previous = ordered[0];
                foreach (var slot in ordered.Skip(1).Append(int.MinValue))
                {
                    if (slot == previous + 1) { previous = slot; continue; }
                    var top = runStart * slotHeight;
                    var height = (previous - runStart + 1) * slotHeight;
                    dc.DrawRoundedRectangle(slotFill, slotPen,
                        new Rect(left, top + 1, blockWidth, Math.Max(2, height - 2)), 3, 3);
                    runStart = slot;
                    previous = slot;
                }
            }
        }

        // Current-time laser line across the full grid width when today is in view.
        if (hasToday)
        {
            var y = _now.TimeOfDay.TotalMinutes / 60d * HourHeight;
            var x1 = GutterWidth + todayIndex * dayWidth + 2;
            var pen = new Pen(CurrentTimeBrush, 1.5);
            pen.Freeze();
            dc.DrawLine(pen, new Point(GutterWidth, y), new Point(width, y));
            dc.DrawEllipse(CurrentTimeBrush, null, new Point(x1, y), 3, 3);

            var nowLabel = new FormattedText(
                _now.ToString("t", CultureInfo.CurrentCulture),
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                10.5,
                CurrentTimeBrush,
                dpi);
            var labelX = x1 + 8 + nowLabel.Width <= width ? x1 + 8 : x1 - 48;
            var labelY = y >= 14 ? y - 14 : y + 3;
            dc.DrawText(nowLabel, new Point(labelX, labelY));
        }
    }

    private void RebuildBlocks()
    {
        Children.Clear();
        var width = ActualWidth;
        if (width <= GutterWidth + 1) return;

        var dayWidth = (width - GutterWidth) / 7d;
        foreach (var block in _blocks)
        {
            var dayIndex = (block.Start.Date - _weekStart.Date).Days;
            if (dayIndex is < 0 or > 6) continue;

            var dayStart = _weekStart.Date.AddDays(dayIndex);
            var startMin = Math.Clamp((block.Start - dayStart).TotalMinutes, 0, 1440);
            var endMin = Math.Clamp((block.End - dayStart).TotalMinutes, 0, 1440);
            if (endMin <= startMin) continue;

            var top = startMin / 60d * HourHeight + 2;
            var height = Math.Max(block.MinHeight, (endMin - startMin) / 60d * HourHeight - 4);
            var left = GutterWidth + dayIndex * dayWidth + 4;
            var blockWidth = Math.Max(24, dayWidth - 8);

            var panel = new StackPanel { Margin = new Thickness(7, 3, 7, 3) };
            if (block.ContinuesFromPreviousDay && height >= 36)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "\u2192",
                    FontSize = 10,
                    Foreground = block.Foreground,
                    Opacity = 0.78,
                    HorizontalAlignment = HorizontalAlignment.Left
                });
            }
            panel.Children.Add(new TextBlock
            {
                Text = block.Title,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = block.Foreground,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var timeRange = Gannet.Shell.ScheduleFormat.FormatTimeRange(block.Start, block.End);
            if (height >= 42)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = timeRange,
                    Margin = new Thickness(0, 1, 0, 0),
                    FontSize = 10.5,
                    Foreground = block.Foreground,
                    Opacity = 0.78,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            if (!block.IsCompact && height >= 64 && !string.IsNullOrWhiteSpace(block.Detail))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = block.Detail,
                    Margin = new Thickness(0, 1, 0, 0),
                    FontSize = 10.5,
                    Foreground = block.Foreground,
                    Opacity = 0.78,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
            if (block.ContinuesToNextDay && height >= 36)
            {
                panel.Children.Add(new TextBlock
                {
                    Text = "\u2192",
                    FontSize = 10,
                    Foreground = block.Foreground,
                    Opacity = 0.78,
                    HorizontalAlignment = HorizontalAlignment.Right
                });
            }

            var tooltipLines = new List<string> { block.Title, timeRange };
            if (!string.IsNullOrWhiteSpace(block.Detail))
                tooltipLines.Add(block.Detail);
            if (block.ContinuesFromPreviousDay)
            {
                tooltipLines.Add(Strings.IsReady
                    ? Strings.GetOr("continues-from-previous-day", "Started previous day")
                    : "Started previous day");
            }
            if (block.ContinuesToNextDay)
            {
                tooltipLines.Add(Strings.IsReady
                    ? Strings.GetOr("continues-next-day", "Continues next day")
                    : "Continues next day");
            }

            var border = new Border
            {
                Background = block.Fill,
                BorderBrush = block.Stroke,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
                Child = panel,
                ClipToBounds = true,
                Cursor = Cursors.Hand,
                ToolTip = string.Join("\n", tooltipLines)
            };
            ToolTipService.SetShowDuration(border, 30000);
            AutomationProperties.SetName(border, $"{block.Title} {timeRange}");
            border.MouseLeftButtonUp += (_, e) =>
            {
                BlockClicked?.Invoke(this, new ScheduleBlockClickedEventArgs(block));
                e.Handled = true;
            };

            SetLeft(border, left);
            SetTop(border, top);
            border.Width = blockWidth;
            border.Height = height;
            Children.Add(border);
        }
    }
}
