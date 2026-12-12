using System;
using System.Collections.Generic;
using System.Globalization;

namespace Gannet.Shell;

internal enum QueuedNotificationKind
{
    Completion,
    Error,
    UpdateAvailable,
    ClipboardOffer,
    Tip
}

internal sealed record QueuedNotification(
    QueuedNotificationKind Kind,
    DownloadRow? Row,
    string Message,
    string? ClipboardUrl,
    DateTimeOffset QueuedAt);

internal sealed class BackgroundNotificationQueue
{
    private readonly List<QueuedNotification> _entries = new();

    public int PendingCount => _entries.Count;

    public bool IsEmpty => _entries.Count == 0;

    public void Enqueue(QueuedNotification entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        _entries.Add(entry);
    }

    public void EnqueueCompletion(DownloadRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        Enqueue(new QueuedNotification(
            QueuedNotificationKind.Completion,
            row,
            row.FileNameText ?? string.Empty,
            null,
            DateTimeOffset.UtcNow));
    }

    public void EnqueueError(DownloadRow row, string reason)
    {
        ArgumentNullException.ThrowIfNull(row);
        Enqueue(new QueuedNotification(
            QueuedNotificationKind.Error,
            row,
            reason ?? string.Empty,
            null,
            DateTimeOffset.UtcNow));
    }

    public void EnqueueUpdate(string message)
    {
        Enqueue(new QueuedNotification(
            QueuedNotificationKind.UpdateAvailable,
            null,
            message ?? string.Empty,
            null,
            DateTimeOffset.UtcNow));
    }

    public void EnqueueClipboard(string url)
    {
        Enqueue(new QueuedNotification(
            QueuedNotificationKind.ClipboardOffer,
            null,
            string.Empty,
            url,
            DateTimeOffset.UtcNow));
    }

    public void EnqueueTip()
    {
        Enqueue(new QueuedNotification(
            QueuedNotificationKind.Tip,
            null,
            string.Empty,
            null,
            DateTimeOffset.UtcNow));
    }

    public IReadOnlyList<QueuedNotification> Snapshot() => _entries.ToArray();

    public IReadOnlyList<QueuedNotification> Drain(Func<QueuedNotification, bool>? isStillValid = null)
    {
        if (_entries.Count == 0)
        {
            return Array.Empty<QueuedNotification>();
        }

        var snapshot = _entries.ToArray();
        _entries.Clear();

        if (isStillValid is null)
        {
            return snapshot;
        }

        var valid = new List<QueuedNotification>(snapshot.Length);
        foreach (var entry in snapshot)
        {
            if (isStillValid(entry))
            {
                valid.Add(entry);
            }
        }

        return valid;
    }

    public void Clear() => _entries.Clear();

    public static string FormatSummary(IReadOnlyList<QueuedNotification> entries)
    {
        if (entries is null || entries.Count == 0)
        {
            return string.Empty;
        }

        var completions = new List<QueuedNotification>();
        var errors = new List<QueuedNotification>();
        var updates = new List<QueuedNotification>();
        var clipboardCount = 0;
        var hasTip = false;

        foreach (var entry in entries)
        {
            switch (entry.Kind)
            {
                case QueuedNotificationKind.Completion:
                    completions.Add(entry);
                    break;
                case QueuedNotificationKind.Error:
                    errors.Add(entry);
                    break;
                case QueuedNotificationKind.UpdateAvailable:
                    updates.Add(entry);
                    break;
                case QueuedNotificationKind.ClipboardOffer:
                    clipboardCount++;
                    break;
                case QueuedNotificationKind.Tip:
                    hasTip = true;
                    break;
            }
        }

        var lines = new List<string>();

        if (completions.Count == 1)
        {
            var c = completions[0];
            var name = !string.IsNullOrEmpty(c.Row?.FileNameText) ? c.Row.FileNameText : c.Message;
            lines.Add($"Finished: {name}");
        }
        else if (completions.Count > 1)
        {
            lines.Add(FormatLocalizedOr("downloads-finished-count", "{0} downloads finished", completions.Count));
        }

        if (errors.Count == 1)
        {
            var e = errors[0];
            var name = e.Row?.FileNameText ?? string.Empty;
            var reason = e.Message;
            lines.Add(string.IsNullOrWhiteSpace(reason) ? $"Failed: {name}" : $"Failed: {name} \u2014 {reason}");
        }
        else if (errors.Count > 1)
        {
            lines.Add(FormatLocalizedOr("downloads-failed-count", "{0} downloads failed", errors.Count));
        }

        foreach (var u in updates)
        {
            lines.Add(u.Message ?? string.Empty);
        }

        if (clipboardCount == 1)
        {
            lines.Add(GetLocalizedOr("clipboard-link-waiting", "A clipboard link is waiting for review."));
        }
        else if (clipboardCount > 1)
        {
            lines.Add(FormatLocalizedOr(
                "clipboard-links-waiting-count",
                "{0} clipboard links are waiting for review.",
                clipboardCount));
        }

        if (hasTip)
        {
            lines.Add(GetLocalizedOr("tip-of-the-day-waiting", "Tip of the day is waiting."));
        }

        return string.Join(Environment.NewLine, lines);
    }

    internal static string GetLocalizedOr(string key, string englishFallback)
    {
        try
        {
            if (Strings.IsReady)
            {
                return Strings.GetOr(key, englishFallback);
            }
        }
        catch
        {
            // Fall back to English literal when Strings is unavailable.
        }

        return englishFallback;
    }

    internal static string FormatLocalizedOr(string key, string englishFallbackFormat, params object?[] args)
    {
        try
        {
            if (Strings.IsReady)
            {
                var formatted = Strings.Format(key, args);
                if (!string.IsNullOrWhiteSpace(formatted) && !string.Equals(formatted, key, StringComparison.Ordinal))
                {
                    return formatted;
                }
            }
        }
        catch
        {
            // Fall back to English literal when Strings is unavailable.
        }

        return string.Format(CultureInfo.InvariantCulture, englishFallbackFormat, args);
    }
}
