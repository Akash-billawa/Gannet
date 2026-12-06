using Gannet.Core.Security;

namespace Gannet.Core.Engine;

public sealed record SegmentAssignment(
    int SegmentIndex,
    long StartOffset,
    long EndOffset,        // inclusive; -1 for unknown-length single stream
    long ConfirmedOffset)  // next byte to write
{
    public long RemainingBytes => EndOffset >= ConfirmedOffset ? EndOffset - ConfirmedOffset + 1 : 0;
}

/// <summary>
/// WP-2.1 dynamic work-stealing planner (REQ-ENG-002/003). All mutations are
/// lock-protected so the segment union always partitions [0..TotalBytes-1].
/// </summary>
public sealed class SegmentScheduler
{
    public const long DefaultMinSplitRemainingBytes = 1_048_576;
    public const long SegmentationThresholdBytes = 2_097_152;

    private readonly object _gate = new();
    private readonly Dictionary<int, SegmentAssignment> _segments = new();
    private readonly HashSet<int> _inFlight = new();
    private int _nextIndex;
    private readonly long _totalBytes;      // -1 for unknown length
    private readonly bool _supportsRange;
    private readonly int _effectiveMaxSegments;
    private readonly long _minSplitRemainingBytes;
    private bool _segmentationDisabled;

    public SegmentScheduler(long totalBytes, bool supportsRange, int effectiveMaxSegments,
        long minSplitRemainingBytes = DefaultMinSplitRemainingBytes, long initialConfirmedOffset = 0)
    {
        _totalBytes = totalBytes;
        _supportsRange = supportsRange;
        _effectiveMaxSegments = Math.Clamp(effectiveMaxSegments, 1, ResourceLimitsPolicy.Default.MaxSegmentsPerDownload);
        _minSplitRemainingBytes = Math.Max(1, minSplitRemainingBytes);
        var end = totalBytes > 0 ? totalBytes - 1 : -1;
        var confirmed = Math.Clamp(initialConfirmedOffset, 0, end >= 0 ? end + 1 : 0);
        _segments[0] = new SegmentAssignment(0, 0, end, confirmed);
        _nextIndex = 1;
    }

    public bool SegmentationEnabled => !_segmentationDisabled && _supportsRange && _totalBytes > SegmentationThresholdBytes
        && _effectiveMaxSegments > 1;

    /// <summary>Adaptive fallback: abandon segmentation and restart one clean single stream.</summary>
    public void DisableSegmentationAndReset()
    {
        lock (_gate)
        {
            _segmentationDisabled = true;
            _segments.Clear();
            _inFlight.Clear();
            var end = _totalBytes > 0 ? _totalBytes - 1 : -1;
            _segments[0] = new SegmentAssignment(0, 0, end, 0);
            _nextIndex = 1;
        }
    }

    public IReadOnlyList<SegmentAssignment> Snapshot()
    {
        lock (_gate) return _segments.Values.OrderBy(s => s.StartOffset).Select(Clone).ToArray();
    }

    public SegmentAssignment? GetSegment(int index)
    {
        lock (_gate) return _segments.TryGetValue(index, out var s) ? Clone(s) : null;
    }

    public long GetCurrentEndOffset(int index)
    {
        lock (_gate) return _segments.TryGetValue(index, out var s) ? s.EndOffset : -2;
    }

    public void UpdateProgress(int index, long confirmedOffset)
    {
        lock (_gate)
        {
            if (!_segments.TryGetValue(index, out var s)) return;
            var max = s.EndOffset >= 0 ? s.EndOffset + 1 : long.MaxValue;
            _segments[index] = s with { ConfirmedOffset = Math.Min(confirmedOffset, max) };
        }
    }

    /// <summary>
    /// Attempts to give an idle worker fresh work by splitting the active
    /// segment with the largest remaining unconfirmed range.
    /// </summary>
    public bool TryClaimOrStealSegment(int maxActiveSegments, out SegmentAssignment? claimed)
    {
        claimed = null;
        lock (_gate)
        {
            if (_segments.Count >= Math.Clamp(maxActiveSegments, 1, ResourceLimitsPolicy.Default.MaxSegmentsPerDownload)) return false;
            if (!SegmentationEnabled) return false;

            var donor = _segments.Values
                .Where(s => s.EndOffset >= 0 && s.RemainingBytes >= _minSplitRemainingBytes)
                .OrderByDescending(s => s.RemainingBytes)
                .FirstOrDefault();
            if (donor is null) return false;

            var midpoint = donor.ConfirmedOffset + donor.RemainingBytes / 2;
            if (midpoint > donor.EndOffset) return false;

            var donorEnd = midpoint - 1;
            _segments[donor.SegmentIndex] = donor with { EndOffset = donorEnd };
            var newIndex = _nextIndex++;
            var created = new SegmentAssignment(newIndex, midpoint, donor.EndOffset, midpoint);
            _segments[newIndex] = created;
            _inFlight.Add(newIndex);
            claimed = Clone(created);
            return true;
        }
    }

    /// <summary>Exclusively claims an existing unfinished segment for a worker.</summary>
    public bool TryTakeSegment(out SegmentAssignment? claimed)
    {
        claimed = null;
        lock (_gate)
        {
            var candidate = _segments.Values
                .Where(s => !_inFlight.Contains(s.SegmentIndex) && (s.EndOffset < 0 || s.ConfirmedOffset <= s.EndOffset))
                .OrderByDescending(s => s.RemainingBytes)
                .FirstOrDefault();
            if (candidate is null) return false;
            _inFlight.Add(candidate.SegmentIndex);
            claimed = Clone(candidate);
            return true;
        }
    }

    public void CompleteSegment(int segmentIndex)
    {
        lock (_gate) _inFlight.Remove(segmentIndex);
    }

    public bool AllComplete
    {
        get
        {
            lock (_gate) return _segments.Values.All(s => s.EndOffset < 0 || s.ConfirmedOffset > s.EndOffset);
        }
    }

    /// <summary>Zero-gap / zero-overlap verification over [0..TotalBytes-1].</summary>
    public bool HasContiguousCoverage()
    {
        lock (_gate)
        {
            if (_totalBytes <= 0) return _segments.Count == 1;
            var cursor = 0L;
            foreach (var s in _segments.Values.OrderBy(s => s.StartOffset))
            {
                if (s.StartOffset != cursor) return false;
                cursor = s.EndOffset + 1;
            }
            return cursor == _totalBytes;
        }
    }

    private static SegmentAssignment Clone(SegmentAssignment s) => new(s.SegmentIndex, s.StartOffset, s.EndOffset, s.ConfirmedOffset);
}
