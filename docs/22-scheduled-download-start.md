# Scheduled download start (Start at)

One-off scheduling lets a user schedule an individual download from the New download dialog instead of starting it immediately or placing it in a recurring queue window.

## What the user sees

- In the New download dialog, the Download split button's Schedule… action opens an inline panel with a segmented **Start at** / **In a scheduled queue** switch (specific date/time or preset, or a recurring queue).
- Scheduled rows show an amber clock badge (`⏰ Scheduled · <Day Time>`) in the main list and a `Starts: <Day Time>` line in the row tooltip.
- Right-clicking a queued row that has a `Start at` time places three actions at the top of the row menu: **Start now**, **Change schedule…**, and **Remove schedule**.
- The **Change schedule** dialog includes the same preset row as the inline panel and shows the missed-start note below the summary.
- The Queue Scheduler **Schedule** tab shows a read-only **Scheduled starts** block for the selected queue with up to 3 lines (`<Day Time> · <file>`), a `+<N> more` overflow line when more than 3 rows exist, and a note when the queue is manual or paused.
- The Queue Scheduler **Files in queue** tab shows `Starts <Day Time>` in the ETA column for rows with their own `ScheduledStartUtc`, and the **Properties** dialog shows the same `Starts <Day Time>` line inside the queued status block.
- Scheduling a row shows a confirmation toast with a **View** action that focuses the scheduled row in the main window.
- Clicking **Stop all** shows a toast counting scheduled downloads that still start at their time.

## Storage and formatting

- The scheduled instant is stored as `PersistedDownload.ScheduledStartUtc` in UTC. Legacy persisted records without this field load as `null`.
- Local display strings are produced by `ScheduleTimeFormat.DayTime`, `ScheduleTimeFormat.DayDateTime`, and `ScheduleTimeFormat.StartsText`, all converting the normalized UTC value to local time using `CultureInfo.CurrentCulture`.

## DST handling (`NextRunCalculator.ResolveLocal`)

`ScheduleOptions` resolves dates and times through `Gannet.Core.Schedules.NextRunCalculator.ResolveLocal(DateOnly date, TimeOnly time, TimeZoneInfo tz)`:

1. It builds an unspecified `DateTime` from the target date and local wall-clock time.
2. **Spring-forward gap (`tz.IsInvalidTime(local)`)**: instead of throwing, it steps forward one minute at a time (up to 180 minutes) and picks the first valid local time after the gap (for example, `02:30` becomes `03:00`).
3. **Fall-back repeated hour (`tz.IsAmbiguousTime(local)`)**: it picks the highest offset returned by `tz.GetAmbiguousTimeOffsets(local).Max()`, which is the **first** occurrence of that local hour, and converts it to UTC so the second occurrence cannot double-fire.
4. For normal (non-gap, non-ambiguous) times, it applies `tz.GetUtcOffset(local)` and converts to UTC.

## Missed runs and startup release

- **Start at rows**: if the PC was asleep or Gannet was closed when the scheduled time passed, the download starts when Gannet next runs. `MainWindow.OnLoaded` calls `_manager.ReleaseDueScheduledRows(DateTime.UtcNow)` after the store has been restored into live rows, and the queue scheduler tick repeats the same check while running.
- **In a scheduled queue**: the download has no per-row `ScheduledStartUtc`; it follows the queue's own schedule and `MissedPolicy`.

## No double start and bulk-start behavior

- `DownloadManager.ReleaseDueScheduledRows` inspects queued rows with `ScheduledStartUtc <= nowUtc` under lock, clears both `ScheduledStartUtc` and `IsDeferred`, ensures the row is present in the internal queue, performs a single `_persist()` write, and only then calls `Pump()`.
- Bulk and queue start paths (`PumpQueued`, `StartQueue`, `PendingScheduleRows`, `EnqueueForSchedule`, `ResumeQueue`, and `AutoResumeRows`) skip rows that still have a `ScheduledStartUtc`.
- `DownloadManager.PauseQueue` leaves queued rows with `ScheduledStartUtc` queued so a queue pause or window end does not strand or cancel a scheduled start.
- Magnet URL rows (magnet: link, with or without StreamType torrent) with a future ScheduledStartUtc follow the same rules: skipped by PumpQueued and StartQueue, left queued by PauseQueue, and not released before their time.

## Power actions, wake timers, and runtime rules

- **After-action hold**: queue after-actions (`sleep`, `hibernate`, `shutdown`) are held when the next scheduled start is within 12 hours (`ScheduledAfterActionHoldWindow = TimeSpan.FromHours(12)`), and Gannet reports the hold in the status line and a warning toast.
- **No wake-from-sleep timers**: Gannet does not register OS wake timers. Gannet must be running and the PC awake for a scheduled download to start on time; when "Start with Windows" is off, the dialog shows a stronger reminder.
- **Normal start rules still apply**: concurrency limits and per-row checks (existing file, disk full, missing folder) still apply when the scheduled row starts.
- **Expired links**: if a scheduled link has expired by start time, the row fails normally and the single failure toast offers a **Refresh link** action that calls `RefreshAddressForRow(row)`.
- **Browser captures**: choosing Schedule applies to the current capture dialog, and accepting (or cancelling) advances the 1-of-N capture queue. The Schedule panel shows a note for browser captures (cookies or referrer present) that if Gannet restarts before the scheduled start, the download address may need refreshing; this round adds no new cookie or header persistence.
- **Eager pre-transfer parking**: scheduling or deferring a row while a provisional eager probe or transfer is active cancels the old run, bumps `RunGeneration`, clears `IsPauseRequested` and `ManualPause`, and parks the row as `Queued`. `DownloadRow.SetTerminated` ignores non-`Queued` transitions while `ScheduledStartUtc` is set so stale handlers cannot flip it away; release, explicit `Resume`, `Cancel`, and `RemoveSchedule` clear `ScheduledStartUtc` first.
- **Themed calendar popup**: `FileInfoDialog` and `RescheduleDialog` merge `ScheduleCalendarTheme.xaml` and assign `ScheduleCalendarStyle` on `ScheduleDatePickerStyle` using `DynamicResource` theme brushes for both dark and light modes, including `CalendarItem.DayTitleTemplateResourceKey`.
