using System.Diagnostics.CodeAnalysis;
using Gannet.Core.Models;

namespace Gannet.Shell;

internal enum CaptureDecision
{
    OpenNew,
    ActivateExisting,
    Queue
}

internal sealed class WindowCoordinator
{
    private readonly object _completeLock = new();
    private string? _openCaptureUrl;
    private readonly LinkedList<CaptureItem> _pendingCaptures = new();
    private int _intakeCompleted;

    internal Dictionary<DownloadRow, DownloadProgressDialog> ProgressDialogs { get; } = new();
    internal Dictionary<DownloadRow, DownloadCompleteDialog> CompleteDialogs { get; } = new();

    internal int PendingCaptureCount => _pendingCaptures.Count;
    internal int CurrentCapturePosition => _openCaptureUrl is null ? 0 : _intakeCompleted + 1;
    internal int TotalCaptures => _intakeCompleted + (_openCaptureUrl is not null ? 1 : 0) + _pendingCaptures.Count;

    internal CaptureDecision DecideCapture(string incomingUrl)
    {
        if (_openCaptureUrl is null)
        {
            return CaptureDecision.OpenNew;
        }

        if (string.Equals(_openCaptureUrl, incomingUrl, StringComparison.OrdinalIgnoreCase))
        {
            return CaptureDecision.ActivateExisting;
        }

        return CaptureDecision.Queue;
    }

    internal bool TryBeginCapture(string url)
    {
        if (_openCaptureUrl is not null)
        {
            return false;
        }

        _openCaptureUrl = url;
        return true;
    }

    internal void EnqueueCapture(CaptureItem item)
    {
        if (_openCaptureUrl is not null &&
            string.Equals(_openCaptureUrl, item.Url, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        foreach (var pending in _pendingCaptures)
        {
            if (string.Equals(pending.Url, item.Url, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }

        _pendingCaptures.AddLast(item);
    }

    // Cancel and accept both advance to the next queued capture; CancelAllCaptures is the only clear path.
    internal string? CompleteCapture(bool accepted)
    {
        return TryCompleteCapture(accepted, out var nextItem) ? nextItem.Url : null;
    }

    // Cancel and accept both advance to the next queued capture; CancelAllCaptures is the only clear path.
    internal bool TryCompleteCapture(bool accepted, [NotNullWhen(true)] out CaptureItem? nextItem)
    {
        _ = accepted;
        if (_openCaptureUrl is not null)
        {
            _intakeCompleted++;
            _openCaptureUrl = null;
        }

        if (_pendingCaptures.First is { } first)
        {
            var next = first.Value;
            _pendingCaptures.RemoveFirst();
            _openCaptureUrl = next.Url;
            nextItem = next;
            return true;
        }

        _intakeCompleted = 0;
        nextItem = null;
        return false;
    }

    internal void CancelAllCaptures()
    {
        _openCaptureUrl = null;
        _pendingCaptures.Clear();
        _intakeCompleted = 0;
    }

    internal void ClearCaptures() => CancelAllCaptures();

    internal void FailCurrentCapture(CaptureItem item)
    {
        _openCaptureUrl = null;
        foreach (var pending in _pendingCaptures)
        {
            if (string.Equals(pending.Url, item.Url, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
        _pendingCaptures.AddFirst(item);
    }

    internal void SyncProgress(
        IReadOnlyList<DownloadRow> running,
        string progressStartView,
        bool dialogUiEnabled,
        Func<DownloadRow, DownloadProgressDialog> factory,
        IReadOnlyCollection<DownloadRow> allRows)
    {
        if (!dialogUiEnabled || progressStartView == "never")
        {
            foreach (var dialog in ProgressDialogs.Values.ToList())
            {
                dialog.CloseForTerminal();
            }
            return;
        }

        foreach (var row in running)
        {
            if (ProgressDialogs.ContainsKey(row) || row.StartedUtc is null) continue;
            var dialog = factory(row);
            ProgressDialogs[row] = dialog;
            dialog.Closed += (_, _) => ProgressDialogs.Remove(row);
            dialog.Show();
            if (progressStartView == "minimized")
            {
                dialog.WindowState = System.Windows.WindowState.Minimized;
            }
        }

        foreach (var pair in ProgressDialogs.ToList())
        {
            var row = pair.Key;
            if (!allRows.Contains(row) ||
                row.State is DownloadState.Completed or DownloadState.Cancelled or DownloadState.Error)
            {
                var dialog = pair.Value;
                if (allRows.Contains(row)
                    && dialog.IsVisible
                    && dialog.WindowState != System.Windows.WindowState.Minimized
                    && !(row.State == DownloadState.Completed && row.CloseProgressOnComplete))
                {
                    dialog.KeepForTerminal();
                }
                else
                {
                    dialog.CloseForTerminal();
                }
            }
        }
    }

    internal bool ShowComplete(
        DownloadRow row,
        bool wantsDialog,
        bool dialogUiEnabled,
        bool sessionFresh,
        bool rowInStore,
        Func<DownloadRow, DownloadCompleteDialog> factory)
    {
        if (!dialogUiEnabled || !wantsDialog || !sessionFresh)
        {
            return false;
        }

        lock (_completeLock)
        {
            if (CompleteDialogs.ContainsKey(row)) return false;
            if (!rowInStore) return false;
            var dialog = factory(row);
            if (!CompleteDialogs.TryAdd(row, dialog)) return false;
            dialog.Closed += (_, _) =>
            {
                lock (_completeLock)
                {
                    CompleteDialogs.Remove(row);
                }
            };
            dialog.Show();
            return true;
        }
    }

    internal void CloseCompleteForRow(DownloadRow row)
    {
        lock (_completeLock)
        {
            if (CompleteDialogs.Remove(row, out var dialog))
            {
                dialog.Close();
            }
        }
    }

    internal bool HasComplete(DownloadRow row)
    {
        lock (_completeLock)
        {
            return CompleteDialogs.ContainsKey(row);
        }
    }

    internal bool HasProgress(DownloadRow row) => ProgressDialogs.ContainsKey(row);
}
