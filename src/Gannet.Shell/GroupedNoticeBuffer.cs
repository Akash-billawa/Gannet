using System;
using System.Collections.Generic;

namespace Gannet.Shell;

internal sealed class GroupedNoticeBuffer
{
    public static readonly TimeSpan GroupWindow = TimeSpan.FromSeconds(5);

    private readonly Func<DateTimeOffset> _clock;
    private PendingGroup? _completions;
    private PendingGroup? _errors;

    private sealed class PendingGroup
    {
        public DateTimeOffset FirstAt;
        public List<DownloadRow> Rows = new();
        public List<string> Reasons = new();
    }

    public GroupedNoticeBuffer(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public int PendingCompletionCount => _completions?.Rows.Count ?? 0;

    public int PendingErrorCount => _errors?.Rows.Count ?? 0;

    public void AddCompletion(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (_completions is not null && _completions.Rows.Contains(row))
        {
            return;
        }

        _completions ??= new PendingGroup { FirstAt = _clock() };
        _completions.Rows.Add(row);
    }

    public void AddError(DownloadRow row, string reason)
    {
        ArgumentNullException.ThrowIfNull(row);

        if (_errors is not null && _errors.Rows.Contains(row))
        {
            return;
        }

        _errors ??= new PendingGroup { FirstAt = _clock() };
        _errors.Rows.Add(row);
        _errors.Reasons.Add(reason ?? string.Empty);
    }

    public bool FlushDue(
        Action<IReadOnlyList<DownloadRow>> onCompletions,
        Action<IReadOnlyList<DownloadRow>, IReadOnlyList<string>> onErrors)
    {
        ArgumentNullException.ThrowIfNull(onCompletions);
        ArgumentNullException.ThrowIfNull(onErrors);

        var now = _clock();
        var flushed = false;

        if (_completions is not null && now - _completions.FirstAt >= GroupWindow)
        {
            var rows = _completions.Rows;
            _completions = null;
            onCompletions(rows);
            flushed = true;
        }

        if (_errors is not null && now - _errors.FirstAt >= GroupWindow)
        {
            var rows = _errors.Rows;
            var reasons = _errors.Reasons;
            _errors = null;
            onErrors(rows, reasons);
            flushed = true;
        }

        return flushed;
    }

    public void Clear()
    {
        _completions = null;
        _errors = null;
    }

    public static string FormatCompletionNotice(IReadOnlyList<DownloadRow> rows)
    {
        if (rows is null || rows.Count == 0)
        {
            return string.Empty;
        }

        if (rows.Count == 1)
        {
            return $"Finished: {rows[0].FileNameText}";
        }

        return BackgroundNotificationQueue.FormatLocalizedOr(
            "downloads-finished-count",
            "{0} downloads finished",
            rows.Count);
    }

    public static string FormatErrorNotice(IReadOnlyList<DownloadRow> rows, IReadOnlyList<string> reasons)
    {
        if (rows is null || rows.Count == 0)
        {
            return string.Empty;
        }

        if (rows.Count == 1)
        {
            var name = rows[0].FileNameText;
            var reason = reasons is { Count: > 0 } ? reasons[0] : string.Empty;
            return string.IsNullOrWhiteSpace(reason) ? $"Failed: {name}" : $"Failed: {name} \u2014 {reason}";
        }

        return BackgroundNotificationQueue.FormatLocalizedOr(
            "downloads-failed-count",
            "{0} downloads failed",
            rows.Count);
    }
}
