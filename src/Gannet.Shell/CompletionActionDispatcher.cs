using Gannet.Core.Engine;
using System.Windows.Threading;

namespace Gannet.Shell;

// Durable completion-action dispatcher. Single guarded loop; reads the outbox,
// claims due actions atomically, executes recognized action types only, and
// records delivery. Dispatcher runs on the UI thread (completion actions open
// dialogs/play sounds); a second invocation cannot overlap a first one.
//
// Delivery policy per action type (documented + tested):
//   CompletionDialog   at-least-once (a restart may re-show a dialog that was
//                      displayed then crashed before ack).
//   CompletionExtras   at-least-once (sound may be re-played; AV/server
//                      timestamp handlers are individually idempotent).
//   AfterDownloadOpen  AT-MOST-ONCE (external command / open action whose
//                      previous result is uncertain on retry; never re-run
//                      after the first attempt, including crashes).
//   QuotaRegister      AT-MOST-ONCE (never double-credit payload bytes to the
//                      quota window).
//   ShutdownOnCompletion AT-MOST-ONCE (never
//                      re-arm a countdown whose result is uncertain).
//   GrabberOfflineRewrite at-least-once (deterministic, idempotent content
//                      rewrite).
//
// TASK 0.97 (F27) — ADDITIVE hook only. The DispatcherTimer below (Start, 500 ms)
// and the single guarded claim/deliver loop (TickAsync) PRE-DATE 0.97 (F7/F11
// precedent) and are left byte-for-byte unchanged: no second loop, no policy
// change. The toast layer merely observes a REAL claimed+delivered action here.
internal sealed class CompletionActionDispatcher
{
    // Published only from the real claim->deliver path (see TickAsync). Never
    // invoked from Start/timer setup, so no event is fabricated by 0.97.
    // Action-type mapping: completion/outbox actions are Completion events; the
    // advisory GrabberOfflineRewrite is a Warning; an unknown action type would
    // be an Error (unreachable here — unknown types are MarkFailed, not delivered).
    // Error toasts for real download failures originate at the shipped Failed
    // call site (MainWindow.xaml.cs:3345), which gates ShowToast directly.
    public static Action<string, Gannet.Core.ToastPreferences.ToastEventType>? ToastEventHook;

    internal static Gannet.Core.ToastPreferences.ToastEventType ToastEventTypeFor(CompletionActionType actionType)
        => actionType switch
        {
            CompletionActionType.CompletionDialog => Gannet.Core.ToastPreferences.ToastEventType.Completion,
            CompletionActionType.CompletionExtras => Gannet.Core.ToastPreferences.ToastEventType.Completion,
            CompletionActionType.QuotaRegister => Gannet.Core.ToastPreferences.ToastEventType.Completion,
            CompletionActionType.AfterDownloadOpen => Gannet.Core.ToastPreferences.ToastEventType.Completion,
            CompletionActionType.ShutdownOnCompletion => Gannet.Core.ToastPreferences.ToastEventType.Completion,
            CompletionActionType.GrabberOfflineRewrite => Gannet.Core.ToastPreferences.ToastEventType.Warning,
            _ => Gannet.Core.ToastPreferences.ToastEventType.Error
        };

    private readonly Dispatcher _dispatcher;
    private readonly DownloadManager _manager;
    private readonly Action<PersistedCompletionAction, DownloadRow> _completeDialog;
    private readonly Action<PersistedCompletionAction, DownloadRow> _shutdownOnCompletion;
    private readonly Action<PersistedCompletionAction, DownloadRow> _grabberRewrite;
    private readonly Action<PersistedCompletionAction, DownloadRow> _quotaRegister;
    private readonly Action<PersistedCompletionAction, DownloadRow> _completionExtras;
    private readonly Action<PersistedCompletionAction, DownloadRow> _afterDownloadOpen;

    private DispatcherTimer? _timer;
    private volatile bool _tickBusy;
    private bool _started;
    // Captured at dispatcher Start (app startup). Historical completions (rows
    // finalized in a PREVIOUS app run) never get fresh intents from this pass:
    // the poll/reconcile paths recover them, and re-firing extras (AV, sound,
    // open action, quota) after an outbox loss would be a false duplicate.
    private DateTimeOffset _runStartedUtc;

    // At-most-once policy lives in Gannet.Core.Engine.CompletionActionPolicy
    // so the decision is unit-tested alongside the outbox.

    public CompletionActionDispatcher(
        Dispatcher dispatcher,
        DownloadManager manager,
        Action<PersistedCompletionAction, DownloadRow> completeDialog,
        Action<PersistedCompletionAction, DownloadRow> shutdownOnCompletion,
        Action<PersistedCompletionAction, DownloadRow> grabberRewrite,
        Action<PersistedCompletionAction, DownloadRow> quotaRegister,
        Action<PersistedCompletionAction, DownloadRow> completionExtras,
        Action<PersistedCompletionAction, DownloadRow> afterDownloadOpen)
    {
        _dispatcher = dispatcher;
        _manager = manager;
        _completeDialog = completeDialog;
        _shutdownOnCompletion = shutdownOnCompletion;
        _grabberRewrite = grabberRewrite;
        _quotaRegister = quotaRegister;
        _completionExtras = completionExtras;
        _afterDownloadOpen = afterDownloadOpen;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _runStartedUtc = DateTimeOffset.UtcNow;
        _timer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _timer.Tick += (_, _) => _ = TickAsync();
        _timer.Start();
    }

    // One due action at a time; the outbox lock serializes claims. Also runs
    // a defensive pass that enqueues intents for any already-verified-
    // complete torrent row with no outbox records: this guarantees the
    // cross-store invariant even if a future code path misses the enqueue.
    public async Task TickAsync()
    {
        if (_tickBusy) return;
        _tickBusy = true;
        try
        {
            DefensiveEnsureIntents();
            while (true)
            {
                var action = CompletionOutbox.TryClaim(DateTimeOffset.UtcNow);
                if (action is null) return;
                try
                {
                    await DispatchAsync(action).ConfigureAwait(false);
                    CompletionOutbox.MarkDelivered(action.Id);
                    // TASK 0.97: observe the REAL delivered action. Additive hook
                    // only — the existing timer, guards and delivery policy are
                    // unchanged. If nobody subscribed (normal launch), this is a
                    // no-op; no toast state is produced here.
                    ToastEventHook?.Invoke(action.Id, ToastEventTypeFor(action.ActionType));
                }
                catch (Exception ex)
                {
                    var sane = ex.Message.Replace('\r', ' ').Replace('\n', ' ');
                    CompletionOutbox.MarkRetry(action.Id, sane, CompletionOutbox.NextRetry(DateTimeOffset.UtcNow, action.Attempts));
                }
            }
        }
        catch
        {
            // Dispatcher-level errors intentionally do not escape the timer.
        }
        finally
        {
            _tickBusy = false;
        }
    }

    private void DefensiveEnsureIntents()
    {
        try
        {
            // Cap work per tick; rows reach this only while seeding/complete.
            foreach (var row in _manager.Rows)
            {
                if (row.PayloadCompleteAtUtc is null) continue;
                if (!IsTorrentLifecycleRow(row)) continue;
                // Historical completions (finalized in a previous app run) are
                // recoverable but never re-fired from here.
                var completedAt = row.CompletedUtc ?? row.PayloadCompleteAtUtc;
                if (completedAt is { } c && c < _runStartedUtc.AddSeconds(-1)) continue;
                if (CompletionOutbox.HasRecordsForCycle(row.JournalPath, row.CycleId)) continue;
                DownloadManager.EnqueuePayloadCompleteIntentsForRow(row);
            }
        }
        catch
        {
            // Defensive only; never blocks dispatch of real actions.
        }
    }

    private static bool IsTorrentLifecycleRow(DownloadRow row)
    {
        if (row.StreamType == "torrent") return true;
        if (!string.IsNullOrWhiteSpace(row.TorrentInfoHash)) return true;
        return row.Url.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase);
    }

    private Task DispatchAsync(PersistedCompletionAction action)
    {
        var row = FindRow(action.RowIdentity);
        if (row is null)
        {
            // Row removed before delivery: nothing to do; drop safely.
            CompletionOutbox.MarkDelivered(action.Id);
            return Task.CompletedTask;
        }
        var atMostOnce = CompletionActionPolicy.IsAtMostOnce(action.ActionType)
                         && action.Attempts > 1;

        switch (action.ActionType)
        {
            case CompletionActionType.CompletionDialog:
                if (!atMostOnce) _completeDialog(action, row);
                return Task.CompletedTask;
            case CompletionActionType.CompletionExtras:
                if (!atMostOnce) _completionExtras(action, row);
                return Task.CompletedTask;
            case CompletionActionType.AfterDownloadOpen:
                if (!atMostOnce) _afterDownloadOpen(action, row);
                return Task.CompletedTask;
            case CompletionActionType.QuotaRegister:
                if (!atMostOnce) _quotaRegister(action, row);
                return Task.CompletedTask;
            case CompletionActionType.ShutdownOnCompletion:
                if (!atMostOnce) _shutdownOnCompletion(action, row);
                return Task.CompletedTask;
            case CompletionActionType.GrabberOfflineRewrite:
                if (!atMostOnce) _grabberRewrite(action, row);
                return Task.CompletedTask;
            default:
                // Unknown/corrupt action types are never executed.
                CompletionOutbox.MarkFailed(action.Id, $"Unsupported action type {action.ActionType}");
                return Task.CompletedTask;
        }
    }

    private DownloadRow? FindRow(string rowIdentity)
    {
        try
        {
            return _manager.Rows.FirstOrDefault(r => string.Equals(r.JournalPath, rowIdentity, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    internal static IReadOnlyList<CompletionActionType> DefaultPayloadCompleteActions { get; } =
    [
        CompletionActionType.CompletionExtras,
        CompletionActionType.CompletionDialog,
        CompletionActionType.QuotaRegister,
        CompletionActionType.AfterDownloadOpen,
        CompletionActionType.GrabberOfflineRewrite
    ];

    public static IReadOnlyList<CompletionActionType> IntentsFor(DownloadRow row)
    {
        var list = new List<CompletionActionType>(DefaultPayloadCompleteActions)
        {
            CompletionActionType.ShutdownOnCompletion
        };
        return list;
    }

    internal static IReadOnlyList<CompletionActionType> AllActionTypesForTests =>
        new List<CompletionActionType>
        {
            CompletionActionType.CompletionExtras,
            CompletionActionType.CompletionDialog,
            CompletionActionType.QuotaRegister,
            CompletionActionType.AfterDownloadOpen,
            CompletionActionType.GrabberOfflineRewrite,
            CompletionActionType.ShutdownOnCompletion
        };
}
