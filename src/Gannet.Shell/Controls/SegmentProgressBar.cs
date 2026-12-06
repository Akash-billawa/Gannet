using System.Windows;
using System.Windows.Media;

namespace Gannet.Shell.Controls;

// A single-pass progress bar for a segmented transfer. The overall track is
// painted once, then every connection chunk is filled in the same OnRender
// pass - no per-connection visuals, no layout work while transferring.
public sealed class SegmentProgressBar : FrameworkElement
{
    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(SegmentProgressBar),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender, null, CoerceProgress));

    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IReadOnlyList<DownloadSegment>), typeof(SegmentProgressBar),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(SegmentProgressBar),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BarBrushProperty = DependencyProperty.Register(
        nameof(BarBrush), typeof(Brush), typeof(SegmentProgressBar),
        new FrameworkPropertyMetadata(Brushes.DodgerBlue, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(SegmentProgressBar),
        new FrameworkPropertyMetadata(Brushes.DimGray, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public IReadOnlyList<DownloadSegment>? Segments
    {
        get => (IReadOnlyList<DownloadSegment>?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public bool IsActive
    {
        get => (bool)GetValue(IsActiveProperty);
        set => SetValue(IsActiveProperty, value);
    }

    public Brush BarBrush
    {
        get => (Brush)GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    private static object CoerceProgress(DependencyObject d, object baseValue)
        => Math.Clamp((double)baseValue, 0d, 1d);

    protected override void OnRender(DrawingContext drawingContext)
    {
        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0) return;

        var radius = height / 2d;
        drawingContext.DrawRoundedRectangle(TrackBrush, null, new Rect(0, 0, width, height), radius, radius);

        var segments = Segments;
        if (segments is { Count: > 0 })
        {
            var gap = Math.Min(1d, width / Math.Max(segments.Count, 1) * 0.06);
            foreach (var segment in segments)
            {
                if (segment.End <= segment.Start || segment.Ratio <= 0) continue;
                var start = Math.Clamp(segment.Start, 0d, 1d) * width;
                var end = Math.Clamp(segment.End, 0d, 1d) * width;
                var available = Math.Max(end - start - gap, 0d);
                var filled = available * Math.Clamp(segment.Ratio, 0d, 1d);
                if (filled <= 0.15) continue;
                var chunkRadius = Math.Min(radius, filled / 2d);
                drawingContext.DrawRoundedRectangle(
                    BarBrush, null,
                    new Rect(start + gap / 2d, 0, Math.Max(filled, 1d), height),
                    chunkRadius, chunkRadius);
            }
            return;
        }

        var progress = Math.Clamp(Progress, 0d, 1d);
        if (progress <= 0) return;
        var fill = Math.Max(width * progress, height);
        drawingContext.DrawRoundedRectangle(BarBrush, null, new Rect(0, 0, Math.Min(fill, width), height), radius, radius);
    }
}
