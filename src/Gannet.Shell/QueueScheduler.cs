using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Gannet.Core.Engine;
using Gannet.Core.Models;
using Gannet.Core.Queues;
using Gannet.Core.Rules;
using Gannet.Core.Schedules;
using Gannet.Core.ToastPreferences;

namespace Gannet.Shell;

// Feature 2: per-queue scheduler. The built-in "General" lane is the main
// download queue; any other lane is a custom queue. A queue can start once a
// day or repeatedly (periodic sync) inside its start/stop window, retries
// failed rows at the end of the queue, and runs an after-download action when
// the queue drains. Manual Stop never triggers an after-action.
public partial class MainWindow
{
    private sealed class QueueRuntime
    {
        public bool Active;
        public DateTime StartedLocal;
        public DateTime? StopAt;
        public DateTime? LastPeriodicStart;
        public int StartCount;
        public DateTimeOffset? LastSlotStartUtc;
        public bool AfterActionAllowed;
        public bool AfterActionDone;
        public int Retries;
        public HashSet<DownloadRow> Tracked = new();
        public Dictionary<DownloadRow, int> RetryAttempts = new();
        public Dictionary<DownloadRow, DateTime> RetryDue = new();
    }

    internal Func<DateTime> QueueClock { get; set; } = () => DateTime.Now;
    internal TimeZoneInfo QueueTimeZone { get; set; } = TimeZoneInfo.Local;
    internal void EvaluateQueueForTests(QueueDefinition def, DateTime now) => EvaluateQueue(def, now);
    internal bool IsQueueActiveForTests(string queueName) => _queueRuntime.TryGetValue(queueName, out var rt) && rt.Active;
    internal int QueueStartCountForTests(string queueName) => _queueRuntime.TryGetValue(queueName, out var rt) ? rt.StartCount : 0;
    internal void SetRunStartedUtcForTests(DateTime utc) => _runStartedUtc = DateTime.SpecifyKind(utc, DateTimeKind.Utc);

    private readonly Dictionary<string, QueueRuntime> _queueRuntime = new(StringComparer.Ordinal);
    private DispatcherTimer? _queueSchedulerTimer;
    private bool _queueSchedulerTickBusy;
    private WakeTimerService? _wakeTimer;
    private WindowsEnvironmentFactProvider? _envFactProvider;

    private const uint EsContinuous = 0x80000000u;
    private const uint EsSystemRequired = 0x00000001u;

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint esFlags);

    private void InitializeQueueScheduler()
    {
        EnsureQueueDefinitions();
        _manager.RowFinished += row =>
        {
            if (Dispatcher.CheckAccess()) HandleQueueRowFinished(row);
            else Dispatcher.BeginInvoke(DispatcherPriority.Background, () => HandleQueueRowFinished(row));
        };
        _queueSchedulerTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _queueSchedulerTimer.Tick += OnQueueSchedulerTick;
        _queueSchedulerTimer.Start();
        ScheduleNextWake();
    }

    private DateTime QueueNowUtc()
    {
        var wall = DateTime.SpecifyKind(QueueClock(), DateTimeKind.Unspecified);
        return new DateTimeOffset(wall, QueueTimeZone.GetUtcOffset(wall)).UtcDateTime;
    }

    private void OnQueueSchedulerTick(object? sender, EventArgs e)
    {
        if (_queueSchedulerTickBusy) return;
        _queueSchedulerTickBusy = true;
        try
        {
            ResumeAfterQuotaDayRoll();
            _manager.ReleaseDueScheduledRows(QueueNowUtc());
            var now = QueueClock();
            foreach (var def in _settings.Queues.ToList())
            {
                EvaluateQueue(def, now);
            }
            RefreshKeepAwake();
        }
        finally
        {
            _queueSchedulerTickBusy = false;
        }
    }

    private void ResumeAfterQuotaDayRoll()
    {
        var today = QuotaResumePolicy.WindowKey(DateTime.Today);
        // Only a genuine window roll frees the queue. Re-pumping on every tick
        // would start deferred (Add Later / CLI /a) rows within a second of them
        // being added, which is exactly what "deferred" promises not to do.
        var before = QuotaWindowStamp(_settings);
        _manager.EnsureQuotaWindow(_settings);
        var rolled = !string.Equals(before, QuotaWindowStamp(_settings), StringComparison.Ordinal);
        // A new window (day, or hour when the hourly meter is selected) frees
        // only the rows the quota itself stopped. A user paused row and a row
        // held for a browser click stay paused regardless of the quota.
        var quotaReached = _manager.QuotaReached(_settings);
        if (!quotaReached)
        {
            if (rolled) _manager.PumpQueued();
            foreach (var pair in _queueRuntime)
            {
                if (!pair.Value.Active) continue;
                foreach (var row in pair.Value.Tracked.ToList())
                {
                    if (QuotaResumePolicy.ShouldResumeOnWindowRoll(
                            isTracked: true,
                            isPresent: _manager.Rows.Contains(row),
                            isPaused: row.State == DownloadState.Paused,
                            manualPause: row.ManualPause,
                            isHeld: row.IsHeld,
                            quotaReached: quotaReached))
                    {
                        _manager.Resume(row);
                    }
                    else if (row.State == DownloadState.Paused)
                    {
                        LogQueueScheduler($"QUOTA_KEEP queue={row.Queue} file={row.FileNameText} " +
                            $"reason={QuotaResumePolicy.Classify(row.ManualPause, row.IsHeld, true)}");
                    }
                }
            }
        }
        LogQueueScheduler($"QUOTA_DAY={today}");
    }

    /// <summary>The stamp the active quota window is keyed on (day or hour).</summary>
    private static string QuotaWindowStamp(AppSettings settings)
        => string.Equals(settings.QuotaWindow, "hour", StringComparison.OrdinalIgnoreCase)
            ? settings.QuotaHourStamp
            : settings.QuotaDayStamp;

    private void EvaluateQueue(QueueDefinition def, DateTime now)
    {
        if (def is null || string.IsNullOrWhiteSpace(def.Name)) return;
        var rt = RuntimeFor(def.Name);

        if (rt.Active && rt.StopAt is { } stopAt && now >= stopAt)
        {
            StopQueueInternal(def.Name, manual: false);
            return;
        }

        ProcessRetries(def, rt, now);
        if (rt.Active)
        {
            if (QueueDrained(rt))
            {
                rt.Active = false;
                rt.StopAt = null;
                var action = rt.AfterActionAllowed && !rt.AfterActionDone;
                rt.AfterActionDone = true;
                rt.Tracked.Clear();
                if (action) RunQueueAfterAction(def);
                LogQueueScheduler($"DRAIN queue={def.Name}");
            }
            return;
        }

        if (def.SchedulePaused) return;
        if (!TryParseClock(def.StartTime, out var start)) return;
        var hasStop = TryParseClock(def.StopTime, out var stop) && stop != start;

        var tz = QueueTimeZone;
        var wallNow = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);
        var nowUtc = new DateTimeOffset(wallNow, tz.GetUtcOffset(wallNow));
        var days = (ScheduleDays)def.Days & ScheduleDays.EveryDay;
        var windows = QueueWindowCalculator.GetWindows(
            days,
            TimeOnly.FromTimeSpan(start),
            hasStop ? TimeOnly.FromTimeSpan(stop) : null,
            nowUtc.AddDays(-2),
            nowUtc.AddDays(2),
            tz);
        var window = windows.FirstOrDefault(occ => occ.StartUtc <= nowUtc && nowUtc < occ.EndUtc);
        if (window is null) return;

        var slotKey = window.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (!string.IsNullOrEmpty(def.OneTimeDate) && !string.Equals(def.OneTimeDate, slotKey, StringComparison.Ordinal)) return;
        if (string.Equals(def.MissedPolicy, "skip", StringComparison.OrdinalIgnoreCase)
            && window.StartUtc < new DateTimeOffset(_runStartedUtc, TimeSpan.Zero).AddSeconds(1))
        {
            if (!def.IsPeriodic)
            {
                def.LastStartDay = slotKey;
                _settings.Save();
            }
            LogQueueScheduler($"SKIP_MISSED queue={def.Name} slot={slotKey}");
            return;
        }

        if (def.DontRunOnMetered && IsMeteredNow())
        {
            LogQueueScheduler($"METERED_SKIP queue={def.Name}");
            return;
        }

        if (!HasStartableWork(def.Name)) return;

        if (def.IsPeriodic)
        {
            var period = TimeSpan.FromMinutes(Math.Max(1, def.PeriodMinutes));
            if (rt.LastPeriodicStart is { } last && now - last < period) return;
            if (StartQueueInternal(def, now, includeErrors: false, includeHeld: false))
            {
                rt.LastPeriodicStart = now;
                rt.StartCount++;
                rt.LastSlotStartUtc = window.StartUtc;
                if (string.Equals(def.OneTimeDate, slotKey, StringComparison.Ordinal))
                {
                    def.OneTimeDate = "";
                    _settings.Save();
                }
                LogQueueScheduler($"START periodic queue={def.Name} rows={rt.Tracked.Count}");
            }
            return;
        }

        if (rt.LastSlotStartUtc == window.StartUtc) return;
        if (string.Equals(def.LastStartDay, slotKey, StringComparison.Ordinal)) return;
        if (StartQueueInternal(def, now, includeErrors: false, includeHeld: false))
        {
            rt.StartCount++;
            rt.LastSlotStartUtc = window.StartUtc;
            def.LastStartDay = slotKey;
            if (string.Equals(def.OneTimeDate, slotKey, StringComparison.Ordinal))
                def.OneTimeDate = "";
            _settings.Save();
            LogQueueScheduler($"START daily queue={def.Name} rows={rt.Tracked.Count}");
        }
    }

    private bool IsMeteredNow()
    {
        try
        {
            return (_envFactProvider ??= new WindowsEnvironmentFactProvider())
                .Read(DateTimeOffset.UtcNow).Metered == TriBool.True;
        }
        catch
        {
            return false;
        }
    }

    private void RefreshKeepAwake()
    {
        var awake = false;
        try
        {
            awake = _settings.Queues.Any(d =>
                d.KeepAwakeWhileRunning
                && !string.IsNullOrWhiteSpace(d.Name)
                && _queueRuntime.TryGetValue(d.Name, out var rt)
                && rt.Active);
        }
        catch { }
        try
        {
            SetThreadExecutionState(awake ? (EsContinuous | EsSystemRequired) : EsContinuous);
        }
        catch { }
    }

    private void ProcessRetries(QueueDefinition def, QueueRuntime rt, DateTime now)
    {
        if (!rt.Active || rt.RetryDue.Count == 0) return;
        foreach (var pair in rt.RetryDue.ToList())
        {
            if (pair.Value > now) continue;
            rt.RetryDue.Remove(pair.Key);
            var row = pair.Key;
            if (!_manager.Rows.Contains(row) || row.State != DownloadState.Error)
            {
                rt.RetryAttempts.Remove(row);
                rt.Tracked.Remove(row);
                continue;
            }
            if (_manager.RetryRow(row))
            {
                LogQueueScheduler($"RETRY queue={def.Name} attempts={rt.RetryAttempts.GetValueOrDefault(row)} file={row.FileNameText}");
            }
        }
    }

    private bool QueueDrained(QueueRuntime rt)
    {
        if (_manager.QuotaReached(_settings)) return false;
        if (rt.RetryDue.Count > 0) return false;
        foreach (var row in rt.Tracked)
        {
            if (!_manager.Rows.Contains(row)) continue;
            if (row.State == DownloadState.Completed) continue;
            // A row the user paused by hand is out of the lane's reach: the
            // scheduler waits for it rather than retrying over it, and the lane
            // can still drain (and run its after-action) because the paused row
            // is the user's decision, not a failed transfer.
            if (row.State == DownloadState.Paused && row.ManualPause) continue;
            return false;
        }
        return true;
    }

    private void HandleQueueRowFinished(DownloadRow row)
    {
        if (!_queueRuntime.TryGetValue(row.Queue, out var rt) || !rt.Active) return;
        rt.Tracked.Add(row);
        if (row.State == DownloadState.Completed)
        {
            rt.Tracked.Remove(row);
            rt.RetryAttempts.Remove(row);
            rt.RetryDue.Remove(row);
            return;
        }
        if (row.State != DownloadState.Error) return;

        var def = FindQueueDefinition(row.Queue);
        var attempts = rt.RetryAttempts.GetValueOrDefault(row);
        // 0 = retry until it works; >0 = that many retries; <0 = do not retry.
        if (def is not null && (def.RetryLimit == 0 || (def.RetryLimit > 0 && attempts < def.RetryLimit)))
        {
            rt.RetryAttempts[row] = attempts + 1;
            rt.Retries++;
            var delaySeconds = Math.Clamp(def.RetryDelaySeconds >= 1 ? def.RetryDelaySeconds : 30, 1, 3600);
            rt.RetryDue[row] = QueueClock().AddSeconds(delaySeconds);
            LogQueueScheduler($"RETRY_WAIT queue={row.Queue} attempt={attempts + 1} file={row.FileNameText}");
        }
        else
        {
            rt.Tracked.Remove(row);
            LogQueueScheduler($"RETRY_EXHAUSTED queue={row.Queue} file={row.FileNameText}");
        }
    }

    private bool StartQueueInternal(QueueDefinition def, DateTime now, bool includeErrors, bool includeHeld)
    {
        var rt = RuntimeFor(def.Name);
        if (rt.Active) return false;
        var tracked = _manager.StartQueue(def.Name, includeErrors, includeHeld);
        if (tracked.Count == 0) return false;
        rt.Active = true;
        rt.StartedLocal = now;
        rt.StopAt = NextStop(def, now);
        rt.AfterActionAllowed = true;
        rt.AfterActionDone = false;
        rt.Tracked = new HashSet<DownloadRow>(tracked);
        rt.RetryAttempts.Clear();
        rt.RetryDue.Clear();
        SoundService.Play(_settings.Sounds.QueueStarted, System.Media.SystemSounds.Exclamation, "QueueStarted");
        return true;
    }

    private void StartQueueNow(string queueName)
    {
        var key = QueueNames.NormalizeKey(queueName);
        var def = EnsureQueueDefinition(key, custom: !QueueNames.IsMainQueue(key));
        if (def is null) return;
        var now = DateTime.Now;
        if (!StartQueueInternal(def, now, includeErrors: true, includeHeld: true))
        {
            LogQueueScheduler($"START_EMPTY queue={key}");
            return;
        }
        var rt = RuntimeFor(key);
        rt.LastPeriodicStart = now;
        def.LastStartDay = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        _settings.Save();
        LogQueueScheduler($"START manual queue={key} rows={rt.Tracked.Count}");
    }

    internal void StopQueueNow(string queueName, bool manual)
    {
        if (string.IsNullOrWhiteSpace(queueName)) return;
        StopQueueInternal(queueName, manual);
    }

    private void StopQueueInternal(string queueName, bool manual)
    {
        var rt = RuntimeFor(queueName);
        _manager.PauseQueue(queueName);
        rt.Active = false;
        rt.StopAt = null;
        rt.AfterActionAllowed = false;
        rt.Tracked.Clear();
        rt.RetryAttempts.Clear();
        rt.RetryDue.Clear();
        LogQueueScheduler($"STOP queue={queueName} manual={manual}");
        SoundService.Play(_settings.Sounds.QueueStopped, System.Media.SystemSounds.Beep, "QueueStopped");
        RefreshKeepAwake();
    }

    // Pure target selection shared by the toolbar and context-menu queue
    // actions. Kept static so the Main Queue fallback is testable without a
    // live MainWindow.
    internal static string ResolveQueueLane(
        DownloadRow? selectedRow, NavigationItem? selectedQueue, NavigationItem? selectedCategory)
    {
        if (selectedRow is { } row && !string.IsNullOrWhiteSpace(row.Queue)) return row.Queue;
        if (selectedQueue is { IsQueue: true } queue && !string.IsNullOrWhiteSpace(queue.QueueName))
        {
            return queue.QueueName;
        }
        if (selectedCategory is { IsQueue: true } category && !string.IsNullOrWhiteSpace(category.QueueName))
        {
            return category.QueueName;
        }
        return QueueNames.MainQueueKey;
    }

    private string SelectedQueueLane() => ResolveQueueLane(
        Downloads.SelectedItem as DownloadRow,
        QueueView.SelectedItem as NavigationItem,
        CategoryView.SelectedItem as NavigationItem);

    private void OpenQueueScheduler(string? initialQueue = null, Window? owner = null)
    {
        EnsureQueueDefinitions();
        var dialog = new SchedulerDialog(
            _settings,
            _manager,
            initialQueue ?? SelectedQueueLane(),
            StartQueueNow,
            StopQueueNow,
            isRunning: name => _queueRuntime.TryGetValue(QueueNames.NormalizeKey(name), out var rt) && rt.Active,
            isPaused: name => FindQueueDefinition(name)?.SchedulePaused == true,
            setPaused: (name, paused) =>
            {
                var def = FindQueueDefinition(name);
                if (def is not null)
                {
                    def.SchedulePaused = paused;
                    _settings.Save();
                    ScheduleNextWake();
                }
            })
        {
            Owner = owner ?? this
        };
        if (dialog.ShowDialog() != true) return;
        dialog.Commit(_settings);
        CommitQueueDefinitions();
    }

    internal void CommitQueueDefinitions()
    {
        EnsureQueueDefinitions();
        SyncNamedQueues();
        _settings.Save();
        ScheduleNextWake();
        RebuildTree();
        if (_scheduleViewActive) RefreshScheduleView();
    }

    private void EnsureQueueDefinitions()
    {
        _settings.Queues ??= new List<QueueDefinition>();
        _settings.NamedQueues ??= new List<string>();
        var changed = false;

        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var normalized = QueueNames.NormalizeKey(def.Name);
            if (!string.Equals(def.Name, normalized, StringComparison.Ordinal))
            {
                def.Name = normalized;
            }
        }

        if (FindQueueDefinition(QueueNames.MainQueueKey) is null)
        {
            _settings.Queues.Insert(0, new QueueDefinition { Name = QueueNames.MainQueueKey });
            changed = true;
        }
        if (FindQueueDefinition(QueueNames.SyncQueueKey) is null)
        {
            _settings.Queues.Add(new QueueDefinition { Name = QueueNames.SyncQueueKey, IsPeriodic = true });
            changed = true;
        }

        foreach (var name in _settings.NamedQueues.ToList())
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var key = QueueNames.NormalizeKey(name);
            if (QueueNames.IsMainQueue(key)) continue;
            var before = _settings.Queues.Count;
            EnsureQueueDefinition(key, custom: true);
            if (_settings.Queues.Count != before) changed = true;
        }
        foreach (var row in _manager.Rows)
        {
            var key = QueueNames.NormalizeKey(row.Queue);
            if (!string.Equals(row.Queue, key, StringComparison.Ordinal)) row.Queue = key;
            var before = _settings.Queues.Count;
            EnsureQueueDefinition(key, custom: !QueueNames.IsMainQueue(key));
            if (_settings.Queues.Count != before) changed = true;
            if (!QueueNames.IsMainQueue(key) && !_settings.NamedQueues.Contains(key, StringComparer.Ordinal))
            {
                _settings.NamedQueues.Add(key);
                changed = true;
            }
        }

        if (SyncNamedQueues()) changed = true;
        if (changed) _settings.Save();
    }

    private QueueDefinition? EnsureQueueDefinition(string name, bool custom)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = QueueNames.NormalizeKey(name);
        var existing = FindQueueDefinition(name);
        if (existing is not null) return existing;
        var def = new QueueDefinition { Name = name, IsPeriodic = custom && QueueNames.IsSyncQueue(name) };
        _settings.Queues.Add(def);
        if (custom && !QueueNames.IsMainQueue(name) && !_settings.NamedQueues.Contains(name, StringComparer.Ordinal))
        {
            _settings.NamedQueues.Add(name);
        }
        return def;
    }

    private QueueDefinition? FindQueueDefinition(string name)
    {
        var key = QueueNames.NormalizeKey(name);
        return _settings.Queues.FirstOrDefault(q => string.Equals(q.Name, key, StringComparison.Ordinal));
    }

    private bool SyncNamedQueues()
    {
        var names = new List<string>();
        foreach (var def in _settings.Queues)
        {
            if (string.IsNullOrWhiteSpace(def.Name)) continue;
            var key = QueueNames.NormalizeKey(def.Name);
            if (QueueNames.IsMainQueue(key) || names.Contains(key, StringComparer.Ordinal)) continue;
            names.Add(key);
        }
        foreach (var name in _settings.NamedQueues)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;
            var key = QueueNames.NormalizeKey(name);
            if (QueueNames.IsMainQueue(key) || names.Contains(key, StringComparer.Ordinal)) continue;
            names.Add(key);
        }
        var changed = !_settings.NamedQueues.SequenceEqual(names, StringComparer.Ordinal);
        _settings.NamedQueues = names;
        return changed;
    }

    private QueueRuntime RuntimeFor(string queueName)
    {
        if (!_queueRuntime.TryGetValue(queueName, out var rt))
        {
            rt = new QueueRuntime();
            _queueRuntime[queueName] = rt;
        }
        return rt;
    }

    private bool HasStartableWork(string queueName)
        => _manager.Rows.Any(r => string.Equals(r.Queue, queueName, StringComparison.Ordinal)
                                  && !r.IsHeld
                                  && r.ScheduledStartUtc is null
                                  && (r.State is DownloadState.Paused or DownloadState.Cancelled
                                      or DownloadState.Queued or DownloadState.Running or DownloadState.Probing));

    private static bool TryParseClock(string? text, out TimeSpan value)
    {
        value = TimeSpan.Zero;
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (!TimeSpan.TryParse(text.Trim(), CultureInfo.InvariantCulture, out value)) return false;
        return value >= TimeSpan.Zero && value < TimeSpan.FromDays(1);
    }

    private DateTime? NextStop(QueueDefinition def, DateTime now)
    {
        if (!TryParseClock(def.StopTime, out var stop)) return null;
        if (TryParseClock(def.StartTime, out var start))
        {
            var tz = QueueTimeZone;
            var wallNow = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);
            var nowUtc = new DateTimeOffset(wallNow, tz.GetUtcOffset(wallNow));
            var days = (ScheduleDays)def.Days & ScheduleDays.EveryDay;
            var windows = QueueWindowCalculator.GetWindows(
                days,
                TimeOnly.FromTimeSpan(start),
                TimeOnly.FromTimeSpan(stop),
                nowUtc.AddDays(-1),
                nowUtc.AddDays(2),
                tz);
            var window = windows.FirstOrDefault(occ => occ.StartUtc <= nowUtc && nowUtc < occ.EndUtc);
            if (window is not null)
            {
                return TimeZoneInfo.ConvertTime(window.EndUtc, tz).DateTime;
            }
        }
        var candidate = now.Date + stop;
        if (candidate <= now) candidate = candidate.AddDays(1);
        return candidate;
    }

    private DateTime? NextStart(QueueDefinition def, DateTime now)
    {
        if (def.SchedulePaused || !TryParseClock(def.StartTime, out var start)) return null;
        var hasStop = TryParseClock(def.StopTime, out var stop) && stop != start;
        var tz = QueueTimeZone;
        var wallNow = DateTime.SpecifyKind(now, DateTimeKind.Unspecified);
        var nowUtc = new DateTimeOffset(wallNow, tz.GetUtcOffset(wallNow));
        var days = (ScheduleDays)def.Days & ScheduleDays.EveryDay;
        var windows = QueueWindowCalculator.GetWindows(
            days,
            TimeOnly.FromTimeSpan(start),
            hasStop ? TimeOnly.FromTimeSpan(stop) : null,
            nowUtc,
            nowUtc.AddDays(8),
            tz);
        var next = windows.FirstOrDefault(occ => occ.StartUtc > nowUtc);
        return next is null ? null : TimeZoneInfo.ConvertTime(next.StartUtc, tz).DateTime;
    }

    private void ScheduleNextWake()
    {
        DateTime? next = null;
        foreach (var def in _settings.Queues)
        {
            if (def.SchedulePaused || !def.WakeToStart) continue;
            if (NextStart(def, QueueClock()) is not { } at) continue;
            if (next is null || at < next) next = at;
        }
        if (next is null)
        {
            _wakeTimer?.Cancel();
            return;
        }
        _wakeTimer ??= new WakeTimerService();
        if (!_wakeTimer.Schedule(next.Value))
        {
            LogQueueScheduler($"WAKE_BLOCKED at={next.Value:yyyy-MM-dd HH:mm}");
            return;
        }
        LogQueueScheduler($"WAKE_AT={next:yyyy-MM-dd HH:mm}");
    }

    internal static readonly TimeSpan ScheduledAfterActionHoldWindow = TimeSpan.FromHours(12);

    internal static DateTime? AfterActionHoldUntil(string action, DateTime? nextScheduledUtc, DateTime nowUtc)
    {
        if (action is not ("sleep" or "hibernate" or "shutdown")) return null;
        if (nextScheduledUtc is not { } next) return null;
        return next <= nowUtc + ScheduledAfterActionHoldWindow ? next : null;
    }

    private void RunQueueAfterAction(QueueDefinition def)
    {
        var action = string.IsNullOrWhiteSpace(def.AfterAction) ? "none" : def.AfterAction.Trim().ToLowerInvariant();
        if (action == "none") return;
        if (AfterActionHoldUntil(action, _manager.NextScheduledStartUtc(), QueueNowUtc()) is { } hold)
        {
            LogQueueScheduler($"AFTER_ACTION_HELD action={action} queue={def.Name} next={hold:o}");
            var message = string.Format(
                CultureInfo.CurrentCulture,
                Strings.GetOr("schedule-after-action-held-format", "Power action ({0}) held: a download is scheduled for {1}."),
                action,
                ScheduleTimeFormat.DayTime(hold));
            StatusLine.Text = message;
            if (ToastShouldDeliver(ToastEventType.Warning)) ShowToast(message, "⚠");
            return;
        }
        LogQueueScheduler($"AFTER_ACTION={action} queue={def.Name}");
        var kind = action switch
        {
            "sleep" => PostQueueActionKind.SleepSystem,
            "hibernate" => PostQueueActionKind.HibernateSystem,
            "shutdown" => PostQueueActionKind.ShutdownSystem,
            _ => PostQueueActionKind.None
        };
        if (kind != PostQueueActionKind.None)
        {
            // PowerGuard's executor always forces shutdown (ForceClose has no
            // effect on the countdown path); RunAfterActionCore below is only
            // the no-core fallback for tests and smoke runs.
            var guard = App.Core?.PowerGuard;
            if (guard is not null)
            {
                _ = guard.RequestPowerActionAsync(kind, $"Queue \"{def.Name}\" finished.", null, CancellationToken.None);
                LogQueueScheduler($"AFTER_ACTION_COUNTDOWN={action} queue={def.Name}");
                return;
            }
        }
        try
        {
            RunAfterActionCore(action, def.AfterActionFile, def.ForceClose);
        }
        catch (Exception ex)
        {
            LogQueueScheduler($"AFTER_ACTION_ERROR={ex.Message}");
        }
    }

    // Shared by the queue scheduler and the Site Grabber scheduler. A manual
    // Stop never reaches this method; only a run that completed on its own.
    private void RunAfterActionCore(string action, string? file, bool forceClose = false)
    {
        switch (action)
        {
            case "exit":
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => Close());
                break;
            case "shutdown":
                Process.Start(new ProcessStartInfo("shutdown.exe", "/s /t 0" + (forceClose ? " /f" : ""))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                break;
            case "sleep":
                Process.Start(new ProcessStartInfo("rundll32.exe", "powrprof.dll,SetSuspendState 0,1,0")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                break;
            case "hibernate":
                Process.Start(new ProcessStartInfo("shutdown.exe", "/h")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                break;
            case "open-file":
                if (!string.IsNullOrWhiteSpace(file)) OpenAfterActionFile(file);
                break;
            case "hangup":
                // The reference exposes this action; Gannet has no dial-up
                // connection to hang up, so it is intentionally a no-op.
                break;
        }
    }

    private static void OpenAfterActionFile(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".bat", StringComparison.OrdinalIgnoreCase)
            || string.Equals(ext, ".cmd", StringComparison.OrdinalIgnoreCase))
        {
            Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + path + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            return;
        }
        Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void LogQueueScheduler(string message)
    {
        if (string.IsNullOrWhiteSpace(_smokeQueueSchedulerReport)) return;
        try
        {
            File.AppendAllText(_smokeQueueSchedulerReport,
                $"{DateTime.Now:HH:mm:ss} {message}\n");
        }
        catch
        {
            // smoke reporting must never affect scheduling
        }
    }

    internal static string QueueDisplayName(string? lane)
        => QueueNames.DisplayName(lane);

    // Automated queue-scheduler check: plants paused rows, arms a one-time
    // "00:00" schedule (which is always in-window), and lets the real timer
    // start/retry/drain them. The first URL is expected to fail once at the
    // harness before succeeding, exercising the 30 s retry path (shortened).
    internal void AutoSmokeQueueScheduler(string report, string queueName, string urls, string? dir,
        int retrySeconds, int max)
    {
        _smokeQueueSchedulerReport = report;
        _settings.MaxConcurrentDownloads = Math.Clamp(max, 1, 20);
        EnsureQueue(queueName);
        var def = EnsureQueueDefinition(queueName, custom: true);
        if (def is null) return;
        def.IsPeriodic = false;
        def.StartTime = "00:00";
        def.StopTime = "";
        def.RetryLimit = 0;
        def.RetryDelaySeconds = Math.Clamp(retrySeconds, 1, 60);
        def.SchedulePaused = false;
        def.AfterAction = "none";
        def.LastStartDay = "";
        _settings.Save();

        var planted = new List<DownloadRow>();
        foreach (var url in urls.Split(','))
        {
            var row = _manager.AddPendingRow(url.Trim(), dir, null, queue: queueName);
            row.SetTerminated(DownloadState.Paused);
            planted.Add(row);
        }
        EnsureQueueDefinitions();
        _settings.Save();
        LogQueueScheduler($"SMOKE_SEED queue={queueName} rows={planted.Count}");

        var sw = Stopwatch.StartNew();
        var sampler = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        sampler.Tick += (_, _) =>
        {
            try
            {
                File.AppendAllText(report,
                    $"t{sw.ElapsedMilliseconds} " + string.Join(" | ",
                        _manager.Rows.Select(r => $"{r.Queue}:{r.State}")) + "\n");
            }
            catch { }
            var laneRows = _manager.Rows
                .Where(r => string.Equals(r.Queue, queueName, StringComparison.Ordinal))
                .ToList();
            var rt = _queueRuntime.GetValueOrDefault(queueName);
            var drained = laneRows.Count > 0
                          && laneRows.All(r => r.State == DownloadState.Completed)
                          && rt is { Active: false }
                          && rt.StartedLocal != default;
            if (drained && sw.ElapsedMilliseconds > 3000)
            {
                sampler.Stop();
                try
                {
                    File.AppendAllText(report,
                        $"FINAL_RETRY={_queueRuntime.GetValueOrDefault(queueName)?.Retries ?? 0}\n");
                }
                catch { }
            }
            else if (sw.ElapsedMilliseconds > 90000)
            {
                sampler.Stop();
                try { File.AppendAllText(report, "TIMEOUT\n"); } catch { }
            }
        };
        sampler.Start();
    }
}
