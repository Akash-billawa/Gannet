using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class ScheduledStartEngineTests
{
    private static (DownloadManager manager, AppSettings settings, string tempDir, List<Action> persistHooks)
        CreateManager(int maxConcurrent = 4, Action? onPersist = null)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-start-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var settings = new AppSettings
        {
            DefaultDirectory = tempDir,
            TempDirectory = tempDir,
            MaxConcurrentDownloads = maxConcurrent,
            BytesQuotaPerDay = 0
        };
        var hooks = new List<Action>();
        var manager = new DownloadManager(
            () => settings,
            () =>
            {
                onPersist?.Invoke();
                foreach (var hook in hooks.ToArray()) hook();
            });
        return (manager, settings, tempDir, hooks);
    }

    private static DownloadRow CreateRow(
        string tempDir,
        string url,
        DownloadState state = DownloadState.Paused,
        string queue = QueueNames.MainQueueKey,
        string streamType = "")
    {
        var target = Path.Combine(tempDir, Guid.NewGuid().ToString("N") + ".bin");
        var row = new DownloadRow
        {
            Url = url,
            TargetPath = target,
            Queue = queue,
            StreamType = streamType,
            NeedsFreshProbe = true,
            State = state
        };
        row.NoteProgress(0, 1024);
        return row;
    }

    private static void CleanupDir(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch { }
    }

    private static string ReadRepoFile(params string[] parts)
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidate = Path.Combine(new[] { d.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
    }

    private static string ExtractMethodBlock(string source, string signatureStart)
    {
        var start = source.IndexOf(signatureStart, StringComparison.Ordinal);
        Assert.True(start >= 0, "Method signature not found: " + signatureStart);

        var braceStart = source.IndexOf('{', start);
        Assert.True(braceStart >= 0, "Method opening brace not found: " + signatureStart);

        var depth = 0;
        for (var i = braceStart; i < source.Length; i++)
        {
            if (source[i] == '{') depth++;
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                    return source.Substring(start, i - start + 1);
            }
        }
        throw new InvalidOperationException("Unbalanced braces for method: " + signatureStart);
    }

    [Fact]
    public void PersistedDownload_RoundTripsScheduledStartUtc_AndLegacyNullStaysNull()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-start-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var targetUtc = new DateTime(2026, 12, 30, 14, 30, 0, DateTimeKind.Utc);
            var row = CreateRow(tempDir, "http://127.0.0.1:1/file.bin", DownloadState.Queued);
            row.IsDeferred = true;
            row.ScheduledStartUtc = targetUtc;

            var saved = PersistedDownload.ToPersisted(row);
            Assert.Equal(targetUtc, saved.ScheduledStartUtc);
            Assert.Equal(DateTimeKind.Utc, saved.ScheduledStartUtc!.Value.Kind);

            var restored = PersistedDownload.FromPersisted(saved);
            Assert.Equal(targetUtc, restored.ScheduledStartUtc);
            Assert.Equal(DateTimeKind.Utc, restored.ScheduledStartUtc!.Value.Kind);

            var localSaved = PersistedDownload.ToPersisted(row);
            var localTime = targetUtc.ToLocalTime();
            localSaved.ScheduledStartUtc = DateTime.SpecifyKind(localTime, DateTimeKind.Local);
            var restoredFromLocal = PersistedDownload.FromPersisted(localSaved);
            Assert.Equal(targetUtc, restoredFromLocal.ScheduledStartUtc);
            Assert.Equal(DateTimeKind.Utc, restoredFromLocal.ScheduledStartUtc!.Value.Kind);

            var unspecifiedSaved = PersistedDownload.ToPersisted(row);
            unspecifiedSaved.ScheduledStartUtc = DateTime.SpecifyKind(targetUtc, DateTimeKind.Unspecified);
            var restoredFromUnspecified = PersistedDownload.FromPersisted(unspecifiedSaved);
            Assert.Equal(targetUtc, restoredFromUnspecified.ScheduledStartUtc);
            Assert.Equal(DateTimeKind.Utc, restoredFromUnspecified.ScheduledStartUtc!.Value.Kind);

            var legacy = new PersistedDownload
            {
                Url = "http://127.0.0.1:1/legacy.bin",
                TargetPath = Path.Combine(tempDir, "legacy.bin"),
                State = DownloadState.Queued,
                ScheduledStartUtc = null
            };
            var restoredLegacy = PersistedDownload.FromPersisted(legacy);
            Assert.Null(restoredLegacy.ScheduledStartUtc);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void ComputedProperties_AndPropertyChanged_ReflectScheduledState()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-start-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var row = CreateRow(tempDir, "http://127.0.0.1:1/badge.bin", DownloadState.Queued);
            var changed = new List<string>();
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is not null) changed.Add(e.PropertyName);
            };

            Assert.False(row.ShowScheduledBadge);
            Assert.Equal("", row.ScheduledBadgeText);
            Assert.Equal(Strings.Get("state-queued"), row.StateLabel);
            Assert.DoesNotContain("Starts:", row.FileTooltipText, StringComparison.Ordinal);

            var utc = new DateTime(2026, 12, 31, 9, 15, 0, DateTimeKind.Utc);
            row.ScheduledStartUtc = utc;

            Assert.True(row.ShowScheduledBadge);
            Assert.Equal($"Scheduled · {ScheduleTimeFormat.DayTime(utc)}", row.ScheduledBadgeText);
            Assert.Equal("Scheduled", row.StateLabel);
            Assert.Contains($"Starts: {ScheduleTimeFormat.DayTime(utc)}", row.FileTooltipText, StringComparison.Ordinal);
            Assert.Contains(nameof(DownloadRow.ScheduledStartUtc), changed);
            Assert.Contains(nameof(DownloadRow.ShowScheduledBadge), changed);
            Assert.Contains(nameof(DownloadRow.ScheduledBadgeText), changed);
            Assert.Contains(nameof(DownloadRow.StateLabel), changed);
            Assert.Contains(nameof(DownloadRow.FileTooltipText), changed);

            // DayDateTime format sanity
            var local = utc.ToLocalTime();
            var culture = CultureInfo.CurrentCulture;
            var expectedDateTime =
                $"{culture.DateTimeFormat.GetAbbreviatedDayName(local.DayOfWeek)} {local.Day} {culture.DateTimeFormat.GetAbbreviatedMonthName(local.Month)}, {local.ToString("t", culture)}";
            Assert.Equal(expectedDateTime, ScheduleTimeFormat.DayDateTime(utc));

            changed.Clear();
            row.ScheduledStartUtc = null;

            Assert.False(row.ShowScheduledBadge);
            Assert.Equal("", row.ScheduledBadgeText);
            Assert.Equal(Strings.Get("state-queued"), row.StateLabel);
            Assert.DoesNotContain("Starts:", row.FileTooltipText, StringComparison.Ordinal);
            Assert.Contains(nameof(DownloadRow.ScheduledStartUtc), changed);
            Assert.Contains(nameof(DownloadRow.ShowScheduledBadge), changed);
            Assert.Contains(nameof(DownloadRow.ScheduledBadgeText), changed);
            Assert.Contains(nameof(DownloadRow.StateLabel), changed);
            Assert.Contains(nameof(DownloadRow.FileTooltipText), changed);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void ScheduleRow_ParksPausedRow_WithSinglePersist_AndDoesNotStart()
    {
        var persistCount = 0;
        var (manager, _, tempDir, _) = CreateManager(onPersist: () => persistCount++);
        try
        {
            var row = CreateRow(tempDir, "http://127.0.0.1:1/park.bin", DownloadState.Paused);
            row.IsHeld = true;
            manager.Rows.Add(row);

            var startUtc = DateTime.UtcNow.AddHours(2);
            manager.ScheduleRow(row, startUtc);

            Assert.Equal(DownloadState.Queued, row.State);
            Assert.False(row.IsHeld);
            Assert.True(row.IsDeferred);
            Assert.Equal(startUtc, row.ScheduledStartUtc);
            Assert.True(manager.QueuePositionOf(row) > 0);
            Assert.Equal(1, persistCount);
            Assert.Equal(0, manager.ActiveRuns);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void ChangeSchedule_AndRemoveSchedule_PersistOnceEach()
    {
        var persistCount = 0;
        var (manager, _, tempDir, _) = CreateManager(onPersist: () => persistCount++);
        try
        {
            var row = CreateRow(tempDir, "http://127.0.0.1:1/change.bin", DownloadState.Paused);
            manager.Rows.Add(row);

            var firstUtc = DateTime.UtcNow.AddHours(1);
            var secondUtc = DateTime.UtcNow.AddHours(3);
            manager.ScheduleRow(row, firstUtc);
            persistCount = 0;

            manager.ChangeSchedule(row, secondUtc);
            Assert.Equal(secondUtc, row.ScheduledStartUtc);
            Assert.Equal(1, persistCount);

            persistCount = 0;
            manager.RemoveSchedule(row);
            Assert.Null(row.ScheduledStartUtc);
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);
            Assert.Equal(1, persistCount);
            Assert.Equal(0, manager.ActiveRuns);

            // No-ops on unscheduled row
            persistCount = 0;
            manager.ChangeSchedule(row, secondUtc);
            manager.RemoveSchedule(row);
            Assert.Equal(0, persistCount);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void ReleaseDueScheduledRows_ClearsBothFieldsBeforeFirstPersist_AndSkipsFutureRows()
    {
        using var server = new BlackholeServer();
        var (manager, _, tempDir, persistHooks) = CreateManager(maxConcurrent: 2);
        try
        {
            var now = new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc);
            var dueRow = CreateRow(tempDir, server.Url("due.bin"), DownloadState.Paused);
            var futureRow = CreateRow(tempDir, server.Url("future.bin"), DownloadState.Paused);
            manager.Rows.Add(dueRow);
            manager.Rows.Add(futureRow);

            manager.ScheduleRow(dueRow, now.AddMinutes(-5));
            manager.ScheduleRow(futureRow, now.AddHours(2));

            var observed = new List<(DateTime? scheduled, bool deferred, DownloadState state)>();
            persistHooks.Add(() => observed.Add((dueRow.ScheduledStartUtc, dueRow.IsDeferred, dueRow.State)));

            // Future-only check first with earlier clock.
            Assert.Equal(0, manager.ReleaseDueScheduledRows(now.AddHours(-1)));
            Assert.Empty(observed);
            Assert.Equal(DownloadState.Queued, dueRow.State);
            Assert.True(dueRow.IsDeferred);
            Assert.Equal(DownloadState.Queued, futureRow.State);
            Assert.True(futureRow.IsDeferred);

            var released = manager.ReleaseDueScheduledRows(now);
            Assert.Equal(1, released);
            Assert.NotEmpty(observed);
            Assert.Null(observed[0].scheduled);
            Assert.False(observed[0].deferred);
            Assert.NotEqual(DownloadState.Queued, dueRow.State);
            Assert.Equal(1, manager.ActiveRuns);

            Assert.Equal(DownloadState.Queued, futureRow.State);
            Assert.True(futureRow.IsDeferred);
            Assert.NotNull(futureRow.ScheduledStartUtc);

            // Second release call does nothing.
            var callsBeforeSecond = observed.Count;
            Assert.Equal(0, manager.ReleaseDueScheduledRows(now));
            Assert.Equal(callsBeforeSecond, observed.Count);
            Assert.Equal(1, manager.ActiveRuns);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void PumpQueued_Backstop_SkipsRowWithFutureScheduleEvenWhenNotDeferred()
    {
        using var server = new BlackholeServer();
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            var row = CreateRow(tempDir, server.Url("backstop.bin"), DownloadState.Queued);
            row.IsDeferred = false;
            row.ScheduledStartUtc = DateTime.UtcNow.AddHours(4);
            manager.Rows.Add(row);
            manager.RestoreQueuedRow(row);

            manager.PumpQueued();

            Assert.Equal(DownloadState.Queued, row.State);
            Assert.Equal(0, manager.ActiveRuns);
            Assert.NotNull(row.ScheduledStartUtc);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void StartQueue_AndPendingScheduleRows_ExcludeScheduledRow_WhileStartingPausedAndOrdinaryDeferred()
    {
        using var server = new BlackholeServer();
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 4);
        try
        {
            const string queueName = "LaneTest";
            var pausedRow = CreateRow(tempDir, server.Url("paused.bin"), DownloadState.Paused, queueName);
            var deferredRow = CreateRow(tempDir, server.Url("deferred.bin"), DownloadState.Paused, queueName);
            var scheduledRow = CreateRow(tempDir, server.Url("scheduled.bin"), DownloadState.Paused, queueName);

            manager.Rows.Add(pausedRow);
            manager.Rows.Add(deferredRow);
            manager.Rows.Add(scheduledRow);

            manager.EnqueueDeferred(deferredRow);
            var futureUtc = DateTime.UtcNow.AddHours(5);
            manager.ScheduleRow(scheduledRow, futureUtc);

            var pending = manager.PendingScheduleRows();
            Assert.Contains(pausedRow, pending);
            Assert.DoesNotContain(scheduledRow, pending);

            var tracked = manager.StartQueue(queueName, includeErrors: false, includeHeld: false);
            Assert.Contains(pausedRow, tracked);
            Assert.Contains(deferredRow, tracked);
            Assert.DoesNotContain(scheduledRow, tracked);

            Assert.NotEqual(DownloadState.Queued, pausedRow.State);
            Assert.NotEqual(DownloadState.Queued, deferredRow.State);
            Assert.Equal(DownloadState.Queued, scheduledRow.State);
            Assert.True(scheduledRow.IsDeferred);
            Assert.Equal(futureUtc, scheduledRow.ScheduledStartUtc);

            // EnqueueForSchedule also excludes scheduled rows.
            var extraScheduled = CreateRow(tempDir, server.Url("extra-sched.bin"), DownloadState.Paused, queueName);
            var extraUtc = DateTime.UtcNow.AddHours(6);
            extraScheduled.ScheduledStartUtc = extraUtc;
            manager.Rows.Add(extraScheduled);
            manager.EnqueueForSchedule();
            Assert.Equal(DownloadState.Paused, extraScheduled.State);
            Assert.Equal(extraUtc, extraScheduled.ScheduledStartUtc);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void Resume_OnScheduledQueuedRow_ClearsScheduleBeforeFirstPersist_AndStartsRow()
    {
        using var server = new BlackholeServer();
        var (manager, _, tempDir, persistHooks) = CreateManager(maxConcurrent: 2);
        try
        {
            var row = CreateRow(tempDir, server.Url("override.bin"), DownloadState.Paused);
            manager.Rows.Add(row);
            manager.ScheduleRow(row, DateTime.UtcNow.AddHours(3));

            var observed = new List<DateTime?>();
            persistHooks.Add(() => observed.Add(row.ScheduledStartUtc));

            manager.Resume(row);

            Assert.NotEmpty(observed);
            Assert.Null(observed[0]);
            Assert.Null(row.ScheduledStartUtc);
            Assert.False(row.IsDeferred);
            Assert.NotEqual(DownloadState.Queued, row.State);
            Assert.Equal(1, manager.ActiveRuns);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void Cancel_OnScheduledQueuedRow_ClearsScheduleAndPersists()
    {
        var persistCount = 0;
        var (manager, _, tempDir, _) = CreateManager(onPersist: () => persistCount++);
        try
        {
            var row = CreateRow(tempDir, "http://127.0.0.1:1/cancel.bin", DownloadState.Paused);
            manager.Rows.Add(row);
            manager.ScheduleRow(row, DateTime.UtcNow.AddHours(3));
            persistCount = 0;

            manager.Cancel(row);

            Assert.Equal(DownloadState.Cancelled, row.State);
            Assert.Null(row.ScheduledStartUtc);
            Assert.Equal(1, persistCount);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void RestartAndCrashShapes_RestoreCorrectly()
    {
        using var server = new BlackholeServer();
        var tempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-restart-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var now = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
            var origFuture = CreateRow(tempDir, server.Url("future-restart.bin"), DownloadState.Queued);
            origFuture.IsDeferred = true;
            origFuture.ScheduledStartUtc = now.AddHours(2);
            var savedFuture = PersistedDownload.ToPersisted(origFuture);

            var origPast = CreateRow(tempDir, server.Url("past-restart.bin"), DownloadState.Queued);
            origPast.IsDeferred = true;
            origPast.ScheduledStartUtc = now.AddMinutes(-10);
            var savedPast = PersistedDownload.ToPersisted(origPast);

            var origCrash = CreateRow(tempDir, server.Url("crash-restart.bin"), DownloadState.Queued);
            origCrash.IsDeferred = false;
            origCrash.ScheduledStartUtc = null;
            var savedCrash = PersistedDownload.ToPersisted(origCrash);

            // Future row stays parked on restart.
            var (m1, _, d1, _) = CreateManager(maxConcurrent: 2);
            try
            {
                var restoredFuture = PersistedDownload.FromPersisted(savedFuture);
                restoredFuture.NeedsFreshProbe = true;
                m1.Rows.Add(restoredFuture);
                m1.RestoreQueuedRow(restoredFuture);

                Assert.Equal(0, m1.ReleaseDueScheduledRows(now));
                Assert.Equal(DownloadState.Queued, restoredFuture.State);
                Assert.True(restoredFuture.IsDeferred);
                Assert.Equal(now.AddHours(2), restoredFuture.ScheduledStartUtc);
                Assert.Equal(0, m1.ActiveRuns);
            }
            finally { CleanupDir(d1); }

            // Past-due row releases and starts on restart.
            var (m2, _, d2, _) = CreateManager(maxConcurrent: 2);
            try
            {
                var restoredPast = PersistedDownload.FromPersisted(savedPast);
                restoredPast.NeedsFreshProbe = true;
                m2.Rows.Add(restoredPast);
                m2.RestoreQueuedRow(restoredPast);

                Assert.Equal(1, m2.ReleaseDueScheduledRows(now));
                Assert.Null(restoredPast.ScheduledStartUtc);
                Assert.False(restoredPast.IsDeferred);
                Assert.NotEqual(DownloadState.Queued, restoredPast.State);
                Assert.Equal(1, m2.ActiveRuns);
            }
            finally { CleanupDir(d2); }

            // Crash-after-persist shape (Queued, IsDeferred false, ScheduledStartUtc null) starts on PumpQueued.
            var (m3, _, d3, _) = CreateManager(maxConcurrent: 2);
            try
            {
                var restoredCrash = PersistedDownload.FromPersisted(savedCrash);
                restoredCrash.NeedsFreshProbe = true;
                m3.Rows.Add(restoredCrash);
                m3.RestoreQueuedRow(restoredCrash);

                m3.PumpQueued();
                Assert.NotEqual(DownloadState.Queued, restoredCrash.State);
                Assert.Equal(1, m3.ActiveRuns);
            }
            finally { CleanupDir(d3); }
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void AfterActionHoldUntil_AndManagerQueries_RespectWindowAndAction()
    {
        var now = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);
        var in2h = now.AddHours(2);
        var in13h = now.AddHours(13);

        Assert.Equal(in2h, MainWindow.AfterActionHoldUntil("sleep", in2h, now));
        Assert.Equal(in2h, MainWindow.AfterActionHoldUntil("hibernate", in2h, now));
        Assert.Equal(in2h, MainWindow.AfterActionHoldUntil("shutdown", in2h, now));
        Assert.Null(MainWindow.AfterActionHoldUntil("sleep", in13h, now));
        Assert.Null(MainWindow.AfterActionHoldUntil("hibernate", in13h, now));
        Assert.Null(MainWindow.AfterActionHoldUntil("shutdown", in13h, now));
        Assert.Null(MainWindow.AfterActionHoldUntil("exit", in2h, now));
        Assert.Null(MainWindow.AfterActionHoldUntil("open-file", in2h, now));
        Assert.Null(MainWindow.AfterActionHoldUntil("sleep", null, now));

        var (manager, _, tempDir, _) = CreateManager();
        try
        {
            Assert.Null(manager.NextScheduledStartUtc());
            Assert.False(manager.HasScheduledRowWithin(now, TimeSpan.FromHours(12)));

            var farRow = CreateRow(tempDir, "http://127.0.0.1:1/far.bin", DownloadState.Paused);
            manager.Rows.Add(farRow);
            manager.ScheduleRow(farRow, in13h);
            Assert.Equal(in13h, manager.NextScheduledStartUtc());
            Assert.False(manager.HasScheduledRowWithin(now, TimeSpan.FromHours(12)));

            var nearRow = CreateRow(tempDir, "http://127.0.0.1:1/near.bin", DownloadState.Paused);
            manager.Rows.Add(nearRow);
            manager.ScheduleRow(nearRow, in2h);
            Assert.Equal(in2h, manager.NextScheduledStartUtc());
            Assert.True(manager.HasScheduledRowWithin(now, TimeSpan.FromHours(12)));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void TorrentRow_WithFutureSchedule_IsSkippedByPumpAndStartQueue()
    {
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            var row = CreateRow(
                tempDir,
                "magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567",
                DownloadState.Paused,
                streamType: "torrent");
            manager.Rows.Add(row);

            var futureUtc = DateTime.UtcNow.AddHours(6);
            manager.ScheduleRow(row, futureUtc);
            manager.PumpQueued();
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.Equal(0, manager.ActiveRuns);

            var tracked = manager.StartQueue(row.Queue, includeErrors: true, includeHeld: true);
            Assert.DoesNotContain(row, tracked);
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);
            Assert.Equal(futureUtc, row.ScheduledStartUtc);
            Assert.Equal(0, manager.ActiveRuns);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void MagnetUrlRow_WithoutStreamType_WithFutureSchedule_IsHeldLikeAnyScheduledRow()
    {
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            var row = CreateRow(
                tempDir,
                "magnet:?xt=urn:btih:ABCDEF0123456789ABCDEF0123456789ABCDEF01&dn=example",
                DownloadState.Paused,
                streamType: "");
            Assert.True(row.IsTorrentRow);
            manager.Rows.Add(row);

            var now = DateTime.UtcNow;
            var futureUtc = now.AddHours(3);
            manager.ScheduleRow(row, futureUtc);

            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);
            Assert.Equal(futureUtc, row.ScheduledStartUtc);
            Assert.Equal(futureUtc, manager.NextScheduledStartUtc());
            Assert.True(manager.HasScheduledRowWithin(now, TimeSpan.FromHours(12)));

            manager.PumpQueued();
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.Equal(0, manager.ActiveRuns);

            var (parked, held) = manager.PauseQueue(row.Queue);
            // Scheduled row is left queued, so PauseQueue pauses 0 running and 0 queued rows.
            Assert.Equal(0, parked);
            Assert.Equal(0, held);
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.Equal(futureUtc, row.ScheduledStartUtc);

            Assert.Equal(0, manager.ReleaseDueScheduledRows(futureUtc.AddMinutes(-1)));
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);

            var updatedUtc = futureUtc.AddMinutes(30);
            manager.ChangeSchedule(row, updatedUtc);
            Assert.Equal(updatedUtc, row.ScheduledStartUtc);

            manager.RemoveSchedule(row);
            Assert.Null(row.ScheduledStartUtc);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void SourceContracts_RunQueueAfterAction_AndMainWindowOnLoaded()
    {
        var queueSchedulerSource = ReadRepoFile("src", "Gannet.Shell", "QueueScheduler.cs");
        var afterActionBody = ExtractMethodBlock(queueSchedulerSource, "private void RunQueueAfterAction(");
        var holdIdx = afterActionBody.IndexOf("AfterActionHoldUntil", StringComparison.Ordinal);
        var guardIdx = afterActionBody.IndexOf("PowerGuard", StringComparison.Ordinal);
        var coreIdx = afterActionBody.IndexOf("RunAfterActionCore", StringComparison.Ordinal);

        Assert.True(holdIdx >= 0, "RunQueueAfterAction must call AfterActionHoldUntil.");
        Assert.True(guardIdx > holdIdx, "AfterActionHoldUntil must run before PowerGuard.");
        Assert.True(coreIdx > holdIdx, "AfterActionHoldUntil must run before RunAfterActionCore.");

        var mainWindowSource = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml.cs");
        var onLoadedBody = ExtractMethodBlock(mainWindowSource, "private void OnLoaded(");
        Assert.Contains("ReleaseDueScheduledRows", onLoadedBody, StringComparison.Ordinal);
        Assert.Contains("row.ScheduledStartUtc =", onLoadedBody, StringComparison.Ordinal);
    }

    [Fact]
    public void PauseQueue_KeepsScheduledQueuedRowQueued_AndPausesOrdinaryQueuedRow()
    {
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            const string queueName = "Weeknights";
            var scheduled = CreateRow(tempDir, "http://127.0.0.1:1/sched.bin", DownloadState.Paused, queueName);
            var ordinary = CreateRow(tempDir, "http://127.0.0.1:1/ordinary.bin", DownloadState.Paused, queueName);
            manager.Rows.Add(scheduled);
            manager.Rows.Add(ordinary);

            var futureUtc = DateTime.UtcNow.AddHours(4);
            manager.ScheduleRow(scheduled, futureUtc);
            manager.EnqueueDeferred(ordinary);

            var (parked, held) = manager.PauseQueue(queueName);

            Assert.Equal(0, parked);
            Assert.Equal(1, held);
            Assert.Equal(DownloadState.Queued, scheduled.State);
            Assert.True(scheduled.IsDeferred);
            Assert.Equal(futureUtc, scheduled.ScheduledStartUtc);
            Assert.Equal(DownloadState.Paused, ordinary.State);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void ResumeQueue_SkipsRowWithScheduledStartUtc_AndResumesOrdinaryRow()
    {
        using var server = new BlackholeServer();
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            const string queueName = "Weeknights";
            var rowA = CreateRow(tempDir, server.Url("row-a.bin"), DownloadState.Paused, queueName);
            var futureUtc = DateTime.UtcNow.AddHours(5);
            rowA.ScheduledStartUtc = futureUtc;
            var rowB = CreateRow(tempDir, server.Url("row-b.bin"), DownloadState.Paused, queueName);
            manager.Rows.Add(rowA);
            manager.Rows.Add(rowB);

            var resumed = manager.ResumeQueue(queueName);

            Assert.Equal(1, resumed);
            Assert.Equal(DownloadState.Paused, rowA.State);
            Assert.Equal(futureUtc, rowA.ScheduledStartUtc);
            Assert.NotEqual(DownloadState.Paused, rowB.State);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void PauseQueue_ThenReleaseDue_StartsScheduledRow()
    {
        using var server = new BlackholeServer();
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            const string queueName = "Weeknights";
            var scheduled = CreateRow(tempDir, server.Url("release-after-pause.bin"), DownloadState.Paused, queueName);
            manager.Rows.Add(scheduled);

            var futureUtc = DateTime.UtcNow.AddHours(3);
            manager.ScheduleRow(scheduled, futureUtc);
            manager.PauseQueue(queueName);

            var released = manager.ReleaseDueScheduledRows(futureUtc.AddMinutes(1));

            Assert.Equal(1, released);
            Assert.Null(scheduled.ScheduledStartUtc);
            Assert.False(scheduled.IsDeferred);
            Assert.NotEqual(DownloadState.Queued, scheduled.State);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void ScheduleRow_OnRunningRow_StopsRunAndStaysQueued_StaleHandlersIgnored()
    {
        using var server = new BlackholeServer();
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            var row = CreateRow(tempDir, server.Url("running-sched.bin"), DownloadState.Running);
            row.Cts = new CancellationTokenSource();
            row.IsPauseRequested = true;
            row.ManualPause = true;
            var originalGeneration = row.RunGeneration;
            manager.Rows.Add(row);

            var futureUtc = new DateTime(2026, 12, 30, 18, 0, 0, DateTimeKind.Utc);
            manager.ScheduleRow(row, futureUtc);

            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);
            Assert.Equal(futureUtc, row.ScheduledStartUtc);
            Assert.True(row.Cts.IsCancellationRequested);
            Assert.False(row.IsPauseRequested);
            Assert.False(row.ManualPause);
            Assert.True(row.RunGeneration > originalGeneration);

            // Stale completion/cancellation handlers must not knock the row out of Queued.
            row.SetTerminated(DownloadState.Paused);
            row.SetTerminated(DownloadState.Cancelled);
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);
            Assert.Equal(futureUtc, row.ScheduledStartUtc);

            var released = manager.ReleaseDueScheduledRows(futureUtc.AddSeconds(1));
            Assert.Equal(1, released);
            Assert.Null(row.ScheduledStartUtc);
            Assert.False(row.IsDeferred);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void EnqueueDeferred_OnProbingRow_StopsProbeAndParksQueued()
    {
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            var row = CreateRow(tempDir, "http://127.0.0.1:1/probing-defer.bin", DownloadState.Probing);
            row.Cts = new CancellationTokenSource();
            row.IsPauseRequested = true;
            row.ManualPause = true;
            var originalGeneration = row.RunGeneration;
            manager.Rows.Add(row);

            manager.EnqueueDeferred(row);

            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);
            Assert.True(row.Cts.IsCancellationRequested);
            Assert.False(row.IsPauseRequested);
            Assert.False(row.ManualPause);
            Assert.True(row.RunGeneration > originalGeneration);

            // Verify an active row already in _queue is still stopped and parked.
            var alreadyQueuedRow = CreateRow(tempDir, "http://127.0.0.1:1/probing-queued.bin", DownloadState.Paused);
            manager.Rows.Add(alreadyQueuedRow);
            manager.EnqueueDeferred(alreadyQueuedRow);
            alreadyQueuedRow.Cts = new CancellationTokenSource();
            alreadyQueuedRow.IsPauseRequested = true;
            alreadyQueuedRow.SetTerminated(DownloadState.Probing);
            manager.EnqueueDeferred(alreadyQueuedRow);

            Assert.Equal(DownloadState.Queued, alreadyQueuedRow.State);
            Assert.True(alreadyQueuedRow.IsDeferred);
            Assert.True(alreadyQueuedRow.Cts.IsCancellationRequested);
            Assert.False(alreadyQueuedRow.IsPauseRequested);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    [Fact]
    public void SetTerminated_IgnoredWhileScheduled_AndCancelStillClears()
    {
        var (manager, _, tempDir, _) = CreateManager(maxConcurrent: 2);
        try
        {
            var row = CreateRow(tempDir, "http://127.0.0.1:1/guard.bin", DownloadState.Paused);
            manager.Rows.Add(row);
            var futureUtc = DateTime.UtcNow.AddHours(4);
            manager.ScheduleRow(row, futureUtc);

            row.SetTerminated(DownloadState.Paused);
            row.SetTerminated(DownloadState.Cancelled);
            row.SetTerminated(DownloadState.Error, "stale error");
            row.SetTerminated(DownloadState.Completed);

            Assert.Equal(DownloadState.Queued, row.State);
            Assert.Equal(futureUtc, row.ScheduledStartUtc);
            Assert.Null(row.ErrorMessage);

            manager.Cancel(row);

            Assert.Equal(DownloadState.Cancelled, row.State);
            Assert.Null(row.ScheduledStartUtc);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    private sealed class BlackholeServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly List<TcpClient> _clients = new();
        private readonly object _gate = new();
        private readonly int _port;

        public BlackholeServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(AcceptLoopAsync);
        }

        public string Url(string fileName) => $"http://127.0.0.1:{_port}/{fileName}";

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (_cts.IsCancellationRequested)
                        {
                            client.Dispose();
                            break;
                        }
                        _clients.Add(client);
                    }
                }
                catch
                {
                    break;
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            lock (_gate)
            {
                foreach (var client in _clients)
                {
                    try { client.Dispose(); } catch { }
                }
                _clients.Clear();
            }
            _cts.Dispose();
        }
    }
}

[Collection("WpfApplication")]
public sealed class ScheduledStartEngineRuntimeTests
{
    private readonly WpfApplicationFixture _wpf;

    public ScheduledStartEngineRuntimeTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    [Fact]
    public void AutoResumeRows_ResumesPausedRow_AndSkipsScheduledQueuedRow()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new Harness();
            var paused = harness.AddRow(QueueNames.MainQueueKey, server.Url("paused.bin"), DownloadState.Paused);
            var scheduled = harness.AddRow(QueueNames.MainQueueKey, server.Url("scheduled.bin"), DownloadState.Paused);
            var futureUtc = DateTime.UtcNow.AddHours(4);
            harness.Manager.ScheduleRow(scheduled, futureUtc);

            harness.Window.AutoResumeRows();

            Assert.NotEqual(DownloadState.Paused, paused.State);
            Assert.Equal(DownloadState.Queued, scheduled.State);
            Assert.True(scheduled.IsDeferred);
            Assert.Equal(futureUtc, scheduled.ScheduledStartUtc);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void EvaluateQueue_WithOnlyFutureScheduledRow_DoesNotStart()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new Harness();
            var window = harness.Window;
            var fakeNow = new DateTime(2026, 12, 14, 22, 0, 0);
            window.QueueClock = () => fakeNow;
            window.QueueTimeZone = TimeZoneInfo.Utc;

            var def = new QueueDefinition
            {
                Name = "ScheduledOnlyLane",
                StartTime = "22:00",
                StopTime = "06:00",
                Days = (int)ScheduleDays.EveryDay,
                MissedPolicy = "start",
                IsPeriodic = false
            };
            harness.SeedQueue(def);
            var scheduled = harness.AddRow(def.Name, server.Url("only-scheduled.bin"), DownloadState.Paused);
            harness.Manager.ScheduleRow(scheduled, new DateTime(2026, 12, 15, 3, 0, 0, DateTimeKind.Utc));

            window.EvaluateQueueForTests(def, fakeNow);

            Assert.Equal(0, window.QueueStartCountForTests(def.Name));
            Assert.False(window.IsQueueActiveForTests(def.Name));
            Assert.Equal(DownloadState.Queued, scheduled.State);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void OnQueueSchedulerTick_UsesFakeClock_ReleasesDueRow_AndKeepsFutureRow()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new Harness();
            var window = harness.Window;
            var fakeNow = new DateTime(2026, 12, 14, 15, 0, 0);
            window.QueueClock = () => fakeNow;
            window.QueueTimeZone = TimeZoneInfo.Utc;

            var due = harness.AddRow(QueueNames.MainQueueKey, server.Url("tick-due.bin"), DownloadState.Paused);
            var future = harness.AddRow(QueueNames.MainQueueKey, server.Url("tick-future.bin"), DownloadState.Paused);
            harness.Manager.ScheduleRow(due, new DateTime(2026, 12, 14, 14, 59, 0, DateTimeKind.Utc));
            harness.Manager.ScheduleRow(future, new DateTime(2026, 12, 14, 16, 0, 0, DateTimeKind.Utc));

            var tickMethod = typeof(MainWindow).GetMethod(
                "OnQueueSchedulerTick",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(tickMethod);
            tickMethod!.Invoke(window, new object?[] { window, EventArgs.Empty });

            Assert.Null(due.ScheduledStartUtc);
            Assert.False(due.IsDeferred);
            Assert.NotEqual(DownloadState.Queued, due.State);

            Assert.Equal(new DateTime(2026, 12, 14, 16, 0, 0, DateTimeKind.Utc), future.ScheduledStartUtc);
            Assert.True(future.IsDeferred);
            Assert.Equal(DownloadState.Queued, future.State);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void AutoResumeRows_SkipsPausedRowWithScheduledStartUtc()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new Harness();
            var rowP = harness.AddRow(QueueNames.MainQueueKey, server.Url("row-p.bin"), DownloadState.Paused);
            var futureUtc = DateTime.UtcNow.AddHours(4);
            rowP.ScheduledStartUtc = futureUtc;
            var rowQ = harness.AddRow(QueueNames.MainQueueKey, server.Url("row-q.bin"), DownloadState.Paused);

            harness.Window.AutoResumeRows();

            Assert.Equal(DownloadState.Paused, rowP.State);
            Assert.Equal(futureUtc, rowP.ScheduledStartUtc);
            Assert.NotEqual(DownloadState.Paused, rowQ.State);
            return Task.CompletedTask;
        });
    }

    private sealed class Harness : IDisposable
    {
        private readonly string _tempDir;
        public MainWindow Window { get; }
        public DownloadManager Manager { get; }
        public AppSettings Settings { get; }

        public Harness()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-rt-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);

            Window = new MainWindow();
            Application.Current!.MainWindow = Window;
            Manager = (DownloadManager)(GetField(Window, "_manager")
                ?? throw new InvalidOperationException("MainWindow has no _manager"));
            Settings = (AppSettings)(GetField(Window, "_settings")
                ?? throw new InvalidOperationException("MainWindow has no _settings"));
            Settings.CloseToTray = false;
            Settings.ConfirmExitWhenDownloading = false;
            Settings.BytesQuotaPerDay = 0;
        }

        public void SeedQueue(QueueDefinition def)
        {
            Settings.Queues.RemoveAll(q => string.Equals(q.Name, def.Name, StringComparison.Ordinal));
            Settings.Queues.Add(def);
            if (!QueueNames.IsMainQueue(def.Name)
                && !Settings.NamedQueues.Contains(def.Name, StringComparer.Ordinal))
            {
                Settings.NamedQueues.Add(def.Name);
            }
        }

        public DownloadRow AddRow(string queueName, string url, DownloadState state)
        {
            var target = Path.Combine(_tempDir, Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllBytes(target, Array.Empty<byte>());
            var row = new DownloadRow
            {
                Url = url,
                TargetPath = target,
                Queue = queueName,
                NeedsFreshProbe = true,
                State = state
            };
            row.NoteProgress(0, 1_000_000);
            Manager.Rows.Add(row);
            return row;
        }

        public void Dispose()
        {
            try
            {
                if (GetField(Window, "_queueSchedulerTimer") is DispatcherTimer timer)
                    timer.Stop();
            }
            catch { }

            try
            {
                SetField(Window, "_bypassExitPrompt", true);
                SetField(Window, "_bypassCloseToTray", true);
                Window.Close();
            }
            catch { }

            try
            {
                if (Directory.Exists(_tempDir))
                    Directory.Delete(_tempDir, recursive: true);
            }
            catch { }
        }

        private static object? GetField(object target, string name)
            => target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?.GetValue(target);

        private static void SetField(object target, string name, object? value)
        {
            var field = target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?? throw new InvalidOperationException("missing field " + name);
            field.SetValue(target, value);
        }
    }

    private sealed class BlackholeServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly List<TcpClient> _clients = new();
        private readonly object _gate = new();
        private readonly int _port;

        public BlackholeServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(AcceptLoopAsync);
        }

        public string Url(string fileName) => $"http://127.0.0.1:{_port}/{fileName}";

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (_cts.IsCancellationRequested)
                        {
                            client.Dispose();
                            break;
                        }
                        _clients.Add(client);
                    }
                }
                catch
                {
                    break;
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            lock (_gate)
            {
                foreach (var client in _clients)
                {
                    try { client.Dispose(); } catch { }
                }
                _clients.Clear();
            }
            _cts.Dispose();
        }
    }
}
