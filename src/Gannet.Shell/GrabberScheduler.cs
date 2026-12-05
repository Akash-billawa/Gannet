using System.IO;
using System.Windows.Threading;
using Gannet.Core.Grabber;

namespace Gannet.Shell;

// Site Grabber scheduler (M38d). Each saved project may run once at a local
// date/time or synchronize periodically inside a start/stop window. The
// scheduler is headless: it uses the Core crawler and the normal
// DownloadManager, and it only paints progress into an already-open Grabber
// window. A project is skipped while its window is exploring or while any of
// its rows are probing/running/queued, so a scheduled run can reuse an open,
// stopped window instead of stacking a second crawl.
public partial class MainWindow
{
    private sealed class GrabberRuntime
    {
        public bool Active;
        public GrabberScheduleMode Mode;
        public GrabberScheduleAction Action;
        public bool Periodic;
        public CancellationTokenSource? Cts;
        public DateTime? StopAt;
        public bool StopRequested;
        public bool IsCrawling;
        public DateTime? DoneAt;
        public bool AfterActionDone;
        public HashSet<DownloadRow> Rows = new();
        public Dictionary<DownloadRow, GrabberFile> Files = new();
        public int Added;
        public int Skipped;
        public int Failed;
        public string LastStatus = "";
    }

    private readonly Dictionary<string, GrabberRuntime> _grabberRuntime =
        new(StringComparer.OrdinalIgnoreCase);
    private DispatcherTimer? _grabberSchedulerTimer;
    private bool _grabberSchedulerTickBusy;

    private void InitializeGrabberScheduler()
    {
        _manager.RowFinished += row =>
        {
            if (Dispatcher.CheckAccess()) HandleGrabberRowFinished(row);
            else Dispatcher.BeginInvoke(DispatcherPriority.Background, () => HandleGrabberRowFinished(row));
        };
        _grabberSchedulerTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _grabberSchedulerTimer.Tick += OnGrabberSchedulerTick;
        _grabberSchedulerTimer.Start();
    }

    private void OnGrabberSchedulerTick(object? sender, EventArgs e)
    {
        if (_grabberSchedulerTickBusy) return;
        _grabberSchedulerTickBusy = true;
        try
        {
            var now = DateTime.Now;
            foreach (var project in _settings.GrabberProjects.ToList())
            {
                try
                {
                    EvaluateGrabberProject(project, now);
                }
                catch
                {
                    // One malformed project must not stop the scheduler for
                    // every other project.
                }
            }
        }
        finally
        {
            _grabberSchedulerTickBusy = false;
        }
    }

    private GrabberRuntime GrabberRuntimeFor(string projectId)
    {
        if (_grabberRuntime.TryGetValue(projectId, out var runtime)) return runtime;
        runtime = new GrabberRuntime();
        _grabberRuntime[projectId] = runtime;
        return runtime;
    }

    private void EvaluateGrabberProject(GrabberProject project, DateTime now)
    {
        var runtime = GrabberRuntimeFor(project.Id);
        if (runtime.Active)
        {
            if (GrabberSchedule.ParseMode(project.ScheduleMode) == GrabberScheduleMode.None)
            {
                if (!runtime.StopRequested)
                    StopGrabberRun(project, runtime, "the schedule was cleared", manual: true);
                return;
            }

            if (!runtime.StopRequested && runtime.StopAt is { } stopAt && now >= stopAt)
            {
                StopGrabberRun(project, runtime, "the stop time arrived", manual: false);
            }

            if (!runtime.IsCrawling && GrabberRunSettled(runtime))
            {
                runtime.DoneAt ??= now;
                if (runtime.AfterActionDone)
                {
                    // A manual stop suppressed the after-action; the run still
                    // has to end so a periodic schedule can fire again.
                    EndGrabberRun(project, runtime);
                    return;
                }
                if (now - runtime.DoneAt.Value >= TimeSpan.FromSeconds(10))
                {
                    runtime.AfterActionDone = true;
                    EndGrabberRun(project, runtime);
                    RunGrabberAfterAction(project);
                }
            }
            return;
        }

        var due = GrabberSchedule.Evaluate(project, now);
        if (!due.Due) return;

        if (GrabberProjectBusy(project))
        {
            const string busy = "Scheduled run waiting: the project is exploring or downloading.";
            if (!string.Equals(runtime.LastStatus, busy, StringComparison.Ordinal))
            {
                runtime.LastStatus = busy;
                ShowGrabberStatus(project, busy);
            }
            return;
        }

        StartGrabberRun(project, due);
    }

    private bool GrabberProjectBusy(GrabberProject project)
    {
        if (_grabberWindows.TryGetValue(project.Id, out var dialog) && dialog.IsExploring)
            return true;
        return _manager.Rows.Any(row =>
            string.Equals(row.SourceProject, project.Id, StringComparison.OrdinalIgnoreCase)
            && row.State is DownloadState.Probing or DownloadState.Running or DownloadState.Queued);
    }

    private bool GrabberRunSettled(GrabberRuntime runtime)
        => runtime.Rows.All(row => !_manager.Rows.Contains(row)
            || row.State is not (DownloadState.Probing or DownloadState.Running or DownloadState.Queued));

    private void StartGrabberRun(GrabberProject project, GrabberScheduleDue due)
    {
        var runtime = GrabberRuntimeFor(project.Id);
        runtime.Active = true;
        runtime.Mode = due.Mode;
        runtime.Action = due.Action;
        runtime.Periodic = due.Mode == GrabberScheduleMode.Periodic;
        runtime.StopAt = due.StopAt;
        runtime.StopRequested = false;
        runtime.IsCrawling = false;
        runtime.DoneAt = null;
        runtime.AfterActionDone = false;
        runtime.Rows.Clear();
        runtime.Files.Clear();
        runtime.Added = runtime.Skipped = runtime.Failed = 0;
        runtime.Cts = new CancellationTokenSource();

        // Persist the start before any network work so a restart cannot fire a
        // one-time project twice, and a periodic project respects its period.
        project.ScheduleLastRun = GrabberSchedule.FormatLastRun(DateTime.Now);
        try { _settings.Save(); } catch { }

        var description = GrabberActionLabel(due.Action);
        runtime.LastStatus = $"Scheduled run started: {description}.";
        ShowGrabberStatus(project, runtime.LastStatus);
        SetGrabberDialogBusy(project, true);
        _ = RunGrabberScheduledAsync(project, runtime, due);
    }

    private async Task RunGrabberScheduledAsync(GrabberProject project, GrabberRuntime runtime,
        GrabberScheduleDue due)
    {
        var cts = runtime.Cts;
        try
        {
            GrabberCrawlResult? result;
            if (due.Mode == GrabberScheduleMode.Once
                && due.Action == GrabberScheduleAction.DownloadChecked)
            {
                // A one-time "download checked" uses the files the operator
                // already selected; it does not need another site crawl.
                result = OpenGrabberResult(project);
                if (result is null)
                {
                    runtime.LastStatus = "No saved Grabber results to download.";
                    return;
                }
            }
            else
            {
                runtime.IsCrawling = true;
                var progress = new Progress<GrabberProgress>(value =>
                    ShowGrabberStatus(project,
                        $"Scheduled explore… {value.Pages} pages, {value.Files} files · {ShortenUrl(value.CurrentUrl)}"));
                result = await new GrabberCrawler(
                    ftpProxy: DownloadManager.ResolveFtpProxyForCrawl(_settings, project.StartUrl))
                    .CrawlAsync(project, progress, cts?.Token ?? CancellationToken.None);
                runtime.IsCrawling = false;

                if (runtime.StopRequested || cts?.IsCancellationRequested == true)
                {
                    runtime.LastStatus = "Scheduled exploration stopped.";
                    return;
                }

                MergePreviousChecks(project, result);
                if (due.Action == GrabberScheduleAction.ExploreAndDownload)
                {
                    foreach (var file in result.Files) file.IsChecked = true;
                }
                GrabberProjectStore.SaveResult(project.Id, result);
                var saved = $"Scheduled exploration finished: {result.Pages.Count} pages, {result.Files.Count} files.";
                ApplyGrabberResult(project, result, saved);

                if (due.Action == GrabberScheduleAction.ExploreOnly)
                {
                    runtime.LastStatus = saved;
                    return;
                }
            }

            if (runtime.StopRequested) return;

            if (due.Mode == GrabberScheduleMode.Periodic)
            {
                if (!StartPeriodicDownloads(project, runtime, result, due.Action))
                {
                    // The periodic pass already reported "no changed files".
                    return;
                }
            }
            else
            {
                AddScheduledFiles(project, runtime,
                    result.Files.Where(file => file.IsChecked), skipExisting: true);
            }

            runtime.LastStatus = runtime.Added == 0
                ? (runtime.Skipped > 0
                    ? "Scheduled run finished: no new files to add."
                    : "Scheduled run finished: no matching files.")
                : $"Scheduled run: {runtime.Added} file{(runtime.Added == 1 ? "" : "s")} added" +
                  (runtime.Skipped > 0 ? $", {runtime.Skipped} already listed" : "") +
                  (runtime.Failed > 0 ? $", {runtime.Failed} failed" : "") + ".";
            ShowGrabberStatus(project, runtime.LastStatus);
        }
        catch (OperationCanceledException)
        {
            runtime.LastStatus = "Scheduled exploration stopped.";
            ShowGrabberStatus(project, runtime.LastStatus);
        }
        catch (Exception ex)
        {
            runtime.LastStatus = "Scheduled run failed: " + ex.Message;
            ShowGrabberStatus(project, runtime.LastStatus);
        }
        finally
        {
            runtime.IsCrawling = false;
            runtime.Cts = null;
            if (runtime.Rows.Count == 0) runtime.DoneAt = DateTime.Now;
        }
    }

    // The open window holds the operator's latest check marks, which may not
    // have been saved yet; fall back to the persisted result when it is closed.
    private GrabberCrawlResult? OpenGrabberResult(GrabberProject project)
    {
        if (_grabberWindows.TryGetValue(project.Id, out var dialog)
            && dialog.CurrentResult is { } live)
        {
            return live;
        }
        return GrabberProjectStore.LoadResult(project.Id);
    }

    private void MergePreviousChecks(GrabberProject project, GrabberCrawlResult result)
    {
        var previous = OpenGrabberResult(project);
        if (previous is null) return;
        var checks = previous.Files.ToDictionary(file => file.Url, file => file.IsChecked,
            StringComparer.OrdinalIgnoreCase);
        foreach (var file in result.Files)
        {
            if (checks.TryGetValue(file.Url, out var isChecked)) file.IsChecked = isChecked;
        }
    }

    private void AddScheduledFiles(GrabberProject project, GrabberRuntime runtime,
        IEnumerable<GrabberFile> files, bool skipExisting)
    {
        var planner = new GrabberTargetPlanner(project, _settings,
            _manager.Rows.Select(row => row.TargetPath));
        if (!planner.CanPlace)
        {
            runtime.LastStatus = "Choose a save folder in the Grabber wizard first.";
            return;
        }

        var existing = _manager.Rows
            .Select(row => row.Url)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = false;
        foreach (var file in files)
        {
            if (skipExisting && !existing.Add(file.Url))
            {
                runtime.Skipped++;
                continue;
            }

            try
            {
                var plan = planner.Plan(file);
                var row = _manager.AddFromUrlAsync(
                    urlText: file.Url,
                    directory: plan.Directory,
                    connections: null,
                    description: file.Description,
                    categoryOverride: GrabberCategoryOverride(project),
                    fileNameOverride: plan.FileName,
                    authUser: project.LoginUser,
                    authPass: project.LoginPassword,
                    referrer: file.Referrer,
                    allowExistingTarget: plan.AllowExisting).GetAwaiter().GetResult();
                row.SourceProject = project.Id;
                runtime.Rows.Add(row);
                runtime.Files[row] = file;
                runtime.Added++;
                added = true;
            }
            catch
            {
                runtime.Failed++;
            }
        }

        if (added) Persist();
    }

    private bool StartPeriodicDownloads(GrabberProject project, GrabberRuntime runtime,
        GrabberCrawlResult result, GrabberScheduleAction action)
    {
        var manifest = GrabberProjectStore.LoadSync(project.Id);
        var selection = SelectSyncFiles(project, _settings, _manager.Rows, result.Files,
            manifest, action);
        try { GrabberProjectStore.SaveSync(project.Id, manifest); } catch { }

        if (selection.Count == 0)
        {
            runtime.LastStatus = "Periodic synchronization: no changed files.";
            ShowGrabberStatus(project, runtime.LastStatus);
            return false;
        }

        var added = false;
        foreach (var item in selection)
        {
            if (_manager.Rows.Any(row =>
                    string.Equals(row.Url, item.File.Url, StringComparison.OrdinalIgnoreCase)
                    && row.State is DownloadState.Probing or DownloadState.Running or DownloadState.Queued))
            {
                // A manual download of the same URL is still in flight; leave
                // it alone and let the next pass verify its result.
                runtime.Skipped++;
                continue;
            }

            var existingRow = _manager.Rows.FirstOrDefault(row =>
                string.Equals(row.Url, item.File.Url, StringComparison.OrdinalIgnoreCase));
            if (existingRow is not null && SamePath(existingRow.TargetPath, item.TargetPath))
            {
                _manager.RedownloadRow(existingRow);
                existingRow.SourceProject = project.Id;
                runtime.Rows.Add(existingRow);
                runtime.Files[existingRow] = item.File;
                runtime.Added++;
                added = true;
                continue;
            }

            if (existingRow is not null) _manager.RemoveAt(existingRow);
            try
            {
                var directory = Path.GetDirectoryName(item.TargetPath);
                if (string.IsNullOrWhiteSpace(directory)) continue;
                var row = _manager.AddFromUrlAsync(
                    urlText: item.File.Url,
                    directory: directory,
                    connections: null,
                    description: item.File.Description,
                    categoryOverride: GrabberCategoryOverride(project),
                    fileNameOverride: Path.GetFileName(item.TargetPath),
                    authUser: project.LoginUser,
                    authPass: project.LoginPassword,
                    referrer: item.File.Referrer,
                    allowExistingTarget: true).GetAwaiter().GetResult();
                row.SourceProject = project.Id;
                runtime.Rows.Add(row);
                runtime.Files[row] = item.File;
                runtime.Added++;
                added = true;
            }
            catch
            {
                runtime.Failed++;
            }
        }

        if (added) Persist();
        return true;
    }

    /// <summary>
    /// Periodic change detection. A file is selected when it is new, when the
    /// local target is missing, or when the remote size/ETag/Last-Modified
    /// differs from its recorded stamp. Unchanged files have their stamp
    /// refreshed so the next pass can compare the same metadata. "Download
    /// checked" still crawls (the caller does) but only checked files are
    /// considered.
    /// </summary>
    internal static List<GrabberSyncSelection> SelectSyncFiles(
        GrabberProject project, AppSettings settings, IEnumerable<DownloadRow> rows,
        IReadOnlyList<GrabberFile> files, GrabberSyncManifest manifest,
        GrabberScheduleAction action)
    {
        var rowList = rows as IReadOnlyList<DownloadRow> ?? rows.ToList();
        // Overwrite mode targets exact paths. Existing rows are reused by
        // StartPeriodicDownloads, so they must not force a name_2 collision on
        // the first synchronization pass (which has no stamp yet).
        var planner = new GrabberTargetPlanner(project, settings, overwriteOverride: true);
        var selected = new List<GrabberSyncSelection>();
        foreach (var file in files)
        {
            if (action == GrabberScheduleAction.DownloadChecked && !file.IsChecked) continue;

            var plan = planner.Plan(file);
            var target = plan.FullPath;
            var previous = manifest.Find(file.Url);
            var existingRow = rowList.FirstOrDefault(row =>
                string.Equals(row.Url, file.Url, StringComparison.OrdinalIgnoreCase));
            if (previous is { LocalPath.Length: > 0 }
                && planner.IsUnderRoot(previous.LocalPath))
            {
                target = Path.GetFullPath(previous.LocalPath);
            }
            else if (existingRow is not null && planner.IsUnderRoot(existingRow.TargetPath))
            {
                target = Path.GetFullPath(existingRow.TargetPath);
            }

            var exists = File.Exists(target);
            var localSize = exists ? new FileInfo(target).Length : -1;
            if (!exists || GrabberSync.NeedsDownload(file, target, localSize, previous))
            {
                selected.Add(new GrabberSyncSelection(file, target, true));
                continue;
            }

            // Seed the remote metadata for an unchanged file. A changed file
            // is stamped only after its replacement download completes.
            manifest.Set(file.Url, GrabberSync.Stamp(file, target));
        }
        return selected;
    }

    private void HandleGrabberRowFinished(DownloadRow row)
    {
        var projectId = row.SourceProject;
        if (string.IsNullOrWhiteSpace(projectId)) return;
        if (row.State != DownloadState.Completed) return;

        GrabberFile? file = null;
        if (_grabberRuntime.TryGetValue(projectId, out var runtime))
        {
            runtime.Files.TryGetValue(row, out file);
        }
        if (file is null)
        {
            var result = GrabberProjectStore.LoadResult(projectId);
            file = result?.Files.FirstOrDefault(candidate =>
                string.Equals(candidate.Url, row.Url, StringComparison.OrdinalIgnoreCase));
        }
        if (file is null) return;

        var manifest = GrabberProjectStore.LoadSync(projectId);
        manifest.Set(file.Url, GrabberSync.Stamp(file, row.TargetPath));
        try { GrabberProjectStore.SaveSync(projectId, manifest); } catch { }
    }

    private void StopGrabberRun(GrabberProject project, GrabberRuntime runtime, string reason,
        bool manual)
    {
        runtime.StopRequested = true;
        runtime.StopAt = null;
        if (manual) runtime.AfterActionDone = true;
        try { runtime.Cts?.Cancel(); } catch { }

        foreach (var row in runtime.Rows.ToList())
        {
            if (row.State is DownloadState.Running or DownloadState.Probing)
                _manager.Pause(row);
            else if (row.State == DownloadState.Queued)
                _manager.Cancel(row);
        }

        runtime.LastStatus = "Scheduled run stopped: " + reason + ".";
        ShowGrabberStatus(project, runtime.LastStatus);
    }

    private void EndGrabberRun(GrabberProject project, GrabberRuntime runtime)
    {
        runtime.Active = false;
        SetGrabberDialogBusy(project, false);
    }

    private void RunGrabberAfterAction(GrabberProject project)
    {
        var action = string.IsNullOrWhiteSpace(project.AfterAction)
            ? "none"
            : project.AfterAction.Trim().ToLowerInvariant();
        if (action == "none") return;
        try
        {
            RunAfterActionCore(action, project.AfterActionFile);
        }
        catch
        {
            // An after-action failure must not resurrect a finished run.
        }
    }

    private static string GrabberActionLabel(GrabberScheduleAction action) => action switch
    {
        GrabberScheduleAction.ExploreOnly => "explore only",
        GrabberScheduleAction.DownloadChecked => "download checked files",
        _ => "explore and download all"
    };

    private static string? GrabberCategoryOverride(GrabberProject project)
        => string.Equals(project.SaveMode, "category", StringComparison.OrdinalIgnoreCase)
           && !string.IsNullOrWhiteSpace(project.SaveCategory)
            ? project.SaveCategory
            : null;

    private void ShowGrabberStatus(GrabberProject project, string status)
    {
        if (_grabberWindows.TryGetValue(project.Id, out var dialog))
            dialog.ShowScheduledStatus(status);
    }

    private void ApplyGrabberResult(GrabberProject project, GrabberCrawlResult result, string status)
    {
        if (_grabberWindows.TryGetValue(project.Id, out var dialog))
            dialog.ApplyScheduledResult(result, status);
    }

    private void SetGrabberDialogBusy(GrabberProject project, bool busy)
    {
        if (_grabberWindows.TryGetValue(project.Id, out var dialog))
            dialog.SetScheduledBusy(busy);
    }

    private static bool SamePath(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string ShortenUrl(string url)
        => url.Length <= 90 ? url : url[..87] + "…";
}

/// <summary>One file selected for a periodic synchronization pass.</summary>
internal sealed record GrabberSyncSelection(GrabberFile File, string TargetPath, bool NeedsDownload);
