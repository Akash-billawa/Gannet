using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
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
    public bool IsHighlighted { get; init; }
}

public sealed class ScheduleBlockClickedEventArgs : EventArgs
{
    public ScheduleBlockClickedEventArgs(ScheduleBlock block) => Block = block;
    public ScheduleBlock Block { get; }
}

public sealed class ScheduleCreateRequestedEventArgs : EventArgs
{
    public ScheduleCreateRequestedEventArgs(DateTime start, DateTime end)
    {
        Start = start;
        End = end;
    }

    public DateTime Start { get; }
    public DateTime End { get; }
}

public sealed class ScheduleBlockMovedEventArgs : EventArgs
{
    public ScheduleBlockMovedEventArgs(ScheduleBlock block, DateTime newStart, DateTime newEnd)
    {
        Block = block;
        NewStart = newStart;
        NewEnd = newEnd;
    }

    public ScheduleBlock Block { get; }
    public DateTime NewStart { get; }
    public DateTime NewEnd { get; }
}

public sealed class ScheduleBlockMenuActionEventArgs : EventArgs
{
    public ScheduleBlockMenuActionEventArgs(ScheduleBlock block, string action)
    {
        Block = block;
        Action = action;
    }

    public ScheduleBlock Block { get; }
    public string Action { get; }
}

public sealed class SchedulePaintedSlotClickedEventArgs : EventArgs
{
    public SchedulePaintedSlotClickedEventArgs(int dayIndex, DateTime start, DateTime end)
    {
        DayIndex = dayIndex;
        Start = start;
        End = end;
    }

    public int DayIndex { get; }
    public DateTime Start { get; }
    public DateTime End { get; }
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

    // Painted-slot layer: half-hour cells the user toggles with a click.
    // Dragging on empty ground draws a snapped 15-minute draft range and raises
    // CreateRequested on release.
    private readonly Dictionary<int, HashSet<int>> _paintedSlots = new();
    private DateTime _paintedWeek = DateTime.MinValue;
    private bool _draftPending;
    private bool _draftActive;
    private int _draftAnchorAbsQ;
    private int _draftStartAbsQ;
    private int _draftEndAbsQ;
    private bool _pendingWasPainted;
    private int _pendingDay;
    private int _pendingSlot;

    // Block drag-move / bottom-edge resize state.
    private Border? _dragBlock;
    private ScheduleBlock? _dragBlockData;
    private bool _draggingMoved;
    private bool _resizeMode;
    private Point _dragStartPos;
    private DateTime _dragOrigStart;
    private DateTime _dragOrigEnd;
    private DateTime _dragNewStart;
    private DateTime _dragNewEnd;
    private readonly Dictionary<ScheduleBlock, Rect> _blockRects = new();

    public event EventHandler? PaintedSlotsChanged;

    public ScheduleGrid()
    {
        Height = HourHeight * HourCount;
        Background = Brushes.Transparent;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        Focusable = true;
        SizeChanged += (_, _) => RebuildBlocks();
    }

    public event EventHandler<ScheduleBlockClickedEventArgs>? BlockClicked;
    public event EventHandler<ScheduleCreateRequestedEventArgs>? CreateRequested;
    public event EventHandler<ScheduleBlockMovedEventArgs>? BlockMoved;
    public event EventHandler<ScheduleBlockMenuActionEventArgs>? BlockMenuAction;
    public event EventHandler<ScheduleBlockClickedEventArgs>? BlockDeleteRequested;
    public event EventHandler<SchedulePaintedSlotClickedEventArgs>? PaintedSlotClicked;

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

    public void RemovePaintedRange(DateTime start, DateTime end)
    {
        if (end <= start || _paintedSlots.Count == 0) return;

        var removed = false;
        foreach (var dayIndex in _paintedSlots.Keys.ToList())
        {
            var slots = _paintedSlots[dayIndex];
            if (slots.Count == 0) continue;

            var dayDate = _weekStart.AddDays(dayIndex);
            if (dayDate.AddDays(1) <= start || dayDate >= end) continue;

            var countRemoved = slots.RemoveWhere(slot =>
            {
                var slotStart = dayDate + TimeSpan.FromMinutes(slot * 30);
                var slotEnd = slotStart.AddMinutes(30);
                return slotStart < end && start < slotEnd;
            });
            if (countRemoved > 0)
            {
                removed = true;
                if (slots.Count == 0) _paintedSlots.Remove(dayIndex);
            }
        }

        if (removed)
        {
            InvalidateVisual();
            PaintedSlotsChanged?.Invoke(this, EventArgs.Empty);
        }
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

    private int AbsQuarter(DateTime local) =>
        Math.Clamp((int)Math.Floor((local - _weekStart).TotalMinutes / 15d), 0, 7 * 96 - 1);

    private int SnapPointToQuarterAbs(double x, double y)
    {
        var width = Math.Max(ActualWidth, GutterWidth + 1);
        var dayWidth = (width - GutterWidth) / 7d;
        var day = Math.Clamp((int)Math.Floor((x - GutterWidth) / dayWidth), 0, 6);
        var minutes = Math.Clamp(y / HourHeight * 60d, 0, 1439.999);
        var quarterInDay = (int)Math.Floor(minutes / 15d);
        return Math.Clamp(day * 96 + quarterInDay, 0, 7 * 96 - 1);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && (_draftActive || _draftPending))
        {
            _draftPending = false;
            _draftActive = false;
            _pendingWasPainted = false;
            Cursor = null;
            ToolTipService.SetToolTip(this, null);
            if (IsMouseCaptured) ReleaseMouseCapture();
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Right:
            case Key.Down:
            case Key.Left:
            case Key.Up:
            {
                var borders = Children.OfType<Border>()
                    .Where(b => b.Tag is ScheduleBlock)
                    .OrderBy(GetTop)
                    .ThenBy(GetLeft)
                    .ThenBy(b => ((ScheduleBlock)b.Tag).Start)
                    .ToList();
                if (borders.Count == 0) break;

                var delta = (e.Key == Key.Right || e.Key == Key.Down) ? 1 : -1;
                var current = Keyboard.FocusedElement as Border;
                var idx = current is not null ? borders.IndexOf(current) : -1;
                var nextIdx = idx < 0 ? 0 : Math.Clamp(idx + delta, 0, borders.Count - 1);
                var target = borders[nextIdx];
                Keyboard.Focus(target);
                target.BringIntoView();
                e.Handled = true;
                return;
            }
            case Key.Enter:
            {
                if (Keyboard.FocusedElement is Border { Tag: ScheduleBlock block } focused
                    && Children.Contains(focused))
                {
                    BlockClicked?.Invoke(this, new ScheduleBlockClickedEventArgs(block));
                    e.Handled = true;
                    return;
                }
                break;
            }
            case Key.Delete:
            {
                if (Keyboard.FocusedElement is Border { Tag: ScheduleBlock block } focused
                    && Children.Contains(focused))
                {
                    BlockDeleteRequested?.Invoke(this, new ScheduleBlockClickedEventArgs(block));
                    e.Handled = true;
                    return;
                }
                break;
            }
        }
        base.OnKeyDown(e);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var position = e.GetPosition(this);
        if (position.X > GutterWidth && !HitTestBlock(e.OriginalSource as DependencyObject))
        {
            var (pendingDay, pendingSlot) = HitSlot(position.X, position.Y);
            _pendingDay = pendingDay;
            _pendingSlot = pendingSlot;
            _pendingWasPainted = IsPainted(pendingDay, pendingSlot);
            _draftAnchorAbsQ = SnapPointToQuarterAbs(position.X, position.Y);
            _draftStartAbsQ = _draftAnchorAbsQ;
            _draftEndAbsQ = _draftAnchorAbsQ + 1;
            _draftActive = false;
            _draftPending = true;
            _draggingMoved = false;
            CaptureMouse();
            e.Handled = true;
        }
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        if (_dragBlock is not null)
        {
            UpdateBlockDrag(position);
            e.Handled = true;
        }
        else if (_draftPending && IsMouseCaptured)
        {
            var curAbsQ = SnapPointToQuarterAbs(position.X, position.Y);
            if (_draftActive || curAbsQ != _draftAnchorAbsQ)
            {
                _draftActive = true;
                _draftStartAbsQ = Math.Min(_draftAnchorAbsQ, curAbsQ);
                _draftEndAbsQ = Math.Clamp(Math.Max(_draftAnchorAbsQ, curAbsQ) + 1, 1, 7 * 96);
                Cursor = Cursors.Cross;
                var draftStart = _weekStart.AddMinutes(_draftStartAbsQ * 15);
                var draftEnd = _weekStart.AddMinutes(_draftEndAbsQ * 15);
                ToolTipService.SetToolTip(this, Gannet.Shell.ScheduleFormat.FormatTimeRange(draftStart, draftEnd));
                InvalidateVisual();
            }
            e.Handled = true;
        }
        else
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
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_dragBlock is not null)
        {
            CompleteBlockDrag(e);
            base.OnMouseLeftButtonUp(e);
            return;
        }

        if (_draftPending)
        {
            var position = e.GetPosition(this);
            var wasDraft = _draftActive;
            var startQ = _draftStartAbsQ;
            var endQ = _draftEndAbsQ;
            var wasPainted = _pendingWasPainted;
            var pendingDay = _pendingDay;
            var pendingSlot = _pendingSlot;
            _draftPending = false;
            _draftActive = false;
            _pendingWasPainted = false;
            Cursor = null;
            ToolTipService.SetToolTip(this, null);
            if (IsMouseCaptured) ReleaseMouseCapture();

            if (wasDraft)
            {
                InvalidateVisual();
                CreateRequested?.Invoke(this, new ScheduleCreateRequestedEventArgs(
                    _weekStart.AddMinutes(startQ * 15),
                    _weekStart.AddMinutes(endQ * 15)));
                e.Handled = true;
                return;
            }

            if (position.X > GutterWidth)
            {
                if (wasPainted && _paintedSlots.TryGetValue(pendingDay, out var slots) && slots.Contains(pendingSlot))
                {
                    var runStart = pendingSlot;
                    while (slots.Contains(runStart - 1)) runStart--;
                    var runEnd = pendingSlot;
                    while (slots.Contains(runEnd + 1)) runEnd++;

                    var dayDate = _weekStart.AddDays(pendingDay);
                    var runStartTime = dayDate + TimeSpan.FromMinutes(runStart * 30);
                    var runEndTime = dayDate + TimeSpan.FromMinutes((runEnd + 1) * 30);
                    PaintedSlotClicked?.Invoke(this, new SchedulePaintedSlotClickedEventArgs(
                        pendingDay, runStartTime, runEndTime));
                    e.Handled = true;
                }
                else if (!wasPainted)
                {
                    var (day, slot) = HitSlot(position.X, position.Y);
                    SetPainted(day, slot, !IsPainted(day, slot));
                    PaintedSlotsChanged?.Invoke(this, EventArgs.Empty);
                    e.Handled = true;
                }
            }
        }
        base.OnMouseLeftButtonUp(e);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (_draftPending || _draftActive)
        {
            _draftPending = false;
            _draftActive = false;
            _pendingWasPainted = false;
            Cursor = null;
            ToolTipService.SetToolTip(this, null);
            InvalidateVisual();
        }
        base.OnLostMouseCapture(e);
    }

    private void UpdateBlockDrag(Point pos)
    {
        if (_dragBlock is null || _dragBlockData is null) return;
        var dx = pos.X - _dragStartPos.X;
        var dy = pos.Y - _dragStartPos.Y;
        if (!_draggingMoved)
        {
            if (Math.Sqrt(dx * dx + dy * dy) <= 4d) return;
            _draggingMoved = true;
            _dragBlock.CaptureMouse();
            SetZIndex(_dragBlock, 100);
        }

        var width = Math.Max(ActualWidth, GutterWidth + 1);
        var dayWidth = (width - GutterWidth) / 7d;
        var dyMinutes = dy / HourHeight * 60d;
        var snappedDeltaMin = Math.Round(dyMinutes / 15d) * 15d;

        DateTime newStart;
        DateTime newEnd;
        if (_resizeMode)
        {
            newStart = _dragOrigStart;
            var candidateEnd = _dragOrigEnd.AddMinutes(snappedDeltaMin);
            var minsFromMidnight = Math.Round((candidateEnd - candidateEnd.Date).TotalMinutes / 15d) * 15d;
            candidateEnd = candidateEnd.Date.AddMinutes(minsFromMidnight);
            var minEnd = _dragOrigStart.AddMinutes(15);
            var maxEnd = _dragOrigStart.AddHours(24);
            if (candidateEnd < minEnd) candidateEnd = minEnd;
            if (candidateEnd > maxEnd) candidateEnd = maxEnd;
            newEnd = candidateEnd;
        }
        else
        {
            var origDayIndex = Math.Clamp((_dragOrigStart.Date - _weekStart.Date).Days, 0, 6);
            var curDayIndex = Math.Clamp((int)Math.Floor((pos.X - GutterWidth) / dayWidth), 0, 6);
            var dayDelta = curDayIndex - origDayIndex;
            var origStartMin = _dragOrigStart.TimeOfDay.TotalMinutes;
            var newStartMin = Math.Clamp(Math.Round((origStartMin + snappedDeltaMin) / 15d) * 15d, 0, 1425);
            newStart = _dragOrigStart.Date.AddDays(dayDelta).AddMinutes(newStartMin);
            var origDuration = _dragOrigEnd - _dragOrigStart;
            if (origDuration <= TimeSpan.Zero) origDuration = TimeSpan.FromMinutes(30);
            newEnd = newStart + origDuration;
        }

        _dragNewStart = newStart;
        _dragNewEnd = newEnd;

        var targetDayIndex = Math.Clamp((newStart.Date - _weekStart.Date).Days, 0, 6);
        var dayStart = _weekStart.Date.AddDays(targetDayIndex);
        var startMin = Math.Clamp((newStart - dayStart).TotalMinutes, 0, 1440);
        var endMin = Math.Clamp((newEnd - dayStart).TotalMinutes, startMin + 15, 1440);
        var top = startMin / 60d * HourHeight + 2;
        var height = Math.Max(_dragBlockData.MinHeight, (endMin - startMin) / 60d * HourHeight - 4);
        var left = GutterWidth + targetDayIndex * dayWidth + 4;
        var blockWidth = Math.Max(24, dayWidth - 8);

        SetLeft(_dragBlock, left);
        SetTop(_dragBlock, top);
        _dragBlock.Width = blockWidth;
        _dragBlock.Height = height;
        _dragBlock.ToolTip = Gannet.Shell.ScheduleFormat.FormatTimeRange(newStart, newEnd);
    }

    private void CompleteBlockDrag(MouseButtonEventArgs e)
    {
        if (_dragBlock is null || _dragBlockData is null) return;
        var border = _dragBlock;
        var block = _dragBlockData;
        var moved = _draggingMoved;
        var newStart = _dragNewStart;
        var newEnd = _dragNewEnd;

        _dragBlock = null;
        _dragBlockData = null;
        _draggingMoved = false;
        _resizeMode = false;
        SetZIndex(border, 0);
        if (border.IsMouseCaptured) border.ReleaseMouseCapture();

        if (moved)
        {
            BlockMoved?.Invoke(this, new ScheduleBlockMovedEventArgs(block, newStart, newEnd));
        }
        else
        {
            BlockClicked?.Invoke(this, new ScheduleBlockClickedEventArgs(block));
        }
        e.Handled = true;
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
            var slotPen = new Pen(slotStroke, 1)
            {
                DashStyle = new DashStyle(new double[] { 4, 2 }, 0)
            };
            slotPen.Freeze();
            var primaryBrush = ThemeManager.GetBrush("TextPrimaryBrush");
            var slotTextBrush = primaryBrush is SolidColorBrush textSolid ? textSolid : Brushes.White;
            var inactiveShort = Strings.IsReady
                ? Strings.GetOr("painted-slot-inactive-status", "Inactive")
                : "Inactive";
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
                    var runRect = new Rect(left, top + 1, blockWidth, Math.Max(2, height - 2));
                    dc.DrawRoundedRectangle(slotFill, slotPen, runRect, 3, 3);

                    var runStartTime = _weekStart.AddDays(dayIndex).AddMinutes(runStart * 30);
                    var runEndTime = _weekStart.AddDays(dayIndex).AddMinutes((previous + 1) * 30);
                    var runRange = Gannet.Shell.ScheduleFormat.FormatTimeRange(runStartTime, runEndTime);
                    var formattedRunLabel = new FormattedText(
                        $"{runRange} \u00b7 {inactiveShort}",
                        CultureInfo.CurrentCulture,
                        FlowDirection.LeftToRight,
                        typeface,
                        10.5,
                        slotTextBrush,
                        dpi);
                    if (formattedRunLabel.Width > blockWidth - 10)
                    {
                        formattedRunLabel = new FormattedText(
                            runRange,
                            CultureInfo.CurrentCulture,
                            FlowDirection.LeftToRight,
                            typeface,
                            10.5,
                            slotTextBrush,
                            dpi);
                    }
                    if (formattedRunLabel.Width <= blockWidth - 10)
                    {
                        var labelX = left + 6;
                        var maxY = Math.Max(runRect.Top, runRect.Bottom - formattedRunLabel.Height);
                        var labelY = Math.Clamp(top + Math.Max(1, (height - formattedRunLabel.Height) / 2d), runRect.Top, maxY);
                        dc.DrawText(formattedRunLabel, new Point(labelX, labelY));
                    }

                    runStart = slot;
                    previous = slot;
                }
            }
        }

        // Drag-to-create draft preview: per-day segments of the snapped 15-min range.
        if (_draftActive && _draftEndAbsQ > _draftStartAbsQ)
        {
            var accent = ThemeManager.GetBrush("AccentBrush");
            var accentColor = accent is SolidColorBrush solid ? solid.Color : Color.FromRgb(0x3B, 0x82, 0xF6);
            var draftFill = new SolidColorBrush(Color.FromArgb(0x30, accentColor.R, accentColor.G, accentColor.B));
            var draftStroke = new SolidColorBrush(Color.FromArgb(0xE0, accentColor.R, accentColor.G, accentColor.B));
            draftFill.Freeze();
            draftStroke.Freeze();
            var draftPen = new Pen(draftStroke, 1.5)
            {
                DashStyle = new DashStyle(new double[] { 4, 2 }, 0)
            };
            draftPen.Freeze();
            var quarterHeight = HourHeight / 4d;
            for (var day = 0; day < 7; day++)
            {
                var dayQStart = day * 96;
                var dayQEnd = (day + 1) * 96;
                var segStart = Math.Max(_draftStartAbsQ, dayQStart);
                var segEnd = Math.Min(_draftEndAbsQ, dayQEnd);
                if (segEnd <= segStart) continue;

                var left = GutterWidth + day * dayWidth + 4;
                var blockWidth = Math.Max(24, dayWidth - 8);
                var top = (segStart - dayQStart) * quarterHeight + 1;
                var height = Math.Max(4, (segEnd - segStart) * quarterHeight - 2);
                dc.DrawRoundedRectangle(draftFill, draftPen, new Rect(left, top, blockWidth, height), 5, 5);
            }
        }

        // Current-time laser line across the full grid width when today is in view:
        // faint outside today's column, strong within today's column.
        if (hasToday)
        {
            Pen BuildFaintCurrentTimePen()
            {
                Brush faintBrush = CurrentTimeBrush;
                if (CurrentTimeBrush is SolidColorBrush solid)
                {
                    var c = solid.Color;
                    var tinted = new SolidColorBrush(Color.FromArgb(0x33, c.R, c.G, c.B));
                    tinted.Freeze();
                    faintBrush = tinted;
                }
                var faint = new Pen(faintBrush, 1);
                faint.Freeze();
                return faint;
            }

            var y = _now.TimeOfDay.TotalMinutes / 60d * HourHeight;
            var x1 = GutterWidth + todayIndex * dayWidth + 2;
            var x2 = Math.Min(width, GutterWidth + (todayIndex + 1) * dayWidth);

            var faintPen = BuildFaintCurrentTimePen();
            if (x1 - GutterWidth > 1e-6)
                dc.DrawLine(faintPen, new Point(GutterWidth, y), new Point(x1, y));
            if (width - x2 > 1e-6)
                dc.DrawLine(faintPen, new Point(x2, y), new Point(width, y));

            var pen = new Pen(CurrentTimeBrush, 1.5);
            pen.Freeze();
            if (x2 > x1)
                dc.DrawLine(pen, new Point(x1, y), new Point(x2, y));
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

        // Keyboard focus ring around the focused schedule block.
        if (Keyboard.FocusedElement is Border { Tag: ScheduleBlock focusedBlock } focusedBorder
            && Children.Contains(focusedBorder)
            && _blockRects.TryGetValue(focusedBlock, out var focusedRect))
        {
            var focusBrush = ThemeManager.GetBrush("AccentBrush");
            var focusPen = new Pen(focusBrush, 2);
            focusPen.Freeze();
            dc.DrawRoundedRectangle(null, focusPen, Rect.Inflate(focusedRect, 2, 2), 6, 6);
        }
    }

    private sealed record BlockPlacement(
        ScheduleBlock Block,
        int DayIndex,
        double StartMin,
        double EndMin,
        int Lane,
        int LanesNeeded,
        List<string> OverlapTitles);

    private void RebuildBlocks()
    {
        _dragBlock = null;
        _dragBlockData = null;
        _draggingMoved = false;
        _resizeMode = false;
        _blockRects.Clear();
        Children.Clear();
        var width = ActualWidth;
        if (width <= GutterWidth + 1) return;

        var dayWidth = (width - GutterWidth) / 7d;
        var perDay = new List<(ScheduleBlock Block, int DayIndex, double StartMin, double EndMin)>[7];
        for (var d = 0; d < 7; d++) perDay[d] = new();

        foreach (var block in _blocks)
        {
            var dayIndex = (block.Start.Date - _weekStart.Date).Days;
            if (dayIndex is < 0 or > 6) continue;

            var dayStart = _weekStart.Date.AddDays(dayIndex);
            var startMin = Math.Clamp((block.Start - dayStart).TotalMinutes, 0, 1440);
            var endMin = Math.Clamp((block.End - dayStart).TotalMinutes, 0, 1440);
            if (endMin <= startMin) continue;

            perDay[dayIndex].Add((block, dayIndex, startMin, endMin));
        }

        var placements = new List<BlockPlacement>();
        var overlapNames = new Dictionary<ScheduleBlock, List<string>>();

        for (var d = 0; d < 7; d++)
        {
            var group = perDay[d].OrderBy(x => x.StartMin).ThenByDescending(x => x.EndMin).ToList();
            if (group.Count == 0) continue;

            var laneEnds = new List<double>();
            var assignedLane = new int[group.Count];
            for (var i = 0; i < group.Count; i++)
            {
                var item = group[i];
                var lane = -1;
                for (var l = 0; l < laneEnds.Count; l++)
                {
                    if (laneEnds[l] <= item.StartMin)
                    {
                        lane = l;
                        laneEnds[l] = item.EndMin;
                        break;
                    }
                }
                if (lane < 0)
                {
                    lane = laneEnds.Count;
                    laneEnds.Add(item.EndMin);
                }
                assignedLane[i] = lane;
            }

            // Compute connected overlap clusters on this day so every colliding
            // block in a cluster shares the same lane count without colliding.
            var clusterLanes = new int[group.Count];
            var clusterStart = 0;
            while (clusterStart < group.Count)
            {
                var clusterEndMin = group[clusterStart].EndMin;
                var maxLaneInCluster = assignedLane[clusterStart];
                var clusterEndIdx = clusterStart + 1;
                while (clusterEndIdx < group.Count && group[clusterEndIdx].StartMin < clusterEndMin)
                {
                    clusterEndMin = Math.Max(clusterEndMin, group[clusterEndIdx].EndMin);
                    maxLaneInCluster = Math.Max(maxLaneInCluster, assignedLane[clusterEndIdx]);
                    clusterEndIdx++;
                }
                var lanesNeeded = Math.Max(1, maxLaneInCluster + 1);
                for (var k = clusterStart; k < clusterEndIdx; k++)
                {
                    clusterLanes[k] = lanesNeeded;
                }
                clusterStart = clusterEndIdx;
            }

            for (var i = 0; i < group.Count; i++)
            {
                var item = group[i];
                var titles = new List<string>();
                for (var j = 0; j < group.Count; j++)
                {
                    if (i == j) continue;
                    var other = group[j];
                    if (other.StartMin < item.EndMin && item.StartMin < other.EndMin)
                    {
                        if (!titles.Contains(other.Block.Title, StringComparer.Ordinal))
                            titles.Add(other.Block.Title);
                    }
                }
                overlapNames[item.Block] = titles;
                placements.Add(new BlockPlacement(
                    item.Block,
                    item.DayIndex,
                    item.StartMin,
                    item.EndMin,
                    assignedLane[i],
                    clusterLanes[i],
                    titles));
            }
        }

        var anyHighlighted = _blocks.Any(b => b.IsHighlighted);
        foreach (var p in placements)
        {
            var block = p.Block;
            var top = p.StartMin / 60d * HourHeight + 2;
            var height = Math.Max(block.MinHeight, (p.EndMin - p.StartMin) / 60d * HourHeight - 4);
            double left;
            double blockWidth;
            if (p.LanesNeeded <= 1)
            {
                left = GutterWidth + p.DayIndex * dayWidth + 4;
                blockWidth = Math.Max(24, dayWidth - 8);
            }
            else
            {
                var usable = dayWidth - 8;
                var laneW = usable / p.LanesNeeded;
                blockWidth = Math.Max(24, laneW - 4);
                left = GutterWidth + p.DayIndex * dayWidth + 4 + p.Lane * laneW;
            }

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

            string? overlapText = null;
            if (p.OverlapTitles.Count > 0)
            {
                var joined = string.Join(", ", p.OverlapTitles);
                var fmt = Strings.IsReady
                    ? Strings.GetOr("overlaps-block-format", "Overlaps {0}")
                    : "Overlaps {0}";
                overlapText = string.Format(CultureInfo.CurrentCulture, fmt, joined);
                tooltipLines.Add(overlapText);

                var hatch = new Rectangle
                {
                    Width = blockWidth,
                    Height = height,
                    RadiusX = 5,
                    RadiusY = 5,
                    Stroke = block.Stroke,
                    StrokeThickness = 1.5,
                    StrokeDashArray = new DoubleCollection { 4, 2 },
                    Fill = Brushes.Transparent,
                    Opacity = anyHighlighted && !block.IsHighlighted ? 0.45 : 1.0,
                    IsHitTestVisible = false,
                    Margin = new Thickness(0)
                };
                SetLeft(hatch, left);
                SetTop(hatch, top);
                Children.Add(hatch);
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
                Focusable = true,
                Tag = block,
                Opacity = anyHighlighted && !block.IsHighlighted ? 0.45 : 1.0,
                ToolTip = string.Join("\n", tooltipLines),
                ContextMenu = BuildBlockContextMenu(block)
            };
            ToolTipService.SetShowDuration(border, 30000);
            var startLabel = block.Start.ToString("dddd HH:mm", CultureInfo.CurrentCulture);
            var endLabel = block.End.ToString("dddd HH:mm", CultureInfo.CurrentCulture);
            AutomationProperties.SetName(border, overlapText is null
                ? $"{block.Title}, {startLabel} to {endLabel}"
                : $"{block.Title}, {startLabel} to {endLabel}, {overlapText}");
            border.GotFocus += (_, _) => InvalidateVisual();
            border.LostFocus += (_, _) => InvalidateVisual();

            border.MouseLeftButtonDown += (_, e) =>
            {
                Keyboard.Focus(border);
                _dragBlock = border;
                _dragBlockData = block;
                _dragOrigStart = block.Start;
                _dragOrigEnd = block.End;
                _dragNewStart = block.Start;
                _dragNewEnd = block.End;
                _dragStartPos = e.GetPosition(this);
                var bh = border.ActualHeight > 0 ? border.ActualHeight : border.Height;
                _resizeMode = e.GetPosition(border).Y >= Math.Max(0, bh - 8);
                _draggingMoved = false;
                e.Handled = true;
            };
            border.MouseMove += (_, e) =>
            {
                if (ReferenceEquals(_dragBlock, border))
                {
                    UpdateBlockDrag(e.GetPosition(this));
                    e.Handled = true;
                }
                else if (_dragBlock is null)
                {
                    var bh = border.ActualHeight > 0 ? border.ActualHeight : border.Height;
                    border.Cursor = e.GetPosition(border).Y >= Math.Max(0, bh - 8)
                        ? Cursors.SizeNS
                        : Cursors.Hand;
                }
            };
            border.MouseLeftButtonUp += (_, e) =>
            {
                if (ReferenceEquals(_dragBlock, border))
                {
                    CompleteBlockDrag(e);
                }
            };
            border.LostMouseCapture += (_, _) =>
            {
                if (ReferenceEquals(_dragBlock, border))
                {
                    _dragBlock = null;
                    _dragBlockData = null;
                    _draggingMoved = false;
                    _resizeMode = false;
                    SetZIndex(border, 0);
                }
            };

            SetLeft(border, left);
            SetTop(border, top);
            border.Width = blockWidth;
            border.Height = height;
            _blockRects[block] = new Rect(left, top, blockWidth, height);
            Children.Add(border);
        }
    }

    private ContextMenu BuildBlockContextMenu(ScheduleBlock block)
    {
        var menu = new ContextMenu();
        var isQueue = block.Payload is QueueDefinition;
        var isPaused = block.Payload is QueueDefinition qDef && qDef.SchedulePaused;

        MenuItem MakeItem(string key, string fallback, string action, bool enabled = true)
        {
            var header = Strings.IsReady ? Strings.GetOr(key, fallback) : fallback;
            var item = new MenuItem { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => BlockMenuAction?.Invoke(this, new ScheduleBlockMenuActionEventArgs(block, action));
            return item;
        }

        menu.Items.Add(MakeItem("edit", "Edit...", "edit"));
        menu.Items.Add(MakeItem("start-now", "Start now", "start"));
        menu.Items.Add(MakeItem("skip-next-run", "Skip next run", "skip", enabled: isQueue));
        menu.Items.Add(MakeItem(
            isPaused ? "resume-schedule" : "pause-schedule",
            isPaused ? "Resume schedule" : "Pause schedule",
            "pause",
            enabled: isQueue));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem("delete-schedule", "Delete schedule", "delete"));
        return menu;
    }
}
